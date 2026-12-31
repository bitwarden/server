using Bit.Core.Billing.Constants;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Models;
using Bit.Core.Services;
using Bit.Core.Settings;
using Braintree;
using Braintree.Exceptions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

using BraintreeService = Bit.Core.Services.Implementations.BraintreeService;
using Customer = Stripe.Customer;

namespace Bit.Core.Test.Services.Implementations;

public class BraintreeServiceTests
{
    private readonly ICustomerGateway _customerGateway;
    private readonly ITransactionGateway _transactionGateway = Substitute.For<ITransactionGateway>();
    private readonly IMailService _mailService = Substitute.For<IMailService>();
    private readonly IStripeAdapter _stripeAdapter = Substitute.For<IStripeAdapter>();
    private readonly ILogger<BraintreeService> _logger = Substitute.For<ILogger<BraintreeService>>();
    private readonly BraintreeService _sut;

    public BraintreeServiceTests()
    {
        var braintreeGateway = Substitute.For<IBraintreeGateway>();
        _customerGateway = Substitute.For<ICustomerGateway>();
        braintreeGateway.Customer.Returns(_customerGateway);
        braintreeGateway.Transaction.Returns(_transactionGateway);

        var globalSettings = Substitute.For<IGlobalSettings>();
        globalSettings.BaseServiceUri.CloudRegion.Returns("US");
        _sut = new BraintreeService(
            braintreeGateway,
            globalSettings,
            _logger,
            _mailService,
            _stripeAdapter);
    }

    #region GetCustomer

    [Fact]
    public async Task GetCustomer_NoBraintreeCustomerIdInMetadata_ReturnsNull()
    {
        // Arrange
        var stripeCustomer = new Customer
        {
            Id = "cus_123",
            Metadata = new Dictionary<string, string>()
        };

        // Act
        var result = await _sut.GetCustomer(stripeCustomer);

        // Assert
        Assert.Null(result);
        await _customerGateway.DidNotReceiveWithAnyArgs().FindAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task GetCustomer_BraintreeCustomerFound_ReturnsCustomer()
    {
        // Arrange
        const string braintreeCustomerId = "bt_customer_123";

        var stripeCustomer = new Customer
        {
            Id = "cus_123",
            Metadata = new Dictionary<string, string>
            {
                [StripeConstants.MetadataKeys.BraintreeCustomerId] = braintreeCustomerId
            }
        };

        var braintreeCustomer = Substitute.For<Braintree.Customer>();

        _customerGateway
            .FindAsync(braintreeCustomerId)
            .Returns(braintreeCustomer);

        // Act
        var result = await _sut.GetCustomer(stripeCustomer);

        // Assert
        Assert.NotNull(result);
        Assert.Same(braintreeCustomer, result);
        await _customerGateway.Received(1).FindAsync(braintreeCustomerId);
    }

    [Fact]
    public async Task GetCustomer_BraintreeCustomerNotFound_LogsWarningAndReturnsNull()
    {
        // Arrange
        const string braintreeCustomerId = "bt_non_existent_customer";

        var stripeCustomer = new Customer
        {
            Id = "cus_123",
            Metadata = new Dictionary<string, string>
            {
                [StripeConstants.MetadataKeys.BraintreeCustomerId] = braintreeCustomerId
            }
        };

        _customerGateway
            .FindAsync(braintreeCustomerId)
            .Returns<Braintree.Customer>(_ => throw new NotFoundException());

        // Act
        var result = await _sut.GetCustomer(stripeCustomer);

        // Assert
        Assert.Null(result);
        await _customerGateway.Received(1).FindAsync(braintreeCustomerId);
    }

    #endregion

    [Fact]
    public async Task PayInvoice_SaleSucceeds_MarksInvoicePaidAndReturnsPaid()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var payPalDetails = Substitute.For<PayPalDetails>();
        payPalDetails.AuthorizationId.Returns("paypal_123");
        var transaction = Substitute.For<Transaction>();
        transaction.Id.Returns("bt_transaction_123");
        transaction.PayPalDetails.Returns(payPalDetails);
        ArrangeSale(succeeds: true, transaction);

        // Act
        var outcome = await _sut.PayInvoice(new UserId(userId), CreateInvoice());

        // Assert
        Assert.Equal(BraintreePaymentOutcome.Paid, outcome);
        await _transactionGateway.Received(1).SaleAsync(Arg.Is<TransactionRequest>(request =>
            request.Amount == 12.34M &&
            request.CustomerId == "bt_customer_123" &&
            request.CustomFields["user_id"] == userId.ToString()));
        await _stripeAdapter.Received(1).UpdateInvoiceAsync("in_123", Arg.Is<Stripe.InvoiceUpdateOptions>(options =>
            options.Metadata[StripeConstants.MetadataKeys.BraintreeTransactionId] == "bt_transaction_123" &&
            options.Metadata[StripeConstants.MetadataKeys.PayPalTransactionId] == "paypal_123"));
        await _stripeAdapter.Received(1).PayInvoiceAsync("in_123", Arg.Is<Stripe.InvoicePayOptions>(options =>
            options.PaidOutOfBand == true));
        Assert.Empty(_mailService.ReceivedCalls());
    }

