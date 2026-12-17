using Bit.Core.Settings;
using Bit.Identity.Utilities;
using Xunit;

namespace Bit.Identity.Test.Utilities;

public class ValidateSecretsManagerOidcSettingsTests
{
    private static GlobalSettings Settings(string audience, bool selfHosted = false)
    {
        var settings = new GlobalSettings { SelfHosted = selfHosted };
        settings.SecretsManagerOidc.Audience = audience;
        return settings;
    }

    [Fact]
    public void Https_Cloud_Accepted() =>
        ServiceCollectionExtensions.ValidateSecretsManagerOidcSettings(Settings("https://identity.example.com"), false);

    [Fact]
    public void Http_Cloud_NotDevelopment_Refused() =>
        Assert.Throws<InvalidOperationException>(() =>
            ServiceCollectionExtensions.ValidateSecretsManagerOidcSettings(Settings("http://identity.example.com"), false));

    [Fact]
    public void Http_Development_Allowed() =>
        ServiceCollectionExtensions.ValidateSecretsManagerOidcSettings(Settings("http://localhost:33657"), true);

    [Fact]
    public void Relative_Development_Refused() =>
        Assert.Throws<InvalidOperationException>(() =>
            ServiceCollectionExtensions.ValidateSecretsManagerOidcSettings(Settings("not a url"), true));
}
