using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Utilities;
using Bit.Core.Entities;
using Bit.Core.Settings;
using Fido2NetLib.Objects;

namespace Bit.Api.Auth.Models.Response.TwoFactor;

/// <summary>
/// WebAuthn provider details. Hydrated from <see cref="User"/>; embedded by the
/// per-action <c>TwoFactorWebAuthn*ResponseModel</c> wrappers.
/// </summary>
public class TwoFactorWebAuthnDetails
{
    public TwoFactorWebAuthnDetails(User user, GlobalSettings.WebAuthnSettings webAuthnSettings)
    {
        ArgumentNullException.ThrowIfNull(user);

        var provider = user.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn);
        Enabled = provider?.Enabled ?? false;
        Keys = provider?.MetaData?
            .Where(k => k.Key.StartsWith("Key"))
            .Select(k => new KeyModel(k.Key, new TwoFactorProvider.WebAuthnData((dynamic)k.Value), webAuthnSettings));
    }

    public bool Enabled { get; set; }
    public IEnumerable<KeyModel>? Keys { get; set; }

    public class KeyModel
    {
        public KeyModel(string id, TwoFactorProvider.WebAuthnData data,
            GlobalSettings.WebAuthnSettings webAuthnSettings)
        {
            Name = data.Name;
            Id = Convert.ToInt32(id.Replace("Key", string.Empty));
            Migrated = data.Migrated;
            Algorithm = WebAuthnCredentialAlgorithms.GetAlgorithm(data.PublicKey);
            NeedsReview = WebAuthnCredentialAlgorithms.NeedsReview(Algorithm, webAuthnSettings);
        }

        public string? Name { get; set; }
        public int Id { get; set; }
        public bool Migrated { get; set; }

        /// <summary>
        /// The COSE algorithm of the key's public key, serialized as its COSE algorithm identifier, or <c>null</c>
        /// when the key has no readable algorithm.
        /// </summary>
        public COSE.Algorithm? Algorithm { get; set; }

        /// <summary>
        /// Whether the key's algorithm is in <see cref="GlobalSettings.WebAuthnSettings.AlgorithmsNeedingReview"/>.
        /// Informative only: the key still works for login.
        /// </summary>
        public bool NeedsReview { get; set; }
    }
}
