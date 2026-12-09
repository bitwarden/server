using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Entities;
using Fido2NetLib.Objects;

namespace Bit.Api.Test.Auth.Models.Response.TwoFactor;

/// <summary>
/// Builds a user's two-step login passkeys from objects and saves them with
/// <see cref="User.SetTwoFactorProviders"/>, the serializer that passkey registration uses.
/// </summary>
internal static class WebAuthnTwoFactorTestData
{
    /// <summary>
    /// Saves <paramref name="keys"/> as the user's WebAuthn provider. Each id is the stored key name, such as
    /// <c>Key1</c>.
    /// </summary>
    public static void SetKeys(User user, bool enabled, params (string Id, TwoFactorProvider.WebAuthnData Key)[] keys)
    {
        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.WebAuthn] = new()
            {
                Enabled = enabled,
                MetaData = keys.ToDictionary(k => k.Id, k => (object)k.Key),
            },
        });
    }

    public static TwoFactorProvider.WebAuthnData Key(string name, byte[]? publicKey, bool migrated = false) => new()
    {
        Name = name,
        Descriptor = new PublicKeyCredentialDescriptor([0]),
        PublicKey = publicKey!,
        Migrated = migrated,
        RegDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        AaGuid = Guid.Empty,
    };
}
