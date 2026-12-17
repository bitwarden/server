using Bit.Core.Exceptions;
using Bit.Pam.Enums;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries;
using Bit.Services.Pam.Governance.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Queries;

[SutProviderCustomize]
public class ListGovernanceRuleChangesQueryTests
{
    private static SutProvider<ListGovernanceRuleChangesQuery> Setup(
        Guid organizationId, bool auditAvailable = true, params GovernanceRuleChange[] changes)
    {
        var sutProvider = new SutProvider<ListGovernanceRuleChangesQuery>().WithFakeTimeProvider().Create();
        sutProvider.GetDependency<FakeTimeProvider>().SetUtcNow(Now);
        sutProvider.GetDependency<IGovernanceAuditReader>().IsAvailable.Returns(auditAvailable);
        sutProvider.GetDependency<IGovernanceRuleChangeReader>()
            .ReadAsync(organizationId, Now.AddDays(-30), Now)
            .Returns(new GovernanceRuleChanges(changes, Truncated: true));
        return sutProvider;
    }

    private static GovernanceRuleChange Change(byte rule, int hoursAgo) =>
        new(Id(rule), AccessAuditEventKind.RuleUpdated, Now.AddHours(-hoursAgo));

    [Theory, BitAutoData]
    public async Task ListAsync_PagesTheChangesAndCarriesTruncation(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, true, Change(1, 1), Change(2, 2), Change(3, 3));

        var first = await sutProvider.Sut.ListAsync(organizationId, null, null, 0, 2);
        var second = await sutProvider.Sut.ListAsync(organizationId, null, null, first.Page.NextOffset!.Value, 2);

        Assert.Equal(3, first.Page.TotalCount);
        Assert.Equal([Id(1), Id(2)], first.Page.Items.Select(c => c.RuleId));
        Assert.Equal([Id(3)], second.Page.Items.Select(c => c.RuleId));
        Assert.Null(second.Page.NextOffset);
        Assert.True(first.Truncated);
    }

    [Theory, BitAutoData]
    public async Task ListAsync_AuditKillSwitchOn_IsNotFound(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, auditAvailable: false);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            sutProvider.Sut.ListAsync(organizationId, null, null, 0, 10));

        await sutProvider.GetDependency<IGovernanceRuleChangeReader>().DidNotReceiveWithAnyArgs()
            .ReadAsync(default, default, default);
    }

    [Theory, BitAutoData]
    public async Task ListAsync_ARangeBeyondRetention_IsRejected(Guid organizationId)
    {
        var sutProvider = Setup(organizationId);

        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.ListAsync(organizationId, Now.AddDays(-91), Now, 0, 10));
    }
}
