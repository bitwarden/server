using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Utilities;
using Xunit;

namespace Bit.Core.Test.SecretsManager.Utilities;

public class SecretExpirationTests
{
    private static readonly DateTime _now = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void GetStatus_NoDate_ReturnsNull()
    {
        Assert.Null(SecretExpiration.GetStatus(null, _now));
    }

    [Theory]
    [InlineData(-365, SecretExpirationStatus.Expired)]
    [InlineData(-1, SecretExpirationStatus.Expired)]
    [InlineData(0, SecretExpirationStatus.Expired)]
    [InlineData(1, SecretExpirationStatus.ExpiringSoon)]
    [InlineData(SecretExpiration.ExpiringSoonThresholdDays, SecretExpirationStatus.ExpiringSoon)]
    [InlineData(SecretExpiration.ExpiringSoonThresholdDays + 1, SecretExpirationStatus.Active)]
    [InlineData(365, SecretExpirationStatus.Active)]
    public void GetStatus_WithDate_ReturnsExpectedStatus(int daysFromNow, SecretExpirationStatus expected)
    {
        Assert.Equal(expected, SecretExpiration.GetStatus(_now.AddDays(daysFromNow), _now));
    }

    [Fact]
    public void GetStatus_OneSecondPastTheThreshold_ReturnsActive()
    {
        var expiresAt = _now.AddDays(SecretExpiration.ExpiringSoonThresholdDays).AddSeconds(1);

        Assert.Equal(SecretExpirationStatus.Active, SecretExpiration.GetStatus(expiresAt, _now));
    }

    [Fact]
    public void ToUtc_Null_ReturnsNull()
    {
        Assert.Null(SecretExpiration.ToUtc(null));
    }

    [Fact]
    public void ToUtc_UtcDate_IsReturnedUnchanged()
    {
        var result = SecretExpiration.ToUtc(_now);

        Assert.Equal(_now, result);
        Assert.Equal(DateTimeKind.Utc, result!.Value.Kind);
    }

    [Fact]
    public void ToUtc_DateWithoutTimeZone_IsTreatedAsUtc()
    {
        var unspecified = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Unspecified);

        var result = SecretExpiration.ToUtc(unspecified);

        Assert.Equal(unspecified.Ticks, result!.Value.Ticks);
        Assert.Equal(DateTimeKind.Utc, result.Value.Kind);
    }

    [Fact]
    public void ToUtc_LocalDate_IsConvertedToUtc()
    {
        var local = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Local);

        var result = SecretExpiration.ToUtc(local);

        Assert.Equal(local.ToUniversalTime(), result);
        Assert.Equal(DateTimeKind.Utc, result!.Value.Kind);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void IsInThePast_ReturnsExpected(int secondsFromNow, bool expected)
    {
        Assert.Equal(expected, SecretExpiration.IsInThePast(_now.AddSeconds(secondsFromNow), _now));
    }
}
