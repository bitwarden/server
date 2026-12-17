using System.Text.Json;
using Bit.Core.Auth.Services;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Bit.Core.Auth.Identity.ExternalJwt;

public interface IExternalJwtValidator
{
    Task<ExternalJwtValidationResult> ValidateAsync(string token, string issuer, string audience,
        CancellationToken cancellationToken = default);
}

/// <summary>Tunable limits for external JWT validation. Defaults are the maximums.</summary>
public class ExternalJwtValidatorOptions
{
    public TimeSpan ClockSkew { get; set; } = ExternalJwtValidator.DefaultClockSkew;
    public TimeSpan MaxLifetime { get; set; } = ExternalJwtValidator.DefaultMaxLifetime;
}

/// <summary>
/// Validates JWTs issued by an external OIDC provider. All validation rules live in
/// <see cref="BuildParameters"/> so there is exactly one parameter set.
/// </summary>
public class ExternalJwtValidator : IExternalJwtValidator
{
    public const int MaxTokenBytes = 8 * 1024;
    public static readonly TimeSpan DefaultClockSkew = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan DefaultMaxLifetime = TimeSpan.FromSeconds(3660);

    public static readonly string[] AllowedAlgorithms =
    [
        SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSha384, SecurityAlgorithms.RsaSha512,
        SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.RsaSsaPssSha384, SecurityAlgorithms.RsaSsaPssSha512,
        SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.EcdsaSha384, SecurityAlgorithms.EcdsaSha512,
    ];

    private readonly IIssuerSigningKeyProvider _keyProvider;
    private readonly TimeProvider _timeProvider;
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };

    private readonly TimeSpan _clockSkew;
    private readonly TimeSpan _maxLifetime;

    public ExternalJwtValidator(IIssuerSigningKeyProvider keyProvider, TimeProvider timeProvider,
        ExternalJwtValidatorOptions? options = null)
    {
        _keyProvider = keyProvider;
        _timeProvider = timeProvider;
        _clockSkew = options?.ClockSkew ?? DefaultClockSkew;
        _maxLifetime = options?.MaxLifetime ?? DefaultMaxLifetime;
    }

    public async Task<ExternalJwtValidationResult> ValidateAsync(string token, string issuer, string audience,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(issuer) || string.IsNullOrEmpty(audience))
        {
            return ExternalJwtValidationResult.Fail(ExternalJwtFailure.Malformed);
        }

        // Cap applies to the raw string before any parsing.
        if (token.Length > MaxTokenBytes)
        {
            return ExternalJwtValidationResult.Fail(ExternalJwtFailure.TokenTooLarge);
        }

        JsonWebToken jwt;
        try
        {
            jwt = _handler.ReadJsonWebToken(token);
        }
        catch (Exception)
        {
            return ExternalJwtValidationResult.Fail(ExternalJwtFailure.Malformed);
        }

        if (!AllowedAlgorithms.Contains(jwt.Alg, StringComparer.Ordinal))
        {
            return ExternalJwtValidationResult.Fail(ExternalJwtFailure.UnsupportedAlgorithm);
        }

        if (string.IsNullOrEmpty(jwt.Kid))
        {
            return ExternalJwtValidationResult.Fail(ExternalJwtFailure.MissingKeyId);
        }

        // The configured issuer, not the token's claim, selects the key source.
        var keys = await _keyProvider.GetSigningKeysAsync(issuer, jwt.Kid, cancellationToken);
        var matches = keys?.Where(k => string.Equals(k.KeyId, jwt.Kid, StringComparison.Ordinal)).ToList();
        // Zero matches is an unknown key; more than one is ambiguous and also refused.
        if (matches is not { Count: 1 })
        {
            return ExternalJwtValidationResult.Fail(ExternalJwtFailure.UnknownKey);
        }
        var key = matches[0];

        var result = await _handler.ValidateTokenAsync(token, BuildParameters(issuer, audience, key));
        if (!result.IsValid || result.SecurityToken is not JsonWebToken validated)
        {
            return ExternalJwtValidationResult.Fail(ExternalJwtFailure.InvalidToken);
        }

        using var doc = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(validated.EncodedPayload));
        return ExternalJwtValidationResult.Success(validated.Issuer, doc.RootElement.Clone());
    }

    /// <summary>The single TokenValidationParameters factory for external JWTs.</summary>
    public TokenValidationParameters BuildParameters(string issuer, string audience, SecurityKey signingKey) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = issuer,
        IssuerValidator = (iss, _, _) =>
            string.Equals(iss, issuer, StringComparison.Ordinal)
                ? iss
                : throw new SecurityTokenInvalidIssuerException("Issuer mismatch") { InvalidIssuer = iss },
        ValidateAudience = true,
        ValidAudience = audience,
        AudienceValidator = (audiences, _, _) =>
        {
            var list = audiences?.ToList();
            return list is { Count: 1 } && Bit.Core.Settings.GlobalSettings.SecretsManagerOidcSettings.AudiencesMatch(list[0], audience);
        },
        ValidateIssuerSigningKey = true,
        RequireSignedTokens = true,
        IssuerSigningKey = signingKey,
        TryAllIssuerSigningKeys = false,
        ValidAlgorithms = AllowedAlgorithms,
        ValidateLifetime = true,
        RequireExpirationTime = true,
        ClockSkew = _clockSkew,
        LifetimeValidator = ValidateLifetime,
    };

    private bool ValidateLifetime(DateTime? notBefore, DateTime? expires, SecurityToken token,
        TokenValidationParameters _)
    {
        if (token is not JsonWebToken jwt || expires == null ||
            !jwt.TryGetPayloadValue<long>("exp", out var exp) ||
            !jwt.TryGetPayloadValue<long>("iat", out var iat))
        {
            return false;
        }

        if (exp - iat > _maxLifetime.TotalSeconds)
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow().ToUnixTimeSeconds();
        var skew = (long)_clockSkew.TotalSeconds;
        if (now > exp + skew || iat > now + skew)
        {
            return false;
        }

        if (notBefore != null && jwt.TryGetPayloadValue<long>("nbf", out var nbf) && nbf > now + skew)
        {
            return false;
        }

        return true;
    }
}
