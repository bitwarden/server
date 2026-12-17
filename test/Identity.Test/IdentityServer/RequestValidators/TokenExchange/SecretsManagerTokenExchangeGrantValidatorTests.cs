using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Bit.Core.Auth.Identity;
using Bit.Core.Auth.Identity.ExternalJwt;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core;
using Bit.Core.SecretsManager.TrustPolicies;
using Bitwarden.Server.Sdk.Features;
using Bit.Core.Settings;
using Bit.Identity.IdentityServer.ClientProviders;
using Bit.Identity.IdentityServer.Enums;
using Bit.Identity.IdentityServer.RequestValidators.TokenExchange;
using Duende.IdentityModel;
using Microsoft.AspNetCore.Http;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Validation;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Bit.Identity.Test.IdentityServer.RequestValidators.TokenExchange;

public class SecretsManagerTokenExchangeGrantValidatorTests
{
    private const string Issuer = "https://issuer.example.com";
    private const string Audience = "https://identity.example.com";
    private const string Payload = "2.payload|iv==|mac==";

    private sealed class FakeLoader(bool organizationUsable = true) : IApiKeyServiceAccountLoader
    {
        public int OrganizationReads { get; private set; }

        public Task<ServiceAccountApiKeyDetails?> LoadKeyAsync(Guid apiKeyId) =>
            throw new InvalidOperationException("The grant must not read the key again.");

        public Task<ServiceAccountApiKeyDetails?> LoadAsync(Guid apiKeyId, ApiKeyKind requiredKind) =>
            throw new InvalidOperationException("The grant must not read the key again.");

        public Task<bool> IsOrganizationUsableAsync(Guid organizationId)
        {
            OrganizationReads++;
            return Task.FromResult(organizationUsable);
        }
    }

    private sealed class FakeJwtValidator(ExternalJwtValidationResult result) : IExternalJwtValidator
    {
        public List<string> Issuers { get; } = [];

        public Task<ExternalJwtValidationResult> ValidateAsync(string token, string issuer, string audience,
            CancellationToken cancellationToken = default)
        {
            Issuers.Add(issuer);
            Assert.Equal(Audience, audience);
            return Task.FromResult(result);
        }
    }

    private sealed class FakeEvaluator(Guid? match) : ITrustPolicyEvaluator
    {
        public int Calls { get; private set; }

        public Guid? FindMatchingPolicy(IEnumerable<TrustPolicy> policies, JsonElement payload)
        {
            Calls++;
            return match;
        }
    }

    private static readonly RsaSecurityKey _rsaKey = new(RSA.Create(2048)) { KeyId = "k1" };

