using Bit.Core.Billing.Filters;
using Bit.Core.Billing.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Bit.Subscriptions.Organization.Test;

public class RequirePaymentProcessorGuardTests
{
    [Fact]
    public async Task MapOrganizationSubscriptionEndpoints_NoPaymentProcessor_Returns400WithGuardMessage()
    {
        var context = await InvokeProbeAsync(
            app => app.MapGroup("/{organizationId:guid}").MapOrganizationSubscriptionEndpoints(),
            hasPaymentProcessor: false);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Contains(RequirePaymentProcessorAttribute.ErrorMessage, await ReadBodyAsync(context));
    }

    [Fact]
    public async Task MapOrganizationSubscriptionEndpoints_HasPaymentProcessor_ReachesHandler()
    {
        var context = await InvokeProbeAsync(
            app => app.MapGroup("/{organizationId:guid}").MapOrganizationSubscriptionEndpoints(),
            hasPaymentProcessor: true);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task MapOrganizationPrivilegedControlsEndpoints_NoPaymentProcessor_Returns400WithGuardMessage()
    {
        var context = await InvokeProbeAsync(
            app => app.MapGroup("/{organizationId:guid}").MapOrganizationPrivilegedControlsEndpoints(),
            hasPaymentProcessor: false);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Contains(RequirePaymentProcessorAttribute.ErrorMessage, await ReadBodyAsync(context));
    }

    [Fact]
    public async Task MapOrganizationPrivilegedControlsEndpoints_HasPaymentProcessor_ReachesHandler()
    {
        var context = await InvokeProbeAsync(
            app => app.MapGroup("/{organizationId:guid}").MapOrganizationPrivilegedControlsEndpoints(),
            hasPaymentProcessor: true);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task MapOrganizationSubscriptionPurchaseEndpoints_NoPaymentProcessor_Returns400WithGuardMessage()
    {
        var context = await InvokeProbeAsync(
            app => app.MapOrganizationSubscriptionPurchaseEndpoints(),
            hasPaymentProcessor: false);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Contains(RequirePaymentProcessorAttribute.ErrorMessage, await ReadBodyAsync(context));
    }

    [Fact]
    public async Task MapOrganizationSubscriptionPurchaseEndpoints_HasPaymentProcessor_ReachesHandler()
    {
        var context = await InvokeProbeAsync(
            app => app.MapOrganizationSubscriptionPurchaseEndpoints(),
            hasPaymentProcessor: true);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task MapOrganizationSubscriptionPurchaseEndpoints_DefaultSettings_ReachesHandler()
    {
        var context = await InvokeProbeAsync(
            app => app.MapOrganizationSubscriptionPurchaseEndpoints(),
            hasPaymentProcessor: null);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    private static async Task<HttpContext> InvokeProbeAsync(
        Func<WebApplication, RouteGroupBuilder> map, bool? hasPaymentProcessor)
    {
        var builder = WebApplication.CreateBuilder();
        if (hasPaymentProcessor is { } value)
        {
            builder.Services.Configure<BillingCapabilitySettings>(settings => settings.HasPaymentProcessor = value);
        }

        var app = builder.Build();

        map(app).MapGet("/__probe", () => Results.Ok());

        var endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(dataSource => dataSource.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText!.Contains("__probe"));

        using var scope = app.Services.CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = HttpMethods.Get;
        context.Response.Body = new MemoryStream();

        await endpoint.RequestDelegate!(context);
        return context;
    }

    private static async Task<string> ReadBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return await new StreamReader(context.Response.Body).ReadToEndAsync();
    }
}
