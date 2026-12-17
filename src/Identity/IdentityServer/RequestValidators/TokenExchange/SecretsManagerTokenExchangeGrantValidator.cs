using System.Text.Json;
using Bit.Core.Auth.Identity.ExternalJwt;
using Bit.Core.Auth.Identity;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.SecretsManager.TrustPolicies;
using Bit.Core;
using Bitwarden.Server.Sdk.Features;
using Bit.Core.Settings;
using Bit.Identity.IdentityServer.ClientProviders;
using Bit.Identity.IdentityServer.Enums;
using Duende.IdentityModel;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Validation;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Bit.Identity.IdentityServer.RequestValidators.TokenExchange;

/// <summary>
/// RFC 8693 token exchange for Secrets Manager decrypt-only keys. The client (a decrypt-only key) has already
/// authenticated with its client secret; this validator checks the external JWT against the service account's
/// trust policies and, on a match, returns the key's encrypted payload. The result carries no subject: the
/// access token claims come from the client.
/// <para>
/// Refusals after client authentication are deliberately uniform: every one is <c>invalid_grant</c> with the same
/// fixed body (<see cref="InvalidGrantDescription"/>), so a caller cannot tell which check failed. Malformed requests
/// are <c>invalid_request</c> with fixed text. A per service account rate limit is HTTP 429 with Retry-After. The
/// key's payload and identity come from the authenticated client (see
/// <see cref="SecretsManagerApiKeyProvider.TokenExchangePayloadProperty"/>), so this grant does not read the key
/// again.
/// </para>
/// </summary>
public class SecretsManagerTokenExchangeGrantValidator : IExtensionGrantValidator
{
    public const string JwtTokenType = "urn:ietf:params:oauth:token-type:jwt";
    public const string AccessTokenType = "urn:ietf:params:oauth:token-type:access_token";
    public const string EncryptedPayloadKey = "encrypted_payload";
    public const string IssuedTokenTypeKey = "issued_token_type";
    public const string SubjectTokenKey = "subject_token";
    public const string SubjectTokenTypeKey = "subject_token_type";
    public const string InvalidGrantDescription = "The provided subject token is invalid.";
    public const string UnsupportedTokenTypeDescription = "Unsupported subject_token_type.";
    public const string RateLimitedDescription = "Too many token exchange requests. Try again later.";
    public const string InvalidRequestDescription = "The token exchange request is malformed.";
    public const string UnsupportedParameterDescription = "Unsupported request parameter.";

    /// <summary>
    /// Parameters of RFC 8693 that this grant does not support. Any request carrying one is rejected, so a future
    /// delegation feature cannot be reached (or its tokens logged) through this grant today.
    /// </summary>
    private static readonly string[] _unsupportedParameters =
        ["actor_token", "actor_token_type", "resource", "audience"];

    private readonly IApiKeyServiceAccountLoader _loader;
    private readonly IServiceAccountTrustPolicyRepository _trustPolicyRepository;
    private readonly IExternalJwtValidator _jwtValidator;
    private readonly ITrustPolicyEvaluator _evaluator;
    private readonly GlobalSettings _globalSettings;
    private readonly IFeatureService _featureService;
    private readonly ITokenExchangeRateLimiter _rateLimiter;
    private readonly IWorkloadExchangeAuditor _auditor;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public SecretsManagerTokenExchangeGrantValidator(
        IApiKeyServiceAccountLoader loader,
        IServiceAccountTrustPolicyRepository trustPolicyRepository,
        IExternalJwtValidator jwtValidator,
        ITrustPolicyEvaluator evaluator,
        GlobalSettings globalSettings,
        IFeatureService featureService,
        ITokenExchangeRateLimiter rateLimiter,
        IWorkloadExchangeAuditor auditor,
        IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
        _auditor = auditor;
        _rateLimiter = rateLimiter;
        _loader = loader;
        _trustPolicyRepository = trustPolicyRepository;
        _jwtValidator = jwtValidator;
        _evaluator = evaluator;
        _globalSettings = globalSettings;
        _featureService = featureService;
    }

    string IExtensionGrantValidator.GrantType => CustomGrantTypes.TokenExchange;