    private static string Token(string issuer = Issuer) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = issuer,
        Audience = Audience,
        Claims = new Dictionary<string, object> { ["sub"] = "system:serviceaccount:ns:sa" },
        SigningCredentials = new SigningCredentials(_rsaKey, SecurityAlgorithms.RsaSha256),
    });

    private static ServiceAccountApiKeyDetails Key(ApiKeyKind kind = ApiKeyKind.DecryptOnly) => new()
    {
        Id = Guid.NewGuid(),
        ServiceAccountId = Guid.NewGuid(),
        ServiceAccountOrganizationId = Guid.NewGuid(),
        Kind = kind,
        EncryptedPayload = Payload,
        ClientSecretHash = "hash",
        Key = "key",
        Name = "name",
        Scope = "[]",
    };

    private static ServiceAccountTrustPolicy Policy(Guid serviceAccountId, string issuer = Issuer) => new()
    {
        Id = Guid.NewGuid(),
        ServiceAccountId = serviceAccountId,
        IssuerUrl = issuer,
        Template = "",
        ConditionsJson = """{"v":1,"conditions":[{"path":["sub"],"op":"equals","value":"x"}]}""",
    };

    private sealed class Harness
    {
        public required SecretsManagerTokenExchangeGrantValidator Sut { get; init; }
        public required FakeLoader Loader { get; init; }
        public required FakeJwtValidator Jwt { get; init; }
        public required FakeEvaluator Evaluator { get; init; }
        public required IServiceAccountTrustPolicyRepository Repo { get; init; }
        public required ITokenExchangeRateLimiter RateLimiter { get; init; }
        public required IHttpContextAccessor HttpContextAccessor { get; init; }
        public required IWorkloadExchangeAuditor Auditor { get; init; }
    }

    private static Harness Build(ServiceAccountApiKeyDetails? key, IEnumerable<ServiceAccountTrustPolicy> policies,
        bool jwtValid = true, Guid? match = null, bool flagEnabled = true, bool selfHosted = false, bool rateLimitAllowed = true, bool organizationUsable = true, int retryAfter = 17, string jwtPayload = """{"sub":"x"}""")
    {
        var loader = new FakeLoader(organizationUsable);
        var jwt = new FakeJwtValidator(jwtValid
            ? ExternalJwtValidationResult.Success(Issuer, JsonDocument.Parse(jwtPayload).RootElement.Clone())
            : ExternalJwtValidationResult.Fail(ExternalJwtFailure.InvalidToken));
        var evaluator = new FakeEvaluator(match);
        var repo = Substitute.For<IServiceAccountTrustPolicyRepository>();
        repo.GetManyByServiceAccountIdAsync(Arg.Any<Guid>())
            .Returns(Task.FromResult<ICollection<ServiceAccountTrustPolicy>>(policies.ToList()));
        var settings = new GlobalSettings { SelfHosted = selfHosted, SecretsManagerOidc = { Audience = Audience } };
        var featureService = Substitute.For<IFeatureService>();
        featureService.IsEnabled(FeatureFlagKeys.SmOidcWorkloadIdentity).Returns(flagEnabled);
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var rateLimiter = Substitute.For<ITokenExchangeRateLimiter>();
        rateLimiter.TryAcquireAsync(Arg.Any<Guid>()).Returns(rateLimitAllowed
            ? TokenExchangeRateLimitResult.Permit
            : new TokenExchangeRateLimitResult(false, retryAfter));
        var auditor = Substitute.For<IWorkloadExchangeAuditor>();
        return new Harness
        {
            Auditor = auditor,
            HttpContextAccessor = accessor,
            RateLimiter = rateLimiter,
            Sut = new SecretsManagerTokenExchangeGrantValidator(loader, repo, jwt, evaluator, settings, featureService,
                rateLimiter, auditor, accessor),
            Loader = loader,
            Jwt = jwt,
            Evaluator = evaluator,
            Repo = repo,
        };
    }

    private static ExtensionGrantValidationContext Context(ServiceAccountApiKeyDetails? key, string? token,
        string? tokenType = SecretsManagerTokenExchangeGrantValidator.JwtTokenType,
        params (string Name, string Value)[] extra)
    {
        var raw = new System.Collections.Specialized.NameValueCollection();
        if (token != null)
        {
            raw.Set(SecretsManagerTokenExchangeGrantValidator.SubjectTokenKey, token);
        }
        if (tokenType != null)
        {
            raw.Set(SecretsManagerTokenExchangeGrantValidator.SubjectTokenTypeKey, tokenType);
        }
        foreach (var (name, value) in extra)
        {
            raw.Add(name, value);
        }

        // What the client provider builds for an authenticated decrypt-only key.
        var client = new Client { ClientId = (key?.Id ?? Guid.NewGuid()).ToString() };
        if (key?.ServiceAccountId != null)
        {
            client.Claims.Add(new ClientClaim(JwtClaimTypes.Subject, key.ServiceAccountId.Value.ToString()));
            client.Claims.Add(new ClientClaim(Claims.Organization, key.ServiceAccountOrganizationId.ToString()));
            client.Properties[SecretsManagerApiKeyProvider.TokenExchangePayloadProperty] = key.EncryptedPayload;
        }
        return new ExtensionGrantValidationContext
        {
            Request = new ValidatedTokenRequest { Raw = raw, Client = client },
        };
    }

    private static void AssertGenericFailure(ExtensionGrantValidationContext context)
    {
        Assert.True(context.Result.IsError);
        Assert.Equal(OidcConstants.TokenErrors.InvalidGrant, context.Result.Error);
        Assert.Equal(SecretsManagerTokenExchangeGrantValidator.InvalidGrantDescription,
            context.Result.ErrorDescription);
    }

    [Fact]
    public void GrantType_IsTokenExchangeUrn()
    {
        var sut = Build(null, []).Sut;
        Assert.Equal("urn:ietf:params:oauth:grant-type:token-exchange", ((IExtensionGrantValidator)sut).GrantType);
    }

    [Fact]
    public void TokenExchangeGrant_IsRegisteredByExactlyOneValidator()
    {
        var types = typeof(SecretsManagerTokenExchangeGrantValidator).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(IExtensionGrantValidator).IsAssignableFrom(t));
        var grantTypes = types
            .Select(t => ((IExtensionGrantValidator)RuntimeHelpers.GetUninitializedObject(t)).GrantType)
            .Where(g => g == CustomGrantTypes.TokenExchange);
        Assert.Single(grantTypes);
    }

    [Fact]
    public async Task RateLimitExceeded_AfterVerification_ReturnsFixedTextAnd429WithRetryAfter()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid(), rateLimitAllowed: false,
            retryAfter: 17);
        var context = Context(key, Token());
        var feature = new TestResponseFeature();
        h.HttpContextAccessor.HttpContext!.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>(feature);

        await h.Sut.ValidateAsync(context);

        Assert.True(context.Result.IsError);
        Assert.Equal(OidcConstants.TokenErrors.InvalidGrant, context.Result.Error);
        Assert.Equal(SecretsManagerTokenExchangeGrantValidator.RateLimitedDescription, context.Result.ErrorDescription);
        await h.RateLimiter.Received(1).TryAcquireAsync(key.ServiceAccountId!.Value);
        Assert.Equal(0, h.Evaluator.Calls);
        await h.Auditor.Received(1).RecordVerifiedAsync(key.ServiceAccountId!.Value, Arg.Any<Guid>(), null,
            WorkloadExchangeOutcome.RateLimited);

        // Duende writes 400; the registered callback turns it into 429 right before the response starts.
        var response = h.HttpContextAccessor.HttpContext!.Response;
        await feature.StartAsync();
        Assert.Equal(StatusCodes.Status429TooManyRequests, response.StatusCode);
        Assert.Equal("17", response.Headers.RetryAfter.ToString());
    }

    private sealed class TestResponseFeature : Microsoft.AspNetCore.Http.Features.IHttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> _starting = [];
        public int StatusCode { get; set; } = 400;
        public string? ReasonPhrase { get; set; }
        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
        public Stream Body { get; set; } = Stream.Null;
        public bool HasStarted => false;
        public void OnStarting(Func<object, Task> callback, object state) => _starting.Add((callback, state));
        public void OnCompleted(Func<object, Task> callback, object state) { }

        public async Task StartAsync()
        {
            foreach (var (callback, state) in _starting)
            {
                await callback(state);
            }
        }
    }

    [Fact]
    public async Task VerifiedTokenWithNonObjectPayload_AuditsInvalidToken_AndFails()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid(), jwtPayload: "[1]");
        var context = Context(key, Token());

        await h.Sut.ValidateAsync(context);

        Assert.True(context.Result.IsError);
        await h.Auditor.Received(1).RecordVerifiedAsync(key.ServiceAccountId!.Value, Arg.Any<Guid>(), null,
            WorkloadExchangeOutcome.InvalidToken);
        await h.RateLimiter.DidNotReceiveWithAnyArgs().TryAcquireAsync(default);
    }

    [Fact]
    public async Task UnverifiedSignature_NeverWritesVerifiedAudit()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], jwtValid: false);

        await h.Sut.ValidateAsync(Context(key, Token()));

        await h.Auditor.DidNotReceiveWithAnyArgs().RecordVerifiedAsync(default, default, default, default);
    }

    [Fact]
    public async Task InvalidSignature_DoesNotConsumeRateLimit()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], jwtValid: false, match: Guid.NewGuid());

        await h.Sut.ValidateAsync(Context(key, Token()));

        await h.RateLimiter.DidNotReceiveWithAnyArgs().TryAcquireAsync(default);
    }

    [Fact]
    public async Task Success_ReturnsPayloadByteIdentical_WithNoSubject()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid());
        var context = Context(key, Token());

        await h.Sut.ValidateAsync(context);

        Assert.False(context.Result.IsError);
        Assert.Null(context.Result.Subject);
        Assert.Equal(1, h.Loader.OrganizationReads);
        var response = context.Result.CustomResponse!;
        Assert.Equal(Payload, (string)response["encrypted_payload"], StringComparer.Ordinal);
        Assert.Equal("urn:ietf:params:oauth:token-type:access_token", response["issued_token_type"]);
        Assert.Equal(2, response.Count);
        Assert.Equal([Issuer], h.Jwt.Issuers);
    }

    [Fact]
    public async Task WrongSubjectTokenType_ReturnsInvalidRequest_WithoutLookups()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid());
        var context = Context(key, Token(), "urn:ietf:params:oauth:token-type:access_token");

        await h.Sut.ValidateAsync(context);

        Assert.Equal(OidcConstants.TokenErrors.InvalidRequest, context.Result.Error);
        Assert.Equal(0, h.Loader.OrganizationReads);
        Assert.Empty(h.Jwt.Issuers);
    }

    [Fact]
    public async Task MissingSubjectTokenType_ReturnsInvalidRequest()
    {
        var key = Key();
        var h = Build(key, []);
        var context = Context(key, Token(), tokenType: null);

        await h.Sut.ValidateAsync(context);

        Assert.Equal(OidcConstants.TokenErrors.InvalidRequest, context.Result.Error);
    }

    [Fact]
    public async Task NoPolicies_Fails()
    {
        var key = Key();
        var h = Build(key, [], match: Guid.NewGuid());
        var context = Context(key, Token());

        await h.Sut.ValidateAsync(context);

        AssertGenericFailure(context);
        Assert.Empty(h.Jwt.Issuers);
    }

    [Fact]
    public async Task PolicyForOtherIssuer_FailsWithZeroFetches()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value, "https://other.example.com")],
            match: Guid.NewGuid());
        var context = Context(key, Token());

        await h.Sut.ValidateAsync(context);

        AssertGenericFailure(context);
        Assert.Empty(h.Jwt.Issuers);
        Assert.Equal(0, h.Evaluator.Calls);
    }

    [Fact]
    public async Task SignatureFailure_Fails_WithoutEvaluating()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], jwtValid: false, match: Guid.NewGuid());
        var context = Context(key, Token());

        await h.Sut.ValidateAsync(context);

        AssertGenericFailure(context);
        Assert.Equal(0, h.Evaluator.Calls);
    }

    [Fact]
    public async Task EvaluatorNoMatch_Fails()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: null);
        var context = Context(key, Token());

        await h.Sut.ValidateAsync(context);

        AssertGenericFailure(context);
        Assert.Equal(1, h.Evaluator.Calls);
    }

    [Fact]
    public async Task OrganizationNoLongerUsable_FailsIdenticallyWithoutLoadingPolicies()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid(), organizationUsable: false);
        var context = Context(key, Token());

        await h.Sut.ValidateAsync(context);

        AssertGenericFailure(context);
        await h.Repo.DidNotReceiveWithAnyArgs().GetManyByServiceAccountIdAsync(default);
    }

    [Fact]
    public async Task ClientWithoutPayloadProperty_FailsIdentically()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid());
        var context = Context(key, Token());
        context.Request.Client.Properties.Clear();

        await h.Sut.ValidateAsync(context);

        AssertGenericFailure(context);
        Assert.Empty(h.Jwt.Issuers);
    }

    [Fact]
    public async Task AllPostAuthenticationRefusals_HaveByteIdenticalBodies()
    {
        var key = Key();
        var results = new List<ExtensionGrantValidationContext>();

        foreach (var (h, token) in new[]
        {
            (Build(key, [], match: Guid.NewGuid()), Token()),                                        // no policy
            (Build(key, [Policy(key.ServiceAccountId!.Value)], jwtValid: false), Token()),         // bad signature
            (Build(key, [Policy(key.ServiceAccountId!.Value)], match: null), Token()),             // no match
            (Build(key, [Policy(key.ServiceAccountId!.Value)], organizationUsable: false), Token()), // org
            (Build(key, [Policy(key.ServiceAccountId!.Value)], flagEnabled: false), Token()),      // flag off
            (Build(key, [Policy(key.ServiceAccountId!.Value)]), "not-a-jwt"),                      // unparseable
        })
        {
            var context = Context(key, token);
            await h.Sut.ValidateAsync(context);
            results.Add(context);
        }

        var bodies = results.Select(c => $"{c.Result.Error}|{c.Result.ErrorDescription}").Distinct().ToList();
        Assert.Equal([$"invalid_grant|{SecretsManagerTokenExchangeGrantValidator.InvalidGrantDescription}"], bodies);
    }

    [Theory]
    [InlineData("actor_token")]
    [InlineData("actor_token_type")]
    [InlineData("resource")]
    [InlineData("audience")]
    public async Task UnsupportedParameter_ReturnsInvalidRequestWithFixedText(string parameter)
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid());
        var context = Context(key, Token(), extra: (parameter, "anything-secret"));

        await h.Sut.ValidateAsync(context);

        Assert.Equal(OidcConstants.TokenErrors.InvalidRequest, context.Result.Error);
        Assert.Equal(SecretsManagerTokenExchangeGrantValidator.UnsupportedParameterDescription,
            context.Result.ErrorDescription);
        Assert.Empty(h.Jwt.Issuers);
    }

    [Theory]
    [InlineData("urn:ietf:params:oauth:token-type:jwt")]
    [InlineData("urn:ietf:params:oauth:token-type:refresh_token")]
    public async Task RequestedTokenTypeOtherThanAccessToken_ReturnsInvalidRequest(string requested)
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid());
        var context = Context(key, Token(), extra: ("requested_token_type", requested));

        await h.Sut.ValidateAsync(context);

        Assert.Equal(OidcConstants.TokenErrors.InvalidRequest, context.Result.Error);
    }

    [Fact]
    public async Task RequestedTokenTypeAccessToken_Succeeds()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid());
        var context = Context(key, Token(),
            extra: ("requested_token_type", SecretsManagerTokenExchangeGrantValidator.AccessTokenType));

        await h.Sut.ValidateAsync(context);

        Assert.False(context.Result.IsError);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task MissingSubjectToken_ReturnsInvalidRequest(string? token)
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid());
        var context = Context(key, token);

        await h.Sut.ValidateAsync(context);

        Assert.Equal(OidcConstants.TokenErrors.InvalidRequest, context.Result.Error);
        Assert.Equal(SecretsManagerTokenExchangeGrantValidator.InvalidRequestDescription,
            context.Result.ErrorDescription);
    }

    [Fact]
    public async Task DuplicateSubjectToken_ReturnsInvalidRequest()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid());
        var context = Context(key, Token(), extra: ("subject_token", Token()));

        await h.Sut.ValidateAsync(context);

        Assert.Equal(OidcConstants.TokenErrors.InvalidRequest, context.Result.Error);
        Assert.Empty(h.Jwt.Issuers);
    }

    [Fact]
    public async Task DuplicateSubjectTokenType_ReturnsInvalidRequest()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid());
        var context = Context(key, Token(),
            extra: ("subject_token_type", SecretsManagerTokenExchangeGrantValidator.JwtTokenType));

        await h.Sut.ValidateAsync(context);

        Assert.Equal(OidcConstants.TokenErrors.InvalidRequest, context.Result.Error);
    }

    [Fact]
    public async Task MalformedToken_Fails()
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid());
        var context = Context(key, "not-a-jwt");

        await h.Sut.ValidateAsync(context);

        AssertGenericFailure(context);
        Assert.Empty(h.Jwt.Issuers);
    }

    [Fact]
    public async Task UnreadablePolicyJson_IsSkipped()
    {
        var key = Key();
        var bad = Policy(key.ServiceAccountId!.Value);
        bad.ConditionsJson = "{not json";
        var h = Build(key, [bad], match: Guid.NewGuid());
        var context = Context(key, Token());

        await h.Sut.ValidateAsync(context);

        AssertGenericFailure(context);
        Assert.Empty(h.Jwt.Issuers);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task FlagOffOrSelfHosted_ReturnsInvalidGrant_WithoutLookups(bool flagEnabled, bool selfHosted)
    {
        var key = Key();
        var h = Build(key, [Policy(key.ServiceAccountId!.Value)], match: Guid.NewGuid(),
            flagEnabled: flagEnabled, selfHosted: selfHosted);
        var context = Context(key, Token());

        await h.Sut.ValidateAsync(context);

        AssertGenericFailure(context);
        Assert.Equal(0, h.Loader.OrganizationReads);
        Assert.Empty(h.Jwt.Issuers);
    }
}
