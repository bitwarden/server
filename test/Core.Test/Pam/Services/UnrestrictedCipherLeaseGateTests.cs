using Bit.Core.Pam.Services;
using Bit.Core.Vault.Entities;
using Xunit;

namespace Bit.Core.Test.Pam.Services;

public class UnrestrictedCipherLeaseGateTests
{
    [Fact]
    public async Task GetOrganizationGatedCipherIdsAsync_GatesNothing()
    {
        var gated = await new UnrestrictedCipherLeaseGate().GetOrganizationGatedCipherIdsAsync(Guid.NewGuid(),
            [Guid.NewGuid()]);

        Assert.Empty(gated);
    }

    [Fact]
    public async Task EnsureCanReadAttachmentAsync_Allows()
    {
        await new UnrestrictedCipherLeaseGate().EnsureCanReadAttachmentAsync(Guid.NewGuid(),
            new Cipher { Id = Guid.NewGuid(), OrganizationId = Guid.NewGuid() });
    }

    [Fact]
    public async Task EnsureCanReadAttachmentAsAdminAsync_Allows()
    {
        var organizationId = Guid.NewGuid();
        await new UnrestrictedCipherLeaseGate().EnsureCanReadAttachmentAsAdminAsync(Guid.NewGuid(), organizationId,
            new Cipher { Id = Guid.NewGuid(), OrganizationId = organizationId });
    }
}
