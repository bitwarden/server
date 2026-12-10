using Bit.Core.Billing.Filters;
using Bit.Core.Billing.Settings;
using Bit.Core.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Billing.Filters;

public class RequirePaymentProcessorAttributeTests
{
    [Fact]
    public void OnActionExecuting_NoPaymentProcessor_ThrowsBadRequest()
    {
        var sut = new RequirePaymentProcessorAttribute();

        var exception = Assert.Throws<BadRequestException>(() =>
            sut.OnActionExecuting(GetContext(new BillingCapabilitySettings { HasPaymentProcessor = false })));

        Assert.Equal(RequirePaymentProcessorAttribute.ErrorMessage, exception.Message);
    }

    [Fact]
    public void OnActionExecuting_HasPaymentProcessor_DoesNotThrow()
    {
        var sut = new RequirePaymentProcessorAttribute();

        sut.OnActionExecuting(GetContext(new BillingCapabilitySettings { HasPaymentProcessor = true }));
    }

    [Fact]
    public void OnActionExecuting_DefaultSettings_DoesNotThrow()
    {
        var sut = new RequirePaymentProcessorAttribute();

        sut.OnActionExecuting(GetContext(new BillingCapabilitySettings()));
    }

    private static ActionExecutingContext GetContext(BillingCapabilitySettings settings)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Options.Create(settings));

        var httpContext = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };

        return Substitute.For<ActionExecutingContext>(
            Substitute.For<ActionContext>(httpContext, new RouteData(), Substitute.For<ActionDescriptor>()),
            new List<IFilterMetadata>(),
            new Dictionary<string, object>(),
            Substitute.For<Controller>());
    }
}
