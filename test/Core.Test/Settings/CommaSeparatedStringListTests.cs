using Bit.Core.Settings;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Bit.Core.Test.Settings;

public class CommaSeparatedStringListTests
{
    private const string _key = "globalSettings:fido2:allowedAlgorithms";

    [Theory]
    [InlineData("ES256,RS256", new[] { "ES256", "RS256" })]
    [InlineData(" ES256 , RS256 ", new[] { "ES256", "RS256" })]
    [InlineData("ES256", new[] { "ES256" })]
    [InlineData("ES256,,RS256,", new[] { "ES256", "RS256" })]
    [InlineData("", new string[0])]
    public void Bind_ScalarValue_SplitsOnCommas(string value, string[] expected)
    {
        var settings = Bind(new Dictionary<string, string?> { [_key] = value });

        Assert.NotNull(settings.Fido2.AllowedAlgorithms);
        Assert.Equal(expected, settings.Fido2.AllowedAlgorithms);
    }

    [Fact]
    public void Bind_IndexedValues_FillsTheList()
    {
        var settings = Bind(new Dictionary<string, string?>
        {
            [$"{_key}:0"] = "ES256",
            [$"{_key}:1"] = "RS256",
        });

        Assert.Equal(["ES256", "RS256"], settings.Fido2.AllowedAlgorithms);
    }

    [Fact]
    public void Bind_NotSet_LeavesTheListNull()
    {
        var settings = Bind(new Dictionary<string, string?>());

        Assert.Null(settings.Fido2.AllowedAlgorithms);
    }

    [Fact]
    public void Bind_ScalarEnvironmentVariable_SplitsOnCommas()
    {
        const string variable = "globalSettings__fido2__allowedAlgorithms";
        IConfigurationRoot configuration;
        Environment.SetEnvironmentVariable(variable, "ES256,RS256");
        try
        {
            configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }

        var settings = new GlobalSettings();
        configuration.GetSection("globalSettings").Bind(settings);

        Assert.Equal(["ES256", "RS256"], settings.Fido2.AllowedAlgorithms);
    }

    private static GlobalSettings Bind(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var settings = new GlobalSettings();
        configuration.GetSection("globalSettings").Bind(settings);
        return settings;
    }
}
