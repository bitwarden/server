using Bit.Core.Billing.Filters;
using Bit.Core.Billing.Settings;
using Bit.Core.Models.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Xunit;

namespace Bit.Core.Test.Billing.Filters;

public class RequirePaymentProcessorEndpointFilterTests
{
    private readonly EndpointFilterInvocationContext _context =
        new DefaultEndpointFilterInvocationContext(new DefaultHttpContext());

    [Fact]
    public async Task InvokeAsync_NoPaymentProcessor_Returns400WithErrorResponseAndSkipsNext()
    {
        var sut = new RequirePaymentProcessorEndpointFilter(
            Options.Create(new BillingCapabilitySettings { HasPaymentProcessor = false }));
        var nextCalled = false;

        var result = await sut.InvokeAsync(_context, _ =>
        {
            nextCalled = true;
            return ValueTask.FromResult<object?>(null);
        });

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        var body = Assert.IsType<ErrorResponseModel>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.Equal(RequirePaymentProcessorAttribute.ErrorMessage, body.Message);
    }

    [Fact]
    public async Task InvokeAsync_HasPaymentProcessor_ReturnsResultFromNext()
    {
        var sut = new RequirePaymentProcessorEndpointFilter(
            Options.Create(new BillingCapabilitySettings { HasPaymentProcessor = true }));
        var expected = new object();

        var result = await sut.InvokeAsync(_context, _ => ValueTask.FromResult<object?>(expected));

        Assert.Same(expected, result);
    }

    [Fact]
    public async Task InvokeAsync_DefaultSettings_ReturnsResultFromNext()
    {
        var sut = new RequirePaymentProcessorEndpointFilter(Options.Create(new BillingCapabilitySettings()));
        var expected = new object();

        var result = await sut.InvokeAsync(_context, _ => ValueTask.FromResult<object?>(expected));

        Assert.Same(expected, result);
    }
}
