using System.Text.Json;
using Bit.Core.Auth.Enums;
using Bit.Seeder.Scenes;
using Bit.Test.Common.Helpers;
using Duende.IdentityModel.Client;
using Microsoft.EntityFrameworkCore;
using OtpNet;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class SingleUserSceneTwoFactorTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;
    private readonly string _playId = Guid.NewGuid().ToString();

    public SingleUserSceneTwoFactorTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateClient();
        _client.SetBasicAuthentication(_factory.Username, _factory.Password);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var deleteResponse = await _client.DeleteAsync($"/seed/{_playId}");
        await Assert.SuccessResponseAsync(deleteResponse);
        _client.Dispose();
    }

    [Fact]
    public async Task SeedAsync_AuthenticatorAndYubiKeyWithoutPremium_PersistsBothProvidersAndReturnsSecrets()
    {
        var result = await _client.PostSceneAsync(_playId, nameof(SingleUserScene), new SingleUserScene.Request
        {
            Email = $"2fa-{Guid.NewGuid():N}@example.com",
            Password = "asdfasdfasdf",
            EmailVerified = true,
            EnrollInAuthenticator2Fa = true,
            EnrollInYubiKey2Fa = true
        });

        var userId = result.GetProperty("userId").GetGuid();
        var authenticatorKey = result.GetProperty("authenticatorKey").GetString();
        var yubiKeyId = result.GetProperty("yubiKeyId").GetString();
        var recoveryCode = result.GetProperty("twoFactorRecoveryCode").GetString();

        Assert.NotNull(authenticatorKey);
        Assert.Equal(20, Base32Encoding.ToBytes(authenticatorKey).Length);
        Assert.NotNull(yubiKeyId);
        Assert.Matches("^[cbdefghijklnrtuv]{12}$", yubiKeyId);
        Assert.False(string.IsNullOrEmpty(recoveryCode));

        var user = await _factory.QueryAsync(db => db.Users.SingleAsync(u => u.Id == userId));
        Assert.False(user.Premium);
        Assert.Equal(recoveryCode, user.TwoFactorRecoveryCode);

        var providers = user.GetTwoFactorProviders();
        Assert.NotNull(providers);
        Assert.Equal(2, providers.Count);

        var authenticator = providers[TwoFactorProviderType.Authenticator];
        Assert.True(authenticator.Enabled);
        Assert.Equal(authenticatorKey, authenticator.MetaData["Key"]?.ToString());

        var yubiKey = providers[TwoFactorProviderType.YubiKey];
        Assert.True(yubiKey.Enabled);
        Assert.Equal(yubiKeyId, yubiKey.MetaData["Key1"]?.ToString());
    }

    [Fact]
    public async Task SeedAsync_NoTwoFactorFlags_PersistsNoProvidersAndReturnsNoSecrets()
    {
        var result = await _client.PostSceneAsync(_playId, nameof(SingleUserScene), new SingleUserScene.Request
        {
            Email = $"no2fa-{Guid.NewGuid():N}@example.com",
            Password = "asdfasdfasdf",
            EmailVerified = true
        });

        var userId = result.GetProperty("userId").GetGuid();
        Assert.Equal(JsonValueKind.Null, result.GetProperty("authenticatorKey").ValueKind);
        Assert.Equal(JsonValueKind.Null, result.GetProperty("yubiKeyId").ValueKind);

        var user = await _factory.QueryAsync(db => db.Users.SingleAsync(u => u.Id == userId));
        Assert.Null(user.TwoFactorProviders);
        Assert.Null(user.TwoFactorRecoveryCode);
    }
}
