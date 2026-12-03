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
