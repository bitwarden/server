using System.Net;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Filters;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Enums;
using Bit.Core.Models.Api;
using Bit.Core.Repositories;
using Bit.Test.Common.Constants;
using Xunit;

namespace Bit.Api.IntegrationTest.Billing;

/// <summary>
/// Sends real requests to an Api host configured with no payment processor, proving the guard is wired end to end:
/// the MVC attribute on the organization signup endpoint and the endpoint filter on the subscription route groups
/// refuse requests, while the organization billing metadata route stays open.
/// </summary>
public class RequirePaymentProcessorGuardIntegrationTests : IAsyncLifetime
{
    private readonly ApiApplicationFactory _factory;
    private readonly HttpClient _client;
    private readonly LoginHelper _loginHelper;
    private readonly string _email = $"no-payment-processor-{Guid.NewGuid()}@bitwarden.com";

    public RequirePaymentProcessorGuardIntegrationTests()
    {
        _factory = new ApiApplicationFactory();
        _factory.UpdateConfiguration("globalSettings:billing:hasPaymentProcessor", "false");
        _client = _factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
    }

    public async Task InitializeAsync()
    {
        await _factory.LoginWithNewAccount(_email);
        await _loginHelper.LoginAsync(_email);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task CreateFreeOrganization_WithoutPaymentProcessor_ReturnsPaymentProcessorBadRequest()
    {
        var response = await _client.PostAsJsonAsync("/organizations", new
        {
            name = "Self-serve free organization",
            billingEmail = _email,
            planType = PlanType.Free,
            key = TestEncryptionConstants.AES256_CBC_HMAC_Encstring,
            keys = new
            {
                publicKey = TestEncryptionConstants.PublicKey,
                encryptedPrivateKey = TestEncryptionConstants.AES256_CBC_HMAC_Encstring
            },
            useSecretsManager = false
        });

        await AssertPaymentProcessorBadRequest(response);
    }

    [Fact]
    public async Task OrganizationPurchasePreview_WithoutPaymentProcessor_ReturnsPaymentProcessorBadRequest()
    {
        var response = await _client.PostAsJsonAsync(
            SubscriptionPurchasePreviewRequests.OrganizationRoute,
            SubscriptionPurchasePreviewRequests.OrganizationBody());

        await AssertPaymentProcessorBadRequest(response);
    }

    [Fact]
    public async Task OrganizationMetadata_WithoutPaymentProcessor_ReturnsOk()
    {
        var organization = await _factory.GetService<IOrganizationRepository>().CreateAsync(new Organization
        {
            Name = "No payment processor org",
            BillingEmail = _email,
            Plan = "Enterprise (Annually)",
            PlanType = PlanType.EnterpriseAnnually,
            Seats = 5,
            Enabled = true,
        });
        await OrganizationTestHelpers.CreateUserAsync(_factory, organization.Id, _email, OrganizationUserType.Owner);
        await _loginHelper.LoginAsync(_email);

        var response = await _client.GetAsync($"/organizations/{organization.Id}/billing/vnext/metadata");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var metadata = await response.Content.ReadFromJsonAsync<OrganizationMetadata>();
        Assert.Equal(new OrganizationMetadata(false, 1, false), metadata);
    }

    /// <summary>
    /// Checks the message as well as the status, so a model validation 400 cannot pass for the guard's refusal.
    /// </summary>
    private static async Task AssertPaymentProcessorBadRequest(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponseModel>();
        Assert.Equal(RequirePaymentProcessorAttribute.ErrorMessage, error?.Message);
    }
}
