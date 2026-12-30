using Bit.Core.Billing.Filters;
using Bit.Identity.Billing.Controller;
using Xunit;

namespace Bit.Identity.Test.Billing;

public class RequirePaymentProcessorGuardTests
{
    [Fact]
    public void TrialSendVerificationEmail_IsGuarded()
    {
        var methods = typeof(AccountsController).GetMethods()
            .Where(method => method.Name == nameof(AccountsController.PostTrialInitiationSendVerificationEmailAsync))
            .ToList();

        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
            Assert.True(method.IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true)));
    }
}
