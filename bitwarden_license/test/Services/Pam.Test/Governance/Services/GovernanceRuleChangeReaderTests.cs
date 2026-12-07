using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Services;

[SutProviderCustomize]
public class GovernanceRuleChangeReaderTests
{
    private static AccessAuditEvent Event(
        AccessAuditEventKind kind, byte? rule, DateTime at, AccessAuditEventPhase phase = AccessAuditEventPhase.Outcome) =>
        new()
        {
            Kind = kind,
            Phase = phase,
            AccessRuleId = rule is { } r ? Id(r) : null,
            OccurredDate = at,
            ActorId = Guid.NewGuid(),
            ActorEmail = "admin@example.com",
            RuleName = "Production database",
        };

    [Theory, BitAutoData]
    public async Task ReadAsync_KeepsConfirmedChangesOnly_NewestFirst(
        Guid organizationId, SutProvider<GovernanceRuleChangeReader> sutProvider)
    {
        sutProvider.GetDependency<IGovernanceAuditReader>()
            .ReadAsync(organizationId, Now.AddDays(-1), Now, Arg.Any<IReadOnlyCollection<AccessAuditEventKind>>())
            .Returns(new GovernanceAuditWalk(
            [
                Event(AccessAuditEventKind.RuleCreated, 1, Now.AddHours(-5)),
                Event(AccessAuditEventKind.RuleUpdated, 1, Now.AddHours(-1)),
                // An in-doubt attempt, and a creation attempt that carries no rule id, are not confirmed changes.
                Event(AccessAuditEventKind.RuleDeleted, 2, Now.AddHours(-2), AccessAuditEventPhase.Attempt),
                Event(AccessAuditEventKind.RuleCreated, null, Now.AddHours(-6)),
                Event(AccessAuditEventKind.RuleDeleted, 3, Now.AddHours(-3)),
            ], Truncated: true));

        var changes = await sutProvider.Sut.ReadAsync(organizationId, Now.AddDays(-1), Now);

        Assert.True(changes.Truncated);
        Assert.Equal(
            [
                new GovernanceRuleChange(Id(1), AccessAuditEventKind.RuleUpdated, Now.AddHours(-1)),
                new GovernanceRuleChange(Id(3), AccessAuditEventKind.RuleDeleted, Now.AddHours(-3)),
                new GovernanceRuleChange(Id(1), AccessAuditEventKind.RuleCreated, Now.AddHours(-5)),
            ],
            changes.All);
    }

    [Theory, BitAutoData]
    public async Task ReadAsync_AsksOnlyForTheThreeRuleKinds(
        Guid organizationId, SutProvider<GovernanceRuleChangeReader> sutProvider)
    {
        sutProvider.GetDependency<IGovernanceAuditReader>()
            .ReadAsync(default, default, default, default!).ReturnsForAnyArgs(new GovernanceAuditWalk([], false));

        await sutProvider.Sut.ReadAsync(organizationId, Now.AddDays(-1), Now);

        await sutProvider.GetDependency<IGovernanceAuditReader>().Received(1).ReadAsync(
            organizationId, Now.AddDays(-1), Now,
            Arg.Is<IReadOnlyCollection<AccessAuditEventKind>>(k =>
                k.OrderBy(x => x).SequenceEqual(new[]
                {
                    AccessAuditEventKind.RuleCreated, AccessAuditEventKind.RuleUpdated, AccessAuditEventKind.RuleDeleted,
                })));
    }
}
