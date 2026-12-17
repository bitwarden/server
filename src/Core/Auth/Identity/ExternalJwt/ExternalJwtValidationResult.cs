using System.Text.Json;

namespace Bit.Core.Auth.Identity.ExternalJwt;

public enum ExternalJwtFailure
{
    None = 0,
    TokenTooLarge,
    Malformed,
    UnsupportedAlgorithm,
    MissingKeyId,
    UnknownKey,
    InvalidToken,
}

public sealed class ExternalJwtValidationResult
{
    private ExternalJwtValidationResult() { }

    public bool IsValid { get; private init; }
    public ExternalJwtFailure Failure { get; private init; }
    public string? Issuer { get; private init; }
    public JsonElement Payload { get; private init; }

    public static ExternalJwtValidationResult Success(string issuer, JsonElement payload) =>
        new() { IsValid = true, Issuer = issuer, Payload = payload };

    public static ExternalJwtValidationResult Fail(ExternalJwtFailure failure) =>
        new() { IsValid = false, Failure = failure };
}
