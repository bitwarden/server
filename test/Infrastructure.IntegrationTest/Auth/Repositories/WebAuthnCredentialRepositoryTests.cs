using System.Security.Cryptography;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Repositories;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Auth.Repositories;

public class WebAuthnCredentialRepositoryTests
{
    /// <summary>
    /// Longer than any public key an authenticator can register today: an RSA-4096 key is 704 characters, and a
    /// post-quantum ML-DSA-87 key is about 3,500 characters.
    /// </summary>
    private const int _longPublicKeyLength = 4000;

    /// <summary>
    /// A log-in-with-passkey credential keeps its full public key. A key cut short in storage can never verify a
    /// login, so the passkey would save but never work.
    /// </summary>
    [Theory, DatabaseData]
    public async Task CreateAsync_LongPublicKey_ReadsBackUnchanged(
        IWebAuthnCredentialRepository sut,
        IUserRepository userRepository)
    {
        var user = await userRepository.CreateTestUserAsync();
        var publicKey = NewBase64UrlString(_longPublicKeyLength);

        var created = await sut.CreateAsync(NewCredential(user.Id, publicKey));

        var stored = await sut.GetByIdAsync(created.Id);
        Assert.NotNull(stored);
        Assert.Equal(publicKey, stored.PublicKey);
        var storedForUser = await sut.GetByIdAsync(created.Id, user.Id);
        Assert.NotNull(storedForUser);
        Assert.Equal(publicKey, storedForUser.PublicKey);
    }

    /// <summary>
    /// Updating a log-in-with-passkey credential, as a login does to save the signature counter, keeps its full public
    /// key.
    /// </summary>
    [Theory, DatabaseData]
    public async Task ReplaceAsync_LongPublicKey_ReadsBackUnchanged(
        IWebAuthnCredentialRepository sut,
        IUserRepository userRepository)
    {
        var user = await userRepository.CreateTestUserAsync();
        var credential = await sut.CreateAsync(NewCredential(user.Id, NewBase64UrlString(103)));
        var publicKey = NewBase64UrlString(_longPublicKeyLength);

        credential.PublicKey = publicKey;
        credential.Counter = 1;
        await sut.ReplaceAsync(credential);

        var stored = Assert.Single(await sut.GetManyByUserIdAsync(user.Id));
        Assert.Equal(publicKey, stored.PublicKey);
        Assert.Equal(1, stored.Counter);
    }

    private static WebAuthnCredential NewCredential(Guid userId, string publicKey) => new()
    {
        UserId = userId,
        Name = "Test passkey",
        PublicKey = publicKey,
        CredentialId = NewBase64UrlString(43),
        Counter = 0,
        Type = "none",
        AaGuid = Guid.Empty,
        SupportsPrf = false,
    };

    private static string NewBase64UrlString(int length) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(length))
            .Replace('+', '-')
            .Replace('/', '_')[..length];
}
