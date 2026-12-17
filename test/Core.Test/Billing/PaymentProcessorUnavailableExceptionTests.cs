using Bit.Core.Billing;
using Xunit;

namespace Bit.Core.Test.Billing;

public class PaymentProcessorUnavailableExceptionTests
{
    [Fact]
    public void Exception_DerivesFromBillingException()
    {
        var exception = new PaymentProcessorUnavailableException("op");

        Assert.IsAssignableFrom<BillingException>(exception);
    }

    [Fact]
    public void Exception_CarriesMessage()
    {
        var exception = new PaymentProcessorUnavailableException("op");

        Assert.Equal("op", exception.Message);
    }

    [Fact]
    public void Exception_ResponseIsDefaultMessage()
    {
        var exception = new PaymentProcessorUnavailableException("op");

        Assert.Equal(BillingException.DefaultMessage, exception.Response);
    }
}
