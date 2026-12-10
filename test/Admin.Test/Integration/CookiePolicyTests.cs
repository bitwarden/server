using System.Net;
using Admin.Test.Integration.Factories;
using Microsoft.Extensions.Hosting;

namespace Admin.Test.Integration;

public class CookiePolicyTests
{
    [Fact]
    public async Task Login_Production_SetsSecureAntiforgeryCookie()
    {
        var antiforgeryCookie = await GetLoginAntiforgeryCookieAsync(Environments.Production);

        Assert.Contains("secure", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_Development_DoesNotSetSecureAntiforgeryCookie()
    {
        var antiforgeryCookie = await GetLoginAntiforgeryCookieAsync(Environments.Development);

        Assert.DoesNotContain("secure", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> GetLoginAntiforgeryCookieAsync(string environmentName)
    {
        await using var factory = new AdminApplicationFactory(environmentName);
        var client = factory.CreateClient();

        var response = await client.GetAsync("/login");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.Single(response.Headers.GetValues("Set-Cookie"),
            cookie => cookie.StartsWith(".AspNetCore.Antiforgery."));
    }
}
