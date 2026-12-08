using Bit.Core.Auth.Services;
using Bit.Core.Auth.Utilities;
using Bit.Core.Settings;
using Fido2NetLib.Objects;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Bit.Core.Test.Auth.Services;

/// <summary>
/// Builds a real <see cref="WebAuthnAlgorithmPolicy"/> for tests of the WebAuthn commands and token provider.
/// </summary>
internal static class WebAuthnAlgorithmPolicyTestHelpers
{
    /// <summary>
    /// An example allowlist that leaves out EdDSA, as a deployment that requires FIPS-validated cryptography sets it.
    /// </summary>
    public const string RestrictedAllowlist = "ES256,RS256";

    /// <summary>
    /// The constructor parameter name of the policy in the commands and the token provider. SutProvider registers
    /// its mocks by parameter name, so a replacement must use the same name.
    /// </summary>
    public const string ParameterName = "webAuthnAlgorithmPolicy";

    public const string RpId = "localhost";
    public const string Origin = "https://localhost:8080";

    /// <summary>
    /// The algorithms that the server offers with <see cref="RestrictedAllowlist"/> in the order
    /// of <see cref="WebAuthnCredentialAlgorithms.PreferenceOrder"/>.
    /// </summary>
    public static IEnumerable<COSE.Algorithm> RestrictedPreferenceOrder()
    {
        var allowed = RestrictedAllowlist.Split(',').Select(Enum.Parse<COSE.Algorithm>).ToHashSet();
        return WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg).Where(allowed.Contains);
    }

    /// <param name="allowedAlgorithms">Comma-separated algorithm names, or <c>null</c> for "not configured".</param>
    public static WebAuthnAlgorithmPolicy Create(string? allowedAlgorithms)
    {
        var globalSettings = new GlobalSettings
        {
            Fido2 = new GlobalSettings.Fido2Settings
            {
                AllowedAlgorithms = allowedAlgorithms?.Split(',').ToList(),
            },
        };
        return new WebAuthnAlgorithmPolicy(globalSettings, Substitute.For<ILogger<WebAuthnAlgorithmPolicy>>());
    }
}
