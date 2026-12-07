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
    /// The allowlist that the FedRAMP deployment sets.
    /// </summary>
    public const string FedRampAllowlist = "ES256,RS256";

    /// <summary>
    /// The constructor parameter name of the policy in the commands and the token provider. SutProvider registers
    /// its mocks by parameter name, so a replacement must use the same name.
    /// </summary>
    public const string ParameterName = "webAuthnAlgorithmPolicy";

    public const string RpId = "localhost";
    public const string Origin = "https://localhost:8080";

    /// <summary>
    /// The algorithms that the server offers with the FedRAMP allowlist: <see cref="FedRampAllowlist"/> in the order
    /// of <see cref="WebAuthnCredentialAlgorithms.PreferenceOrder"/>.
    /// </summary>
    public static IEnumerable<COSE.Algorithm> FedRampPreferenceOrder()
    {
        var allowed = FedRampAllowlist.Split(',').Select(Enum.Parse<COSE.Algorithm>).ToHashSet();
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