    [Fact]
    public async Task PayInvoice_SaleFails_SendsEmailAndReturnsDeclined()
    {
        // Arrange
        ArrangeSale(succeeds: false);

        // Act
        var outcome = await _sut.PayInvoice(new UserId(Guid.NewGuid()), CreateInvoice());

        // Assert
        Assert.Equal(BraintreePaymentOutcome.Declined, outcome);
        await _mailService.Received(1).SendPaymentFailedAsync("user@example.com", 12.34M, true);
        Assert.Empty(_stripeAdapter.ReceivedCalls());
    }

    [Fact]
    public async Task PayInvoice_SaleFails_LogsWarningWithInvoiceId()
    {
        // Arrange
        ArrangeSale(succeeds: false);

        // Act
        await _sut.PayInvoice(new UserId(Guid.NewGuid()), CreateInvoice(), sendPaymentFailedEmail: false);

        // Assert
        _logger.Received(1).Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(state =>
                state.ToString()!.Contains("in_123") &&
                !state.ToString()!.Contains("user@example.com") &&
                !state.ToString()!.Contains("12.34")),
            null,
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(4, true)]
    public async Task PayInvoice_SaleFails_EmailSuppressedOrAttemptsExhausted_ReturnsDeclinedWithoutEmail(
        long attemptCount,
        bool sendPaymentFailedEmail)
    {
        // Arrange
        ArrangeSale(succeeds: false);

        // Act
        var outcome = await _sut.PayInvoice(
            new UserId(Guid.NewGuid()), CreateInvoice(attemptCount: attemptCount), sendPaymentFailedEmail);

        // Assert
        Assert.Equal(BraintreePaymentOutcome.Declined, outcome);
        Assert.Empty(_mailService.ReceivedCalls());
        Assert.Empty(_stripeAdapter.ReceivedCalls());
    }

    [Theory]
    [InlineData(0, StripeConstants.InvoiceStatus.Open)]
    [InlineData(1234, StripeConstants.InvoiceStatus.Paid)]
    public async Task PayInvoice_NothingDueOrAlreadyPaid_ReturnsNotEligibleWithoutSale(long amountDue, string status)
    {
        // Act
        var outcome = await _sut.PayInvoice(
            new UserId(Guid.NewGuid()), CreateInvoice(amountDue: amountDue, status: status));

        // Assert
        Assert.Equal(BraintreePaymentOutcome.NotEligible, outcome);
        Assert.Empty(_transactionGateway.ReceivedCalls());
        Assert.Empty(_mailService.ReceivedCalls());
        Assert.Empty(_stripeAdapter.ReceivedCalls());
    }

    private void ArrangeSale(bool succeeds, Transaction? transaction = null)
    {
        var result = Substitute.For<Result<Transaction>>();
        result.IsSuccess().Returns(succeeds);
        result.Target.Returns(transaction);
        _transactionGateway.SaleAsync(Arg.Any<TransactionRequest>()).Returns(result);
    }

    private static Stripe.Invoice CreateInvoice(
        long amountDue = 1234,
        string status = StripeConstants.InvoiceStatus.Open,
        long attemptCount = 0) => new()
        {
            Id = "in_123",
            AmountDue = amountDue,
            Status = status,
            AttemptCount = attemptCount,
            CollectionMethod = StripeConstants.CollectionMethod.ChargeAutomatically,
            Customer = new Customer
            {
                Id = "cus_123",
                Email = "user@example.com",
                Metadata = new Dictionary<string, string>
                {
                    [StripeConstants.MetadataKeys.BraintreeCustomerId] = "bt_customer_123"
                }
            }
        };
}
