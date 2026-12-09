using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.JitProvisioning;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.OrganizationUsers.JitProvisioning;

public class JitProvisionOrganizationUserCommandTests
{
    [Theory, BitAutoData]
    public async Task RunAsync_CreatesInvitedOrganizationUser(Guid organizationId)
    {
        var sutProvider = new SutProvider<JitProvisionOrganizationUserCommand>()
            .WithFakeTimeProvider()
            .Create();
        var now = sutProvider.GetDependency<FakeTimeProvider>().GetUtcNow().UtcDateTime;

        var result = await sutProvider.Sut.RunAsync(organizationId, "user@example.com");

        Assert.Equal(organizationId, result.OrganizationId);
        Assert.Equal(OrganizationUserStatusType.Invited, result.Status);
        Assert.Equal(OrganizationUserType.User, result.Type);
        Assert.Equal("user@example.com", result.Email);
        Assert.Null(result.UserId);
        Assert.Null(result.Key);
        Assert.Equal(now, result.CreationDate);
        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1).CreateAsync(result);
    }
}
