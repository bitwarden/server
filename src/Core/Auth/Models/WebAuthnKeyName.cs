namespace Bit.Core.Auth.Models;

/// <summary>
/// Names of saved WebAuthn credentials in the <see cref="TwoFactorProvider.MetaData"/> of a
/// <see cref="Enums.TwoFactorProviderType.WebAuthn"/> provider. A saved credential is stored as
/// <c>Key{id}</c>, for example <c>Key1</c>.
/// </summary>
/// <remarks>
/// <para>
/// WebAuthn only. The YubiKey and Authenticator providers also use metadata names that start with
/// "Key", but with a different meaning. Do not use these helpers for them.
/// </para>
/// <para>
/// During registration the same metadata also holds a <c>pending</c> entry with the registration
/// options. The prefix check excludes that entry, so it is not counted or listed as a saved credential.
/// </para>
/// </remarks>
public static class WebAuthnKeyName
{
    /// <summary>Prefix of the metadata name of every saved WebAuthn credential.</summary>
    public const string Prefix = "Key";

    /// <summary>Returns true when <paramref name="metaDataName"/> names a saved WebAuthn credential.</summary>
    public static bool IsKeyName(string metaDataName) => metaDataName.StartsWith(Prefix);

    /// <summary>Builds the metadata name of the saved WebAuthn credential with the given id.</summary>
    public static string ToKeyName(int id) => $"{Prefix}{id}";

    /// <summary>Parses the credential id from a name built by <see cref="ToKeyName"/>.</summary>
    /// <exception cref="FormatException">The name does not contain a valid integer after the prefix.</exception>
    public static int ToId(string keyName) => Convert.ToInt32(keyName.Replace(Prefix, string.Empty));
}
