using Bit.Core.Entities;
using Bit.Core.Repositories;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Repositories;

public class PlayItemRepositoryTests
{
    [Theory, DatabaseData]
    public async Task CreateAsync_ForUser_Works(IPlayItemRepository playItemRepository, IUserRepository userRepository)
    {
        var user = await userRepository.CreateTestUserAsync();
        var playId = Guid.NewGuid().ToString();

        await playItemRepository.CreateAsync(PlayItem.Create(user, playId));

        var playItem = Assert.Single(await playItemRepository.GetByPlayIdAsync(playId));
        Assert.Equal(user.Id, playItem.UserId);
    }
}
