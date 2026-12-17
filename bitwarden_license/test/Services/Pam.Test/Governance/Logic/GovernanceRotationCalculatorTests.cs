using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Services.Pam.Governance.Logic;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Logic;

public class GovernanceRotationCalculatorTests
{
    private static PamRotationConfigDetails Config(
        bool enabled = true, bool hasActiveJob = false, PamTargetSystemMethod method = PamTargetSystemMethod.Automatic,
        DateTime? next = null, DateTime? last = null) => new()
        {
            Id = Guid.NewGuid(),
            CipherId = Guid.NewGuid(),
            Enabled = enabled,
            HasActiveJob = hasActiveJob,
            TargetSystemMethod = method,
            NextRotationDate = next,
            LastRotationDate = last,
        };

    [Fact]
    public void Calculate_PartitionsConfigsIntoRotatingPausedManualAndActive()
    {
        var summary = GovernanceRotationCalculator.Calculate(
        [
            Config(hasActiveJob: true),
            Config(hasActiveJob: true, enabled: false), // running beats paused
            Config(enabled: false),
            Config(method: PamTargetSystemMethod.Manual, next: Now.AddMinutes(-1)),
            Config(),
            Config(next: Now.AddDays(1)),
        ], Now);

        Assert.Equal(6, summary.Configs);
        Assert.Equal(2, summary.Rotating);
        Assert.Equal(1, summary.Paused);
        Assert.Equal(1, summary.AwaitingManualRotation);
        Assert.Equal(2, summary.Active);
    }

    [Fact]
    public void Calculate_Overdue_IsPastDueWhileNeitherPausedNorRunning()
    {
        var summary = GovernanceRotationCalculator.Calculate(
        [
            Config(next: Now.AddHours(-1)),
            Config(method: PamTargetSystemMethod.Manual, next: Now.AddHours(-1)),
            Config(next: Now.AddHours(1)),
            Config(next: null),
            Config(enabled: false, next: Now.AddHours(-1)),
            Config(hasActiveJob: true, next: Now.AddHours(-1)),
        ], Now);

        Assert.Equal(2, summary.Overdue);
    }

    [Fact]
    public void Calculate_NeverRotated_IsNoSuccessfulRotationYet()
    {
        var summary = GovernanceRotationCalculator.Calculate(
            [Config(last: null), Config(last: Now.AddDays(-2)), Config(enabled: false, last: null)], Now);

        Assert.Equal(2, summary.NeverRotated);
    }

    [Fact]
    public void Calculate_NoConfigs_IsAllZero()
    {
        var summary = GovernanceRotationCalculator.Calculate([], Now);

        Assert.Equal(0, summary.Configs + summary.Active + summary.Overdue + summary.NeverRotated);
    }
}
