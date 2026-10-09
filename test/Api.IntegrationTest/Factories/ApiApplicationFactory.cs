using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bit.Core.Auth.Models.Api.Request.Accounts;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Utilities;
using Bit.IntegrationTestCommon;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Constants;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

#nullable enable

namespace Bit.Api.IntegrationTest.Factories;

public class ApiApplicationFactory : WebApplicationFactoryBase<Startup>
{
    protected IdentityApplicationFactory _identityApplicationFactory;

    public ApiApplicationFactory() : this(new SqliteTestDatabase())
    {
    }

    protected ApiApplicationFactory(ITestDatabase db)
    {
        TestDatabase = db;

        _identityApplicationFactory = new IdentityApplicationFactory();
        _identityApplicationFactory.TestDatabase = TestDatabase;
        _identityApplicationFactory.ManagesDatabase = false;

        ShareDataProtectionWithIdentity();
    }

    public IdentityApplicationFactory Identity => _identityApplicationFactory;

    /// <summary>
    /// The in-memory Data Protection provider the API and Identity hosts share. Give it to any other test host that
    /// must unprotect a token the API protects, or protect one the API unprotects.
    /// </summary>
    public IDataProtectionProvider DataProtectionProvider { get; } = new EphemeralDataProtectionProvider();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureTestServices(services =>
        {
            // Remove scheduled background jobs to prevent errors in parallel test execution
            var jobService = services.First(sd => sd.ServiceType == typeof(IHostedService) && sd.ImplementationType == typeof(Jobs.JobsHostedService));
            services.Remove(jobService);

            // Each Quartz scheduler holds a thread-pool thread for the life of its host, starving parallel test hosts
            var quartzService = services.First(sd => sd.ServiceType == typeof(IHostedService) && sd.ImplementationType == typeof(Quartz.QuartzHostedService));
            services.Remove(quartzService);

            // The Identity host starts on the first backchannel call, so an anonymous request does not start it.
            services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.BackchannelHttpHandler =
                    new DeferredHttpMessageHandler(() => _identityApplicationFactory.Server.CreateHandler());
            });
        });
    }

    private sealed class DeferredHttpMessageHandler(Func<HttpMessageHandler> createInnerHandler) : HttpMessageHandler
    {
        private readonly Lazy<HttpMessageInvoker> _inner = new(() => new HttpMessageInvoker(createInnerHandler()));

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            _inner.Value.SendAsync(request, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing && _inner.IsValueCreated)
            {
                _inner.Value.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Gives the API and Identity hosts one in-memory Data Protection key ring, so a token one host protects (for
    /// example an SSO two-factor session token) can be unprotected by the other, as in a deployed environment.
    /// </summary>
    private void ShareDataProtectionWithIdentity()
    {
        void UseSharedProvider(IServiceCollection services)
        {
            services.RemoveAll<IDataProtectionProvider>();
            services.AddSingleton(DataProtectionProvider);
        }

        ConfigureServices(UseSharedProvider);
        _identityApplicationFactory.ConfigureServices(UseSharedProvider);
    }

    /// <summary>
    /// Makes the API host use the Identity host's persistent cache, so a value one host writes (for example an
    /// emailed two-factor code) is readable by the other, as in a deployed environment.
    /// </summary>
    /// <remarks>Call before the API host starts.</remarks>
    public void ShareIdentityPersistentCache()
    {
        ConfigureServices(services =>
        {
            var persistentCacheDescriptors = services
                .Where(descriptor => descriptor.ServiceType == typeof(IDistributedCache)
                                     && descriptor.IsKeyedService
                                     && Equals(descriptor.ServiceKey, "persistent"))
                .ToList();
            foreach (var descriptor in persistentCacheDescriptors)
            {
                services.Remove(descriptor);
            }

            services.AddKeyedSingleton<IDistributedCache>("persistent", (_, _) =>
                _identityApplicationFactory.Services.GetRequiredKeyedService<IDistributedCache>("persistent"));
        });
    }

    /// <summary>
    /// Helper for registering and logging in to a new account
    /// </summary>
    public async Task<(string Token, string RefreshToken)> LoginWithNewAccount(
        string email = "integration-test@bitwarden.com", string masterPasswordHash = "master_password_hash")
    {
        // This might be the first action in a test and since it forwards to the Identity server, we need to ensure that
        // this server is initialized since it's responsible for seeding the database.
        Assert.NotNull(Services);

        await _identityApplicationFactory.RegisterNewIdentityFactoryUserAsync(
            new RegisterFinishRequestModel
            {
                Email = email,
                MasterPasswordHash = masterPasswordHash,
                Kdf = KdfType.PBKDF2_SHA256,
                KdfIterations = KdfConstants.PBKDF2_ITERATIONS.Default,
                UserAsymmetricKeys = new KeysRequestModel()
                {
                    PublicKey = TestEncryptionConstants.PublicKey,
                    EncryptedPrivateKey = TestEncryptionConstants.AES256_CBC_HMAC_Encstring
                },
                UserSymmetricKey = TestEncryptionConstants.AES256_CBC_HMAC_Encstring,
            });

        return await _identityApplicationFactory.TokenFromPasswordAsync(email, masterPasswordHash);
    }

    /// <summary>
    /// Helper for logging in to an account
    /// </summary>
    public async Task<(string Token, string RefreshToken)> LoginAsync(string email = "integration-test@bitwarden.com", string masterPasswordHash = "master_password_hash")
    {
        return await _identityApplicationFactory.TokenFromPasswordAsync(email, masterPasswordHash);
    }

    /// <summary>
    /// Helper for logging in via client secret.
    /// Currently used for Secrets Manager service accounts
    /// </summary>
    public async Task<string> LoginWithClientSecretAsync(Guid clientId, string clientSecret)
    {
        return await _identityApplicationFactory.TokenFromAccessTokenAsync(clientId, clientSecret);
    }

    /// <summary>
    /// Helper for logging in with an Organization api key.
    /// Currently used for the Public Api
    /// </summary>
    public async Task<string> LoginWithOrganizationApiKeyAsync(string clientId, string clientSecret)
    {
        return await _identityApplicationFactory.TokenFromOrganizationApiKeyAsync(clientId, clientSecret);
    }

    /// <summary>
    /// Creates a scoped organization API key with the given scopes and returns an access token for it.
    /// Requires the scoped organization API keys feature flag, see <see cref="ScopedOrganizationApiKeysApiApplicationFactory"/>.
    /// </summary>
    public async Task<string> LoginWithScopedOrganizationApiKeyAsync(Guid organizationId, params string[] scopes)
    {
        var clientSecret = CoreHelpers.SecureRandomString(30);
        var key = await GetService<IApiKeyRepository>().CreateAsync(new ApiKey
        {
            OrganizationId = organizationId,
            Name = "Integration test key",
            ClientSecretHash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(clientSecret))),
            Scope = JsonSerializer.Serialize(scopes),
        });

        return await _identityApplicationFactory.TokenFromOrganizationApiKeyAsync(
            $"organization.{organizationId}.{key.Id}", clientSecret, scope: string.Join(' ', scopes));
    }
}
