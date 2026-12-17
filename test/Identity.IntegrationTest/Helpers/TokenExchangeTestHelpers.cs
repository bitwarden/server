using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Repositories;
using ServiceAccount = Bit.Core.SecretsManager.Entities.ServiceAccount;
using Bit.Core.SecretsManager.TrustPolicies;
using Bit.Identity.IdentityServer.Enums;
using Bit.Identity.IdentityServer.Oidc;
using Bit.IntegrationTestCommon.Factories;
using Bitwarden.Server.Sdk.Features;
using Microsoft.Extensions.Http;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

#nullable enable

namespace Bit.Identity.IntegrationTest.Helpers;

/// <summary>
/// Arrange and act helpers for the token-exchange grant: an in-process OIDC issuer, Secrets Manager seed data
/// and the token request.
/// </summary>
public static class TokenExchangeTestHelpers
{
    public const string IssuerUrl = "https://issuer.example.test";
    public const string Audience = IdentityApplicationFactory.DefaultTokenExchangeAudience;
    public const string Namespace = "payments";
    public const string KubernetesServiceAccount = "worker";
    public const string EncryptedPayload = "2.3Uk+WNBIoU5xzmVFNcoWzz==|1MsPIYuRfdOHfu/0uY6H2Q==|/98sp4wb6pHP1VTZ9JcNCYgQjEUMFPlqJgCwRk1YXKg=";
    public const string ClientSecret = "test-client-secret-0123456789abcdef";

    /// <summary>
    /// Creates a factory with the feature flag on, a fixed audience and the fake issuer serving discovery and JWKS.
    /// The fake issuer replaces the whole handler chain of the issuer metadata HTTP client, which includes the SSRF
    /// protection handler, because the test issuer host does not resolve. Production wiring is unchanged.
    /// </summary>
    public static IdentityApplicationFactory CreateFactory(FakeIssuer issuer, bool flagEnabled = true)
    {
        var factory = new IdentityApplicationFactory();
        factory.SubstituteService<IFeatureService>(featureService =>
        {
            featureService.IsEnabled(FeatureFlagKeys.SmOidcWorkloadIdentity).Returns(flagEnabled);
        });
        factory.ConfigureServices(services => services.Configure<HttpClientFactoryOptions>(
            IssuerSigningKeyProvider.HttpClientName,
            options => options.HttpMessageHandlerBuilderActions.Add(builder =>
            {
                builder.AdditionalHandlers.Clear();
                builder.PrimaryHandler = issuer.Handler;
            })));
        // Builds the host, so it comes after all service and configuration changes.
        TokenEndpointTestHelpers.InitializeSharedFactory(factory);
        return factory;
    }

    public sealed record Seed(Organization Organization, ServiceAccount ServiceAccount, ApiKey ApiKey,
        ServiceAccountTrustPolicy Policy);

