using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Bit.Identity.IdentityServer.Oidc;

/// <summary>
/// Validates a discovery document against the configured issuer and records when the metadata was last
/// successfully obtained.
/// </summary>
internal sealed class IssuerMetadataValidator(string issuer, Uri issuerUri, TimeProvider timeProvider)
    : IConfigurationValidator<OpenIdConnectConfiguration>
{
    private long _lastSuccessTicks;

    public DateTimeOffset? LastSuccess => Interlocked.Read(ref _lastSuccessTicks) is var t and > 0
        ? new DateTimeOffset(t, TimeSpan.Zero)
        : null;

    public ConfigurationValidationResult Validate(OpenIdConnectConfiguration configuration)
    {
        if (!string.Equals(configuration.Issuer, issuer, StringComparison.Ordinal))
        {
            return Fail();
        }

        if (!IssuerUrlRules.TryParse(configuration.JwksUri, out var jwksUri) ||
            !IssuerUrlRules.SameOrigin(jwksUri, issuerUri))
        {
            return Fail();
        }

        if (GetUsableKeys(configuration).Count == 0)
        {
            return Fail();
        }

        Interlocked.Exchange(ref _lastSuccessTicks, timeProvider.GetUtcNow().UtcTicks);
        return new ConfigurationValidationResult { Succeeded = true };
    }

    /// <summary>RSA and EC signature keys only; symmetric and other key types are dropped.</summary>
    public static List<SecurityKey> GetUsableKeys(OpenIdConnectConfiguration configuration) =>
        (configuration.JsonWebKeySet?.Keys ?? [])
        .Where(k => (k.Kty == JsonWebAlgorithmsKeyTypes.RSA || k.Kty == JsonWebAlgorithmsKeyTypes.EllipticCurve) &&
                    (k.Use == null || k.Use == "sig"))
        .Cast<SecurityKey>()
        .ToList();

    private static ConfigurationValidationResult Fail() =>
        new() { Succeeded = false, ErrorMessage = "Issuer metadata is not acceptable." };
}
