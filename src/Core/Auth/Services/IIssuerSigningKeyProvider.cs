using Microsoft.IdentityModel.Tokens;

namespace Bit.Core.Auth.Services;

/// <summary>
/// Supplies the token signing keys published by an external OpenID Connect issuer.
/// </summary>
public interface IIssuerSigningKeyProvider
{
    /// <summary>
    /// Gets the signing keys for <paramref name="issuer"/>. When <paramref name="keyId"/> is supplied and is not
    /// among the cached keys, a rate-limited refresh of the issuer metadata is attempted.
    /// </summary>
    /// <param name="issuer">The configured issuer URL, compared exactly against the discovery document.</param>
    /// <param name="keyId">The <c>kid</c> from the token header, if any.</param>
    /// <returns>
    /// The RSA and EC signing keys, or <c>null</c> when the keys could not be obtained for any reason. Callers must
    /// treat <c>null</c> as a generic failure; no failure detail is exposed.
    /// </returns>
    Task<IReadOnlyList<SecurityKey>?> GetSigningKeysAsync(string issuer, string? keyId = null,
        CancellationToken cancellationToken = default);
}
