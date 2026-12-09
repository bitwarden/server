using System.Formats.Cbor;
using System.Security.Cryptography;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Fido2NetLib.Objects;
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

    /// <summary>
    /// A log-in-with-passkey credential with an RSA public key keeps a key that still verifies the signatures of its
    /// authenticator. An RSA-2048 key is 363 characters.
    /// </summary>
    [Theory, DatabaseData]
    public async Task CreateAsync_RsaPublicKey_VerifiesSignature(
        IWebAuthnCredentialRepository sut,
        IUserRepository userRepository)
    {
        var user = await userRepository.CreateTestUserAsync();
        using var rsa = RSA.Create(2048);
        var created = await sut.CreateAsync(
            NewCredential(user.Id, CoreHelpers.Base64UrlEncode(GetRs256CosePublicKey(rsa))));
        var data = RandomNumberGenerator.GetBytes(32);
        var signature = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        var stored = await sut.GetByIdAsync(created.Id);

        Assert.NotNull(stored);
        var storedKey = new CredentialPublicKey(CoreHelpers.Base64UrlDecode(stored.PublicKey));
        Assert.True(storedKey.Verify(data, signature));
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

    /// <summary>
    /// Writes the RSA public key as an RS256 COSE_Key map (kty 3, alg -257, n, e), the form an authenticator sends.
    /// </summary>
    private static byte[] GetRs256CosePublicKey(RSA rsa)
    {
        var parameters = rsa.ExportParameters(includePrivateParameters: false);
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(4);
        writer.WriteInt32((int)COSE.KeyCommonParameter.KeyType);
        writer.WriteInt32((int)COSE.KeyType.RSA);
        writer.WriteInt32((int)COSE.KeyCommonParameter.Alg);
        writer.WriteInt32((int)COSE.Algorithm.RS256);
        writer.WriteInt32((int)COSE.KeyTypeParameter.N);
        writer.WriteByteString(parameters.Modulus!);
        writer.WriteInt32((int)COSE.KeyTypeParameter.E);
        writer.WriteByteString(parameters.Exponent!);
        writer.WriteEndMap();
        return writer.Encode();
    }
}
