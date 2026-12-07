using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Services.Pam.Governance.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Services;

[SutProviderCustomize]
public class GovernanceSensitivityReaderTests
{
    private static PamRotationConfigDetails Config(byte cipher) => new() { CipherId = Id(cipher) };

    private static AccessAuditEvent Access(byte? cipher) =>
        new() { Kind = AccessAuditEventKind.CredentialAccessed, CipherId = cipher is { } c ? Id(c) : null };

    [Theory, BitAutoData]
    public async Task ReadAsync_UnionsRotationConfigsAndCredentialAccess(
        Guid organizationId, SutProvider<GovernanceSensitivityReader> sutProvider)
    {
        var auditReader = sutProvider.GetDependency<IGovernanceAuditReader>();
        auditReader.IsAvailable.Returns(true);
        auditReader.ReadAsync(organizationId, Now.AddDays(-7), Now,
                Arg.Is<IReadOnlyCollection<AccessAuditEventKind>>(k => k.Single() == AccessAuditEventKind.CredentialAccessed))
            .Returns(new GovernanceAuditWalk([Access(2), Access(3), Access(2), Access(null)], Truncated: false));

        var result = await sutProvider.Sut.ReadAsync(organizationId, Now.AddDays(-7), Now, [Config(1), Config(2)]);

        Assert.Equal([Id(1), Id(2), Id(3)], result.CipherIds.OrderBy(i => i));
        Assert.True(result.CredentialAccessIncluded);
    }

    [Theory, BitAutoData]
    public async Task ReadAsync_KillSwitchOn_UsesOnlyRotationAndFlagsTheGap(
        Guid organizationId, SutProvider<GovernanceSensitivityReader> sutProvider)
    {
        var auditReader = sutProvider.GetDependency<IGovernanceAuditReader>();
        auditReader.IsAvailable.Returns(false);

        var result = await sutProvider.Sut.ReadAsync(organizationId, Now.AddDays(-7), Now, [Config(1)]);

        Assert.Equal([Id(1)], result.CipherIds);
        Assert.False(result.CredentialAccessIncluded);
        await auditReader.DidNotReceiveWithAnyArgs().ReadAsync(default, default, default, default!);
    }

    [Theory, BitAutoData]
    public async Task ReadAsync_TruncatedAuditWalk_FlagsTheGapButKeepsWhatWasRead(
        Guid organizationId, SutProvider<GovernanceSensitivityReader> sutProvider)
    {
        var auditReader = sutProvider.GetDependency<IGovernanceAuditReader>();
        auditReader.IsAvailable.Returns(true);
        auditReader.ReadAsync(default, default, default, default!).ReturnsForAnyArgs(
            new GovernanceAuditWalk([Access(5)], Truncated: true));

        var result = await sutProvider.Sut.ReadAsync(organizationId, Now.AddDays(-7), Now, []);

        Assert.Equal([Id(5)], result.CipherIds);
        Assert.False(result.CredentialAccessIncluded);
    }
}
