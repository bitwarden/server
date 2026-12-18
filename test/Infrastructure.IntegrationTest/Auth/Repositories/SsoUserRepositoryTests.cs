using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Repositories;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Auth.Repositories;

public class SsoUserRepositoryTests
{
    [Theory, DatabaseData]
    public async Task GetManyByUserIdAsync_ReturnsOnlyTheUsersSsoLinks(
        ISsoUserRepository ssoUserRepository,
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository)
    {
        var user = await userRepository.CreateTestUserAsync();
        var otherUser = await userRepository.CreateTestUserAsync("other");
        var organization1 = await organizationRepository.CreateTestOrganizationAsync();
        var organization2 = await organizationRepository.CreateTestOrganizationAsync();

        var ssoUser1 = await ssoUserRepository.CreateAsync(new SsoUser
        {
            UserId = user.Id,
            OrganizationId = organization1.Id,
            ExternalId = Guid.NewGuid().ToString()
        });
        var ssoUser2 = await ssoUserRepository.CreateAsync(new SsoUser
        {
            UserId = user.Id,
            OrganizationId = organization2.Id,
            ExternalId = Guid.NewGuid().ToString()
        });
        await ssoUserRepository.CreateAsync(new SsoUser
        {
            UserId = otherUser.Id,
            OrganizationId = organization1.Id,
            ExternalId = Guid.NewGuid().ToString()
        });

        var results = await ssoUserRepository.GetManyByUserIdAsync(user.Id);

        Assert.Equal(
            new[] { ssoUser1.Id, ssoUser2.Id }.Order(),
            results.Select(su => su.Id).Order());
    }
}
