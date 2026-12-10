using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class UserCipherSceneGuardTests : IClassFixture<InPlaySeederApiApplicationFactory>
{
    private readonly InPlaySeederApiApplicationFactory _factory;

    public UserCipherSceneGuardTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task UserLoginCipherScene_OwnFolder_Succeeds()
    {
        var playId = Guid.NewGuid().ToString();
        var user = await _factory.SeedUserAsync(playId);
        var folderId = await _factory.SeedFolderAsync(playId, user);

        var result = await _factory.PostSceneAsync(playId, nameof(UserLoginCipherScene), LoginRequest(user, folderId));

        var cipherId = result.GetProperty("cipherId").GetGuid();
        Assert.True(await _factory.Data.ReadAsync(db =>
            db.Ciphers.AnyAsync(c => c.Id == cipherId && c.UserId == user.UserId)));
    }

    private static UserLoginCipherScene.Request LoginRequest(SeededUser user, Guid folderId) => new()
    {
        UserId = user.UserId,
        UserKeyB64 = user.UserKeyB64,
        Name = "Login",
        FolderId = folderId
    };
}
