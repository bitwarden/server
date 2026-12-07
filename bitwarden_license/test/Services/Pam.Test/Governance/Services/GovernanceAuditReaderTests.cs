using Bit.Core;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Governance.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bitwarden.Server.Sdk.Features;
using NSubstitute;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Services;

[SutProviderCustomize]
public class GovernanceAuditReaderTests
{
    private static readonly AccessAuditEventKind[] _kinds = [AccessAuditEventKind.RuleCreated];

    private static List<AccessAuditEvent> Page(int count, DateTime newest) =>
        Enumerable.Range(0, count)
            .Select(i => new AccessAuditEvent
            {
                Id = Guid.NewGuid(),
                OccurredDate = newest.AddSeconds(-i),
                Kind = AccessAuditEventKind.RuleCreated,
            })
            .ToList();

    [Theory, BitAutoData]
    public void IsAvailable_FollowsTheKillSwitch(SutProvider<GovernanceAuditReader> sutProvider)
    {
        sutProvider.GetDependency<IFeatureService>().IsEnabled(FeatureFlagKeys.PamDisableSqlAuditLogging).Returns(true);
        Assert.False(sutProvider.Sut.IsAvailable);

        sutProvider.GetDependency<IFeatureService>().IsEnabled(FeatureFlagKeys.PamDisableSqlAuditLogging).Returns(false);
        Assert.True(sutProvider.Sut.IsAvailable);
    }

    [Theory, BitAutoData]
    public async Task ReadAsync_AShortPage_EndsTheWalkWithoutTruncation(
        Guid organizationId, SutProvider<GovernanceAuditReader> sutProvider)
    {
        sutProvider.GetDependency<IAccessAuditEventRepository>()
            .GetPageByOrganizationIdAsync(organizationId, Arg.Any<AccessAuditTrailFilter>())
            .Returns(Page(3, Now));

        var walk = await sutProvider.Sut.ReadAsync(organizationId, Now.AddDays(-1), Now, _kinds);

        Assert.Equal(3, walk.Events.Count);
        Assert.False(walk.Truncated);
        await sutProvider.GetDependency<IAccessAuditEventRepository>().Received(1)
            .GetPageByOrganizationIdAsync(organizationId, Arg.Is<AccessAuditTrailFilter>(f =>
                f.Since == Now.AddDays(-1) && f.Until == Now && f.Kinds.SequenceEqual(_kinds)
                && f.PageSize == GovernanceAuditReader.PageSize && f.Before == null));
    }

    [Theory, BitAutoData]
    public async Task ReadAsync_AFullPage_ResumesFromItsLastRow(
        Guid organizationId, SutProvider<GovernanceAuditReader> sutProvider)
    {
        var first = Page(GovernanceAuditReader.PageSize, Now);
        var filters = new List<AccessAuditTrailFilter>();
        sutProvider.GetDependency<IAccessAuditEventRepository>()
            .GetPageByOrganizationIdAsync(organizationId, Arg.Do<AccessAuditTrailFilter>(filters.Add))
            .Returns(first, Page(2, Now.AddHours(-1)));

        var walk = await sutProvider.Sut.ReadAsync(organizationId, Now.AddDays(-1), Now, _kinds);

        Assert.Equal(GovernanceAuditReader.PageSize + 2, walk.Events.Count);
        Assert.False(walk.Truncated);
        Assert.Equal(2, filters.Count);
        Assert.Equal(new AccessAuditEventCursor(first[^1].OccurredDate, first[^1].Id), filters[1].Before);
    }

    [Theory, BitAutoData]
    public async Task ReadAsync_NeverEndingPages_StopAtTheCapAndReportTruncation(
        Guid organizationId, SutProvider<GovernanceAuditReader> sutProvider)
    {
        sutProvider.GetDependency<IAccessAuditEventRepository>()
            .GetPageByOrganizationIdAsync(organizationId, Arg.Any<AccessAuditTrailFilter>())
            .Returns(_ => Page(GovernanceAuditReader.PageSize, Now));

        var walk = await sutProvider.Sut.ReadAsync(organizationId, Now.AddDays(-1), Now, _kinds);

        Assert.True(walk.Truncated);
        Assert.Equal(GovernanceAuditReader.MaxEvents, walk.Events.Count);
        await sutProvider.GetDependency<IAccessAuditEventRepository>()
            .Received(GovernanceAuditReader.MaxPages)
            .GetPageByOrganizationIdAsync(organizationId, Arg.Any<AccessAuditTrailFilter>());
    }
}
