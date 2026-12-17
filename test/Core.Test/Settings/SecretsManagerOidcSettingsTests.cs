#nullable enable

using Bit.Core.Settings;
using Xunit;

namespace Bit.Core.Test.Settings;

public class SecretsManagerOidcSettingsTests
{
    [Theory]
    [InlineData("https://id.example.com", "https://id.example.com", true)]
    [InlineData("https://id.example.com/", "https://id.example.com", true)]
    [InlineData("https://id.example.com", "https://id.example.com/", true)]
    [InlineData("https://id.example.com/", "https://id.example.com/", true)]
    [InlineData("https://id.example.com//", "https://id.example.com", false)]
    [InlineData("https://id.example.com/", "https://id.example.com//", false)]
    [InlineData("https://ID.example.com", "https://id.example.com", false)]
    [InlineData("https://id.example.com/path", "https://id.example.com", false)]
    [InlineData("https://id.example.com/path/", "https://id.example.com", false)]
    [InlineData("https://id.example.com:443", "https://id.example.com", false)]
    [InlineData(null, "https://id.example.com", false)]
    [InlineData("https://id.example.com", null, false)]
    public void AudiencesMatch_OnlyOneTrailingSlashIgnored(string? left, string? right, bool expected)
    {
        Assert.Equal(expected, GlobalSettings.SecretsManagerOidcSettings.AudiencesMatch(left, right));
    }

    [Fact]
    public void ResolveAudience_DefaultsToIdentityBaseUri()
    {
        var settings = new GlobalSettings.SecretsManagerOidcSettings();
        Assert.Equal("https://id.example.com", settings.ResolveAudience("https://id.example.com"));
        settings.Audience = "https://custom.example.com";
        Assert.Equal("https://custom.example.com", settings.ResolveAudience("https://id.example.com"));
    }
}
