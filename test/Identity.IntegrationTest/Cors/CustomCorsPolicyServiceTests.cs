using Bit.Core.Settings;
using Bit.Identity.IdentityServer;
using Bit.IntegrationTestCommon.Factories;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Net.Http.Headers;
using Xunit;

namespace Bit.Identity.IntegrationTest.Cors;

/// <summary>
/// Browser clients (web vault, Safari extension, desktop) call the token endpoint cross-origin. Two CORS
/// middlewares sit in front of it: the application policy from <c>Startup</c>, and the IdentityServer policy
/// that <c>UseIdentityServer</c> adds, which asks <see cref="CustomCorsPolicyService"/> about each origin.
/// These tests pin the origins that the token endpoint allows, and that IdentityServer still reaches
/// <see cref="CustomCorsPolicyService"/> through its own policy provider.
/// </summary>
public class CustomCorsPolicyServiceTests : IClassFixture<IdentityApplicationFactory>
{
    private const string TokenEndpointPath = "/connect/token";
    private const string UnknownOrigin = "https://attacker.example";

    private readonly IdentityApplicationFactory _factory;

    public CustomCorsPolicyServiceTests(IdentityApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public void CorsPolicyService_ResolvesToCustomCorsPolicyService()
    {
        using var scope = _factory.Services.CreateScope();

        var corsPolicyService = scope.ServiceProvider.GetRequiredService<ICorsPolicyService>();

        Assert.IsType<CustomCorsPolicyService>(corsPolicyService);
    }

    [Theory]
    [InlineData("file://")]
    [InlineData("bw-desktop-file://bundle")]
    public async Task TokenEndpointPreflight_FromClientOrigin_AllowsOrigin(string origin)
    {
        var context = await SendTokenEndpointPreflightAsync(origin);

        Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
        Assert.Equal(origin, context.Response.Headers[HeaderNames.AccessControlAllowOrigin].ToString());
    }

    [Fact]
    public async Task TokenEndpointPreflight_FromWebVaultOrigin_AllowsOrigin()
    {
        var vaultOrigin = GetWebVaultOrigin();

        var context = await SendTokenEndpointPreflightAsync(vaultOrigin);

        Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
        Assert.Equal(vaultOrigin, context.Response.Headers[HeaderNames.AccessControlAllowOrigin].ToString());
    }

    [Fact]
    public async Task TokenEndpointPreflight_FromUnknownOrigin_DoesNotAllowOrigin()
    {
        var context = await SendTokenEndpointPreflightAsync(UnknownOrigin);

        Assert.False(context.Response.Headers.ContainsKey(HeaderNames.AccessControlAllowOrigin));
    }

    [Fact]
    public async Task IdentityServerCorsPolicy_FromWebVaultOrigin_AllowsOrigin()
    {
        var vaultOrigin = GetWebVaultOrigin();

        var policy = await GetIdentityServerCorsPolicyAsync(vaultOrigin);

        Assert.NotNull(policy);
        Assert.Contains(vaultOrigin, policy.Origins);
    }

    [Fact]
    public async Task IdentityServerCorsPolicy_FromUnknownOrigin_ReturnsNoPolicy()
    {
        var policy = await GetIdentityServerCorsPolicyAsync(UnknownOrigin);

        Assert.Null(policy);
    }

    private string GetWebVaultOrigin()
    {
        var vaultOrigin = _factory.Services.GetRequiredService<GlobalSettings>().BaseServiceUri.Vault;
        Assert.False(string.IsNullOrWhiteSpace(vaultOrigin), "The test host must configure a web vault origin.");
        return vaultOrigin;
    }

    private Task<HttpContext> SendTokenEndpointPreflightAsync(string origin)
    {
        return _factory.Server.SendAsync(httpContext =>
        {
            httpContext.Request.Method = HttpMethods.Options;
            httpContext.Request.Path = TokenEndpointPath;
            httpContext.Request.Headers.Origin = origin;
            httpContext.Request.Headers.AccessControlRequestMethod = HttpMethods.Post;
        });
    }

    /// <summary>
    /// Asks the IdentityServer CORS policy provider directly, as the IdentityServer CORS middleware does.
    /// The application CORS middleware in <c>Startup</c> answers preflight requests before IdentityServer runs,
    /// so an HTTP request alone cannot show that IdentityServer reaches <see cref="CustomCorsPolicyService"/>.
    /// </summary>
    private async Task<CorsPolicy?> GetIdentityServerCorsPolicyAsync(string origin)
    {
        using var scope = _factory.Services.CreateScope();
        var services = scope.ServiceProvider;

        var httpContext = new DefaultHttpContext { RequestServices = services };
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.Path = TokenEndpointPath;
        httpContext.Request.Headers.Origin = origin;

        var policyName = services.GetRequiredService<IdentityServerOptions>().Cors.CorsPolicyName;
        var policyProvider = services.GetRequiredService<ICorsPolicyProvider>();

        return await policyProvider.GetPolicyAsync(httpContext, policyName);
    }
}
