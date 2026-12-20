using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.KeyManagement.Enums;
using Bit.Core.KeyManagement.Repositories;
using Bit.Core.Repositories;
using Xunit;

namespace Bit.Api.IntegrationTest.Auth.Keys;

public class PostKeysTests : IClassFixture<ApiApplicationFactory>, IDisposable
{
    private const string _route = "/accounts/keys";
    private const string _wrappedPrivateKey = "7.AOs41Hd8OQiCPXjyJKCiDA==";
    private const string _wrappedSigningKey = "7.DRv74Kg1RSlFSam1MNFlGD==";
    private const string _userKeyId = "0123456789abcdef0123456789abcdef";

    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;

    public PostKeysTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
    }

    public void Dispose() => _client.Dispose();

    [Fact]
    public async Task PostKeys_V2AccountKeys_StoresAccountKeysAndUserKeyId()
    {
        // Arrange
        var email = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(email);
        await _loginHelper.LoginAsync(email);

        var userRepository = _factory.GetService<IUserRepository>();
        var user = await userRepository.GetByEmailAsync(email);
        Assert.NotNull(user);
        user.PublicKey = null;
        user.PrivateKey = null;
        await userRepository.ReplaceAsync(user);

        var request = new
        {
            publicKey = "publicKey",
            encryptedPrivateKey = _wrappedPrivateKey,
            userKeyId = _userKeyId,
            accountKeys = new
            {
                userKeyEncryptedAccountPrivateKey = _wrappedPrivateKey,
                accountPublicKey = "publicKey",
                publicKeyEncryptionKeyPair = new
                {
                    wrappedPrivateKey = _wrappedPrivateKey,
                    publicKey = "publicKey",
                    signedPublicKey = "signedPublicKey",
                },
                signatureKeyPair = new
                {
                    signatureAlgorithm = "ed25519",
                    wrappedSigningKey = _wrappedSigningKey,
                    verifyingKey = "verifyingKey",
                },
                securityState = new { securityVersion = 2, securityState = "v2" },
            },
        };

        // Act
        var response = await _client.PostAsJsonAsync(_route, request);

        // Assert
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"Expected success but got {response.StatusCode}: {content}");

        var updatedUser = await userRepository.GetByIdAsync(user.Id);
        Assert.NotNull(updatedUser);
        Assert.Equal("publicKey", updatedUser.PublicKey);
        Assert.Equal(_wrappedPrivateKey, updatedUser.PrivateKey);
        Assert.Equal("signedPublicKey", updatedUser.SignedPublicKey);
        Assert.Equal("v2", updatedUser.SecurityState);
        Assert.Equal(2, updatedUser.SecurityVersion);
        Assert.Equal(_userKeyId, updatedUser.UserKeyId);

        var signatureKeyPair = await _factory.GetService<IUserSignatureKeyPairRepository>()
            .GetByUserIdAsync(user.Id);
        Assert.NotNull(signatureKeyPair);
        Assert.Equal(SignatureAlgorithm.Ed25519, signatureKeyPair.SignatureAlgorithm);
        Assert.Equal(_wrappedSigningKey, signatureKeyPair.WrappedSigningKey);
        Assert.Equal("verifyingKey", signatureKeyPair.VerifyingKey);
    }
}
