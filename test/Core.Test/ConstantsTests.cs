using Xunit;

namespace Bit.Core.Test;

public class ConstantsTests
{
    [Theory]
    [InlineData("bitwarden.com")]
    [InlineData("bitwarden.eu")]
    [InlineData("bitwarden-gov.com")]
    public void BitwardenCloudDomains_ContainsAllProductionDomains(string domain)
    {
        Assert.Contains(domain, Constants.BitwardenCloudDomains);
    }

    [Theory]
    [InlineData("https://bitwarden.com/sso-callback")]
    [InlineData("https://bitwarden.eu/sso-callback")]
    [InlineData("https://bitwarden-gov.com/sso-callback")]
    public void BitwardenMobileSsoCallbackUris_ContainsAllRegionCallbacks(string uri)
    {
        Assert.Contains(uri, Constants.BitwardenMobileSsoCallbackUris);
    }

    [Fact]
    public void PasskeyDirectoryReportOrganizations_MatchesLaunchDarklyKey()
    {
        // The client looks this key up by its string value, so it must match the LaunchDarkly flag exactly.
        Assert.Equal("inno-passkey-directory-report-organizations", FeatureFlagKeys.PasskeyDirectoryReportOrganizations);
        Assert.NotEqual(FeatureFlagKeys.PasskeyDirectoryReport, FeatureFlagKeys.PasskeyDirectoryReportOrganizations);
    }

    [Fact]
    public void GetKeys_IncludesPasskeyDirectoryReportOrganizations()
    {
        Assert.Contains(FeatureFlagKeys.PasskeyDirectoryReportOrganizations, FeatureFlagKeys.GetKeys());
    }
}