    public async Task ValidateAsync(ExtensionGrantValidationContext context)
    {
        // Registered everywhere so Duende can always resolve it; only active on cloud with the flag on.
        if (_globalSettings.SelfHosted || !_featureService.IsEnabled(FeatureFlagKeys.SmOidcWorkloadIdentity))
        {
            context.Result = Fail();
            return;
        }

        var raw = context.Request.Raw;

        if (HasUnsupportedParameter(raw))
        {
            context.Result = InvalidRequest(UnsupportedParameterDescription);
            return;
        }

        var subjectTokenTypes = raw.GetValues(SubjectTokenTypeKey);
        if (subjectTokenTypes is not [JwtTokenType])
        {
            context.Result = InvalidRequest(UnsupportedTokenTypeDescription);
            return;
        }

        var subjectTokens = raw.GetValues(SubjectTokenKey);
        if (subjectTokens is not [{ Length: > 0 } subjectToken]
            || subjectToken.Length > ExternalJwtValidator.MaxTokenBytes)
        {
            _auditor.RecordUnverifiedFailure(WorkloadExchangeUnverifiedFailure.MalformedRequest);
            context.Result = InvalidRequest(InvalidRequestDescription);
            return;
        }

        // The client was authenticated by the client provider, which also checked the key. Its claims and
        // properties carry what the grant needs; only the organization is read here, now that the secret has
        // verified.
        var client = context.Request.Client;
        var claims = client?.Claims;
        if (!Guid.TryParse(claims?.FirstOrDefault(c => c.Type == JwtClaimTypes.Subject)?.Value, out var serviceAccountId)
            || !Guid.TryParse(claims?.FirstOrDefault(c => c.Type == Claims.Organization)?.Value, out var organizationId)
            || client?.Properties is null
            || !client.Properties.TryGetValue(SecretsManagerApiKeyProvider.TokenExchangePayloadProperty,
                out var encryptedPayload)
            || string.IsNullOrEmpty(encryptedPayload)
            || !await _loader.IsOrganizationUsableAsync(organizationId))
        {
            _auditor.RecordUnverifiedFailure(WorkloadExchangeUnverifiedFailure.UnknownClient);
            context.Result = Fail();
            return;
        }

        // The unverified issuer only selects which of the service account's configured issuers to use; the
        // signature is then verified against keys fetched for that configured issuer. Any other issuer is
        // rejected without a network call.
        var tokenIssuer = ReadUnverifiedIssuer(subjectToken);
        if (tokenIssuer == null)
        {
            _auditor.RecordUnverifiedFailure(WorkloadExchangeUnverifiedFailure.MalformedRequest);
            context.Result = Fail();
            return;
        }

        var stored = await _trustPolicyRepository.GetManyByServiceAccountIdAsync(serviceAccountId);
        var policies = stored
            .Where(p => string.Equals(p.IssuerUrl, tokenIssuer, StringComparison.Ordinal))
            .Select(ToPolicy)
            .OfType<TrustPolicy>()
            .ToList();
        if (policies.Count == 0)
        {
            _auditor.RecordUnverifiedFailure(WorkloadExchangeUnverifiedFailure.UnknownIssuer);
            context.Result = Fail();
            return;
        }

        var validation = await _jwtValidator.ValidateAsync(subjectToken, tokenIssuer, GetAudience());
        if (!validation.IsValid)
        {
            _auditor.RecordUnverifiedFailure(WorkloadExchangeUnverifiedFailure.SignatureInvalid);
            context.Result = Fail();
            return;
        }

        // A verified token whose payload is not a JSON object is unusable for any policy.
        if (validation.Payload.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            await _auditor.RecordVerifiedAsync(serviceAccountId, organizationId, null,
                WorkloadExchangeOutcome.InvalidToken);
            context.Result = Fail();
            return;
        }

        // Counted only once the signature has verified, so unauthenticated callers cannot burn a service
        // account's allowance.
        var limit = await _rateLimiter.TryAcquireAsync(serviceAccountId);
        if (!limit.Allowed)
        {
            // Duende writes every grant error as 400; the status and header are set just before the response
            // starts, so the body stays the standard fixed OAuth error.
            SetRateLimitedResponse(limit.RetryAfterSeconds);
            await _auditor.RecordVerifiedAsync(serviceAccountId, organizationId, null,
                WorkloadExchangeOutcome.RateLimited);
            context.Result = new GrantValidationResult(TokenRequestErrors.InvalidGrant, RateLimitedDescription);
            return;
        }

        var matchedPolicyId = _evaluator.FindMatchingPolicy(policies, validation.Payload);
        if (matchedPolicyId == null)
        {
            await _auditor.RecordVerifiedAsync(serviceAccountId, organizationId, null,
                WorkloadExchangeOutcome.NoMatchingPolicy);
            context.Result = Fail();
            return;
        }

        await _auditor.RecordVerifiedAsync(serviceAccountId, organizationId, matchedPolicyId,
            WorkloadExchangeOutcome.Succeeded);

        context.Result = new GrantValidationResult(customResponse: new Dictionary<string, object>
        {
            { EncryptedPayloadKey, encryptedPayload },
            { IssuedTokenTypeKey, AccessTokenType },
        });
    }

    private string GetAudience() =>
        _globalSettings.SecretsManagerOidc.ResolveAudience(_globalSettings.BaseServiceUri.Identity);

    private void SetRateLimitedResponse(int retryAfterSeconds)
    {
        var response = _httpContextAccessor.HttpContext?.Response;
        response?.OnStarting(() =>
        {
            response.StatusCode = StatusCodes.Status429TooManyRequests;
            response.Headers.RetryAfter = retryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Task.CompletedTask;
        });
    }

    private static bool HasUnsupportedParameter(System.Collections.Specialized.NameValueCollection raw)
    {
        if (_unsupportedParameters.Any(p => raw.GetValues(p) != null))
        {
            return true;
        }

        // Only an access token can be requested, and only once.
        var requested = raw.GetValues("requested_token_type");
        return requested != null && requested is not [AccessTokenType];
    }

    private static GrantValidationResult InvalidRequest(string description) =>
        new(TokenRequestErrors.InvalidRequest, description);

    private static GrantValidationResult Fail() =>
        new(TokenRequestErrors.InvalidGrant, InvalidGrantDescription);

    private static string? ReadUnverifiedIssuer(string token)
    {
        try
        {
            var issuer = new JsonWebTokenHandler().ReadJsonWebToken(token).Issuer;
            return string.IsNullOrEmpty(issuer) ? null : issuer;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static TrustPolicy? ToPolicy(ServiceAccountTrustPolicy entity)
    {
        // An unreadable policy never matches.
        var document = TrustPolicyDocumentSerializer.TryDeserialize(entity.ConditionsJson);
        return document == null
            ? null
            : new TrustPolicy(entity.Id, string.IsNullOrEmpty(entity.Template) ? null : entity.Template, document);
    }
}
