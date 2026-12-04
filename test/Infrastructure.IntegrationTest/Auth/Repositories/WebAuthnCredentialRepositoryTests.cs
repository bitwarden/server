using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Repositories;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Auth.Repositories;

public class WebAuthnCredentialRepositoryTests
{
    /// <summary>
    /// WebAuthn Level 3 allows credential IDs of up to 1023 bytes, which is 1364 characters once
    /// base64url-encoded without padding.
    /// </summary>
    private const int _maxCredentialIdLength = 1364;

    private static WebAuthnCredential NewCredential(Guid userId, string credentialId) =>
        new()
        {
            UserId = userId,
            Name = "Test credential",
            PublicKey = "public-key",
            CredentialId = credentialId,
            Counter = 0,
            Type = "public-key",
            AaGuid = Guid.NewGuid(),
            SupportsPrf = false,
        };

    [DatabaseTheory, DatabaseData]
    public async Task CreateAsync_MaxLengthCredentialId_IsStoredWithoutTruncation(
        IUserRepository userRepository,
        IWebAuthnCredentialRepository webAuthnCredentialRepository)
    {
        var user = await userRepository.CreateTestUserAsync();
        var credentialId = new string('A', _maxCredentialIdLength);

        var created = await webAuthnCredentialRepository.CreateAsync(NewCredential(user.Id, credentialId));

        var stored = await webAuthnCredentialRepository.GetByIdAsync(created.Id, user.Id);
        Assert.NotNull(stored);
        Assert.Equal(credentialId, stored.CredentialId);
    }

    [DatabaseTheory, DatabaseData]
    public async Task UpdateAsync_MaxLengthCredentialId_IsStoredWithoutTruncation(
        IUserRepository userRepository,
        IWebAuthnCredentialRepository webAuthnCredentialRepository)
    {
        var user = await userRepository.CreateTestUserAsync();
        var created = await webAuthnCredentialRepository.CreateAsync(NewCredential(user.Id, "short-id"));

        var credentialId = new string('B', _maxCredentialIdLength);
        created.CredentialId = credentialId;
        await webAuthnCredentialRepository.UpdateAsync(created);

        var stored = await webAuthnCredentialRepository.GetByIdAsync(created.Id, user.Id);
        Assert.NotNull(stored);
        Assert.Equal(credentialId, stored.CredentialId);
    }
}
