using System.Text.RegularExpressions;
using Admin.Test.Integration.Factories;

namespace Admin.Test.Integration;

public class SecurityHeadersTests(AdminApplicationFactory factory) : IClassFixture<AdminApplicationFactory>
{
    [Fact]
    public async Task Login_EveryScriptCarriesTheCspNonce()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/login");

        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy-Report-Only"));
        var nonce = Regex.Match(csp, "'nonce-(?<nonce>[^']+)'").Groups["nonce"].Value;
        Assert.NotEmpty(nonce);

        var html = await response.Content.ReadAsStringAsync();
        var scriptTags = Regex.Matches(html, "<script[^>]*>").Select(m => m.Value).ToList();
        Assert.NotEmpty(scriptTags);
        Assert.All(scriptTags, tag => Assert.Contains($"nonce=\"{nonce}\"", tag));
    }
}