    /// <summary>
    /// Seeds an organization with Secrets Manager, a service account, a key of the given kind and a Kubernetes
    /// trust policy for <c>system:serviceaccount:payments:worker</c> on the fake issuer.
    /// </summary>
    public static async Task<Seed> SeedAsync(IdentityApplicationFactory factory,
        ApiKeyKind kind = ApiKeyKind.DecryptOnly, bool createPolicy = true)
    {
        var organization = await factory.Services.GetRequiredService<IOrganizationRepository>().CreateAsync(
            new Organization
            {
                Name = "Token exchange org",
                BillingEmail = "billing@example.com",
                Plan = "Enterprise",
                Enabled = true,
                UseSecretsManager = true,
            });
        // Identity registers a no-op service account repository, so the row is written through the context.
        var serviceAccount = new Infrastructure.EntityFramework.SecretsManager.Models.ServiceAccount
        {
            Id = Guid.NewGuid(),
            OrganizationId = organization.Id,
            Name = "2.encrypted|name|value",
        };
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<Bit.Infrastructure.EntityFramework.Repositories.DatabaseContext>();
            context.Add(serviceAccount);
            await context.SaveChangesAsync();
        }
        var apiKey = await CreateApiKeyAsync(factory, serviceAccount, kind);
        var policy = createPolicy
            ? await CreatePolicyAsync(factory, serviceAccount, Namespace, KubernetesServiceAccount)
            : null!;
        return new Seed(organization, serviceAccount, apiKey, policy);
    }

    public static async Task<ApiKey> CreateApiKeyAsync(IdentityApplicationFactory factory,
        ServiceAccount serviceAccount, ApiKeyKind kind)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IApiKeyRepository>().CreateAsync(new ApiKey
        {
            ServiceAccountId = serviceAccount.Id,
            Name = "2.encrypted|name|value",
            ClientSecretHash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(ClientSecret))),
            Scope = "[\"api.secrets\"]",
            EncryptedPayload = EncryptedPayload,
            Key = "2.encrypted|key|value",
            Kind = kind,
        });
    }

    public static async Task<ServiceAccountTrustPolicy> CreatePolicyAsync(IdentityApplicationFactory factory,
        ServiceAccount serviceAccount, string @namespace, string kubernetesServiceAccount)
    {
        Assert.True(KubernetesTrustPolicyTemplate.TryCompile(@namespace, kubernetesServiceAccount, out var document));
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IServiceAccountTrustPolicyRepository>().CreateAsync(
            new ServiceAccountTrustPolicy
            {
                ServiceAccountId = serviceAccount.Id,
                OrganizationId = serviceAccount.OrganizationId,
                Name = "2.encrypted|policy|name",
                IssuerUrl = IssuerUrl,
                Template = TrustPolicyConstants.TemplateKubernetes,
                ConditionsJson = TrustPolicyDocumentSerializer.Serialize(document!),
            });
    }

    public static Task<HttpContext> PostTokenExchangeAsync(IdentityApplicationFactory factory, Guid clientId,
        string subjectToken, string clientSecret = ClientSecret, string subjectTokenType = "urn:ietf:params:oauth:token-type:jwt") =>
        factory.Server.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            { "grant_type", CustomGrantTypes.TokenExchange },
            { "client_id", clientId.ToString() },
            { "client_secret", clientSecret },
            { "subject_token", subjectToken },
            { "subject_token_type", subjectTokenType },
            { "scope", "api.secrets" },
        }));

    public static Task<HttpContext> PostClientCredentialsAsync(IdentityApplicationFactory factory, Guid clientId,
        string clientSecret = ClientSecret) =>
        factory.Server.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            { "grant_type", "client_credentials" },
            { "client_id", clientId.ToString() },
            { "client_secret", clientSecret },
            { "scope", "api.secrets" },
        }));

    /// <summary>
    /// The response body as sent, so two responses can be compared byte for byte.
    /// </summary>
    public static async Task<string> ReadRawBodyAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Response.Body, Encoding.UTF8, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }

    /// <summary>
    /// An in-process OIDC issuer with one RSA signing key. Serves discovery and JWKS through <see cref="Handler"/>.
    /// </summary>
    public sealed class FakeIssuer : IDisposable
    {
        private const string KeyId = "test-key-1";
        private readonly RSA _rsa = RSA.Create(2048);

        public FakeIssuer()
        {
            Handler = new IssuerHandler(this);
        }

        public HttpMessageHandler Handler { get; }

        public string CreateToken(string subject = $"system:serviceaccount:{Namespace}:{KubernetesServiceAccount}",
            string audience = Audience, string issuer = IssuerUrl, TimeSpan? lifetime = null,
            DateTime? notBefore = null)
        {
            var now = DateTime.UtcNow;
            var start = notBefore ?? now.AddMinutes(-1);
            var end = start + (lifetime ?? TimeSpan.FromMinutes(10));
            var descriptor = new SecurityTokenDescriptor
            {
                Issuer = issuer,
                Audience = audience,
                IssuedAt = start,
                NotBefore = start,
                Expires = end,
                Claims = new Dictionary<string, object> { { "sub", subject } },
                SigningCredentials = new SigningCredentials(
                    new RsaSecurityKey(_rsa) { KeyId = KeyId }, SecurityAlgorithms.RsaSha256),
            };
            return new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }
                .CreateToken(descriptor);
        }

        private string DiscoveryJson() => JsonSerializer.Serialize(new Dictionary<string, object>
        {
            { "issuer", IssuerUrl },
            { "jwks_uri", $"{IssuerUrl}/jwks" },
            { "response_types_supported", new[] { "id_token" } },
            { "subject_types_supported", new[] { "public" } },
            { "id_token_signing_alg_values_supported", new[] { "RS256" } },
        });

        private string JwksJson()
        {
            var parameters = _rsa.ExportParameters(false);
            return JsonSerializer.Serialize(new
            {
                keys = new[]
                {
                    new
                    {
                        kty = "RSA",
                        use = "sig",
                        alg = "RS256",
                        kid = KeyId,
                        n = Base64UrlEncoder.Encode(parameters.Modulus),
                        e = Base64UrlEncoder.Encode(parameters.Exponent),
                    },
                },
            });
        }

        public void Dispose() => _rsa.Dispose();

        private sealed class IssuerHandler(FakeIssuer issuer) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var url = request.RequestUri!.AbsoluteUri;
                string? body = url switch
                {
                    $"{IssuerUrl}/.well-known/openid-configuration" => issuer.DiscoveryJson(),
                    $"{IssuerUrl}/jwks" => issuer.JwksJson(),
                    _ => null,
                };
                return Task.FromResult(body == null
                    ? new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
                    : new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StringContent(body, Encoding.UTF8, "application/json"),
                    });
            }
        }
    }
}
