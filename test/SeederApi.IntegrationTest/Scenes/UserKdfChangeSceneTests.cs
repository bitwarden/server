using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.RustSDK;
using Bit.Seeder.Models;
using Bit.Seeder.Scenes;
using Duende.IdentityModel.Client;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class UserKdfChangeSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private const string Password = "asdfasdfasdf";

    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;
    private readonly string _playId = Guid.NewGuid().ToString();

    public UserKdfChangeSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateClient();
        _client.SetBasicAuthentication(_factory.Username, _factory.Password);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var deleteResponse = await _client.DeleteAsync($"/seed/{_playId}");
        deleteResponse.EnsureSuccessStatusCode();
        _client.Dispose();
    }

    [Fact]
    public async Task SeedAsync_Pbkdf2Iterations_StoresNewKdfAndMasterPasswordHash()
    {
        var seeded = await _client.SeedUserAsync(_playId);
        var before = await GetUserAsync(seeded.UserId);

        var result = await _client.PostSceneAsync(_playId, nameof(UserKdfChangeScene), new UserKdfChangeScene.Request
        {
            UserId = seeded.UserId,
            Password = Password,
            KdfIterations = KdfConstants.PBKDF2_ITERATIONS.Default
        });

        Assert.Equal(KdfConstants.PBKDF2_ITERATIONS.Default, result.GetProperty("kdfIterations").GetInt32());
        Assert.False(result.GetProperty("needsKdfUpdate").GetBoolean());

        var after = await GetUserAsync(seeded.UserId);
        Assert.Equal(KdfType.PBKDF2_SHA256, after.Kdf);
        Assert.Equal(KdfConstants.PBKDF2_ITERATIONS.Default, after.KdfIterations);
        Assert.NotEqual(before.Key, after.Key);
        Assert.NotNull(after.LastKdfChangeDate);
        Assert.Equal(before.SecurityStamp, after.SecurityStamp);
        AssertMasterPasswordHashMatches(after, KdfConstants.PBKDF2_ITERATIONS.Default);
    }

    [Fact]
    public async Task SeedAsync_StrongThenWeakPbkdf2_RewrapsUserKeyEachTime()
    {
        var seeded = await _client.SeedUserAsync(_playId);
        await _client.PostSceneAsync(_playId, nameof(UserKdfChangeScene), new UserKdfChangeScene.Request
        {
            UserId = seeded.UserId,
            Password = Password,
            KdfIterations = KdfConstants.PBKDF2_ITERATIONS.Default
        });

        var weak = await _client.PostSceneAsync(_playId, nameof(UserKdfChangeScene), new UserKdfChangeScene.Request
        {
            UserId = seeded.UserId,
            Password = Password,
            KdfIterations = UserSeed.DefaultKdfIterations
        });

        Assert.True(weak.GetProperty("needsKdfUpdate").GetBoolean());
        var after = await GetUserAsync(seeded.UserId);
        Assert.Equal(UserSeed.DefaultKdfIterations, after.KdfIterations);
        AssertMasterPasswordHashMatches(after, UserSeed.DefaultKdfIterations);
    }

    private async Task<User> GetUserAsync(Guid userId) =>
        await _factory.QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == userId));

    private void AssertMasterPasswordHashMatches(User user, int pbkdf2Iterations)
    {
        var expectedHash = RustSdkService.GenerateUserKeys(user.Email, Password, pbkdf2Iterations).MasterPasswordHash;
        using var scope = _factory.Services.CreateScope();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
        Assert.NotEqual(PasswordVerificationResult.Failed,
            passwordHasher.VerifyHashedPassword(user, user.MasterPassword!, expectedHash));
    }
}
