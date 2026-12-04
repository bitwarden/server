using Bit.Admin.Utilities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace Admin.Test.Utilities;

public class AdminSecurityHeadersMiddlewareTests
{
    [Fact]
    public async Task Invoke_SetsRecommendedHeaders()
    {
        var context = await InvokeAsync(CreateSut());
        var headers = context.Response.Headers;

        Assert.Equal("same-origin", headers["Cross-Origin-Opener-Policy"]);
        Assert.Equal("require-corp", headers["Cross-Origin-Embedder-Policy"]);
        Assert.Equal("strict-origin-when-cross-origin", headers["Referrer-Policy"]);
        Assert.Equal("camera=(), microphone=(), geolocation=()", headers["Permissions-Policy"]);
        Assert.Equal("max-age=31536000; includeSubDomains", headers["Strict-Transport-Security"]);
    }

    [Fact]
    public async Task Invoke_Development_DoesNotSetHsts()
    {
        var context = await InvokeAsync(CreateSut(Environments.Development));

        Assert.False(context.Response.Headers.ContainsKey("Strict-Transport-Security"));
    }

    [Fact]
    public async Task Invoke_SetsReportOnlyCspWithRequestNonce()
    {
        var context = await InvokeAsync(CreateSut());

        var nonce = Assert.IsType<string>(context.Items[AdminSecurityHeadersMiddleware.CspNonceItemKey]);
        Assert.False(context.Response.Headers.ContainsKey("Content-Security-Policy"));
        Assert.Equal(
            $"default-src 'self'; script-src 'self' 'nonce-{nonce}'; img-src 'self' data:",
            context.Response.Headers["Content-Security-Policy-Report-Only"]);
    }

    [Fact]
    public async Task Invoke_EachRequest_GetsDifferentNonce()
    {
        var sut = CreateSut();

        var first = (await InvokeAsync(sut)).Items[AdminSecurityHeadersMiddleware.CspNonceItemKey];
        var second = (await InvokeAsync(sut)).Items[AdminSecurityHeadersMiddleware.CspNonceItemKey];

        Assert.NotEqual(first, second);
    }

    private static AdminSecurityHeadersMiddleware CreateSut(string environmentName = "Production")
    {
        var environment = Substitute.For<IWebHostEnvironment>();
        environment.EnvironmentName.Returns(environmentName);
        return new AdminSecurityHeadersMiddleware(_ => Task.CompletedTask, environment);
    }

    private static async Task<HttpContext> InvokeAsync(AdminSecurityHeadersMiddleware sut)
    {
        var context = new DefaultHttpContext();
        await sut.Invoke(context);
        return context;
    }
}
