using Bit.Core.Exceptions;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.OrganizationFeatures.Queries;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Models;

public class GovernanceWindowTests
{
    [Fact]
    public void Resolve_WithNoBounds_IsTheLastThirtyDays()
    {
        var (start, end) = GovernanceWindow.Resolve(null, null, Now);

        Assert.Equal(Now.AddDays(-30), start);
        Assert.Equal(Now, end);
    }

    [Fact]
    public void Resolve_WithOnlyAnEnd_ReachesThirtyDaysBackFromIt()
    {
        var (start, end) = GovernanceWindow.Resolve(null, Now.AddDays(-10), Now);

        Assert.Equal(Now.AddDays(-40), start);
        Assert.Equal(Now.AddDays(-10), end);
    }

    [Fact]
    public void Resolve_AnEndInTheFuture_IsClampedToNow()
    {
        var (_, end) = GovernanceWindow.Resolve(Now.AddDays(-1), Now.AddDays(5), Now);

        Assert.Equal(Now, end);
    }

    [Fact]
    public void Resolve_AnInvertedPair_IsSwapped()
    {
        var (start, end) = GovernanceWindow.Resolve(Now.AddDays(-1), Now.AddDays(-5), Now);

        Assert.Equal(Now.AddDays(-5), start);
        Assert.Equal(Now.AddDays(-1), end);
    }

    [Fact]
    public void Resolve_ARangeWiderThanRetention_IsRejected()
    {
        Assert.Throws<BadRequestException>(() =>
            GovernanceWindow.Resolve(Now.AddDays(-AccessHistoryWindow.RetentionDays - 1), Now, Now));
    }

    [Fact]
    public void Resolve_ARangeExactlyRetentionWide_IsAccepted()
    {
        var (start, end) = GovernanceWindow.Resolve(Now.AddDays(-AccessHistoryWindow.RetentionDays), Now, Now);

        Assert.Equal(Now.AddDays(-AccessHistoryWindow.RetentionDays), start);
        Assert.Equal(Now, end);
    }

    [Fact]
    public void Resolve_AStartBeforeTheFloor_IsClampedToIt()
    {
        var (start, _) = GovernanceWindow.Resolve(Now.AddDays(-95), Now.AddDays(-10), Now);

        Assert.Equal(Now.AddDays(-AccessHistoryWindow.RetentionDays), start);
    }

    [Fact]
    public void Resolve_AWindowEntirelyInTheFuture_CollapsesToNow()
    {
        var (start, end) = GovernanceWindow.Resolve(Now.AddDays(2), Now.AddDays(3), Now);

        Assert.Equal(Now, start);
        Assert.Equal(Now, end);
    }
}
