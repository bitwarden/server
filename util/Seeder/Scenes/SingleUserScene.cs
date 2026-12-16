using System.ComponentModel.DataAnnotations;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Services;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using OtpNet;

namespace Bit.Seeder.Scenes;

public struct SingleUserSceneResult
{
    public Guid UserId { get; init; }
    public string Kdf { get; init; }
    public int KdfIterations { get; init; }
    public string Key { get; init; }
    public string DecryptedKeyB64 { get; init; }
    public string PublicKey { get; init; }
    public string PrivateKey { get; init; }
    public string ApiKey { get; init; }
    public bool PremiumLicenseWritten { get; init; }
    public string? PremiumLicenseWarning { get; init; }
    public string? TwoFactorRecoveryCode { get; init; }
    public string? AuthenticatorKey { get; init; }
    public string? YubiKeyId { get; init; }
    public DateTime CreationDate { get; init; }
    public ReversePremiumTrialGroup? ReversePremiumTrialGroup { get; init; }
    public DateTime? ReversePremiumTrialEndDate { get; init; }
}

/// <summary>
/// Creates a single user using the provided account details.
/// </summary>
public class SingleUserScene(
    IPasswordHasher<User> passwordHasher,
    IUserRepository userRepository,
    IManglerService manglerService,
    Func<ILicensingService> licenseServiceFactory,
    ISeederLicenseSigner licenseSigner,
    IGlobalSettings globalSettings,
    ILogger<SingleUserScene> logger) : IScene<SingleUserScene.Request, SingleUserSceneResult>
{
    public class Request
    {
        [Required]
        public required string Email { get; set; }
        [Required]
        public required string Password { get; set; }
        public bool EmailVerified { get; set; } = false;
        public bool Premium { get; set; } = false;
        public bool SelfHosted { get; set; } = false;
        public GatewayType? Gateway { get; set; }
        public string? GatewayCustomerId { get; set; }
        public string? GatewaySubscriptionId { get; set; }
        /// <summary>
        /// PBKDF2 iteration count. Null uses <see cref="UserSeed.DefaultKdfIterations"/>.
        /// </summary>
        public int? KdfIterations { get; set; }
        /// <summary>
        /// Enrolls the user in email two-factor authentication, delivered to the (mangled) account email.
        /// </summary>
        public bool EnrollInEmail2Fa { get; set; } = false;
        /// <summary>
        /// Enrolls the user in authenticator app (TOTP) two-factor authentication, a free provider.
        /// </summary>
        public bool EnrollInAuthenticator2Fa { get; set; } = false;
        /// <summary>
        /// Enrolls the user in YubiKey OTP two-factor authentication, a premium provider. With
        /// <see cref="Premium"/> false this models a user whose premium has lapsed: the provider stays
        /// stored and listed but is not usable to log in.
        /// </summary>
        public bool EnrollInYubiKey2Fa { get; set; } = false;
        /// <summary>
        /// Stores an undecryptable private key, the state the web Data Recovery tool detects and replaces.
        /// </summary>
        public bool CorruptPrivateKey { get; set; } = false;
        /// <summary>
        /// Backdates the account by this many days (CreationDate = now - N). Null or 0 seeds a present-day account.
        /// Accounts under 24 hours old skip new device verification, so use 1 or more to exercise it.
        /// </summary>
        public int? AccountAgeDays { get; set; }
        /// <summary>
        /// Seeds a reverse Premium trial in the Trial group with this many days left: the end date is now + N and
        /// the creation date is the end date minus the trial length. 0 or less seeds a trial that ended that many
        /// days ago.
        /// </summary>
        public int? TrialDaysLeft { get; set; }
        /// <summary>
        /// The reverse Premium trial end date, in UTC when it has no offset. Wins over <see cref="TrialDaysLeft"/>.
        /// Valid only with the Trial group.
        /// </summary>
        public DateTime? ReversePremiumTrialEndDate { get; set; }
        /// <summary>
        /// The reverse Premium trial group. Null leaves the account never evaluated. With
        /// <see cref="TrialDaysLeft"/> it must be Trial.
        /// </summary>
        public ReversePremiumTrialGroup? ReversePremiumTrialGroup { get; set; }
    }

    private const int MinKdfIterations = 5_000;

    public async Task<SceneResult<SingleUserSceneResult>> SeedAsync(Request request)
    {
        if (request.KdfIterations is { } kdfIterations &&
            (kdfIterations < MinKdfIterations || kdfIterations > KdfConstants.PBKDF2_ITERATIONS.Max))
        {
            throw new ArgumentOutOfRangeException(nameof(request.KdfIterations), kdfIterations,
                $"KdfIterations must be between {MinKdfIterations:N0} and {KdfConstants.PBKDF2_ITERATIONS.Max:N0}.");
        }

        var trial = ReversePremiumTrialValues.Resolve(
            globalSettings,
            DateTime.UtcNow,
            request.AccountAgeDays,
            request.TrialDaysLeft,
            request.ReversePremiumTrialEndDate,
            request.ReversePremiumTrialGroup);

        if (request.SelfHosted && request.Premium)
        {
            globalSettings.ThrowIfNotSelfHosted("A SelfHosted premium user");
        }

        globalSettings.ThrowIfSelfHostedWithGatewayIds(request.GatewayCustomerId, request.GatewaySubscriptionId);

        var (user, keys) = UserSeeder.Create(
            new UserSeed
            {
                Email = request.Email,
                EmailVerified = request.EmailVerified || request.Premium,
                Premium = request.Premium,
                MaxStorageGb = request.Premium ? (short)1 : null,
                Password = request.Password,
                Gateway = request.Gateway,
                GatewayCustomerId = request.GatewayCustomerId,
                GatewaySubscriptionId = request.GatewaySubscriptionId,
                KdfIterations = request.KdfIterations ?? UserSeed.DefaultKdfIterations,
                CreationDate = trial.CreationDate,
                ReversePremiumTrialGroup = trial.Group,
                ReversePremiumTrialEndDate = trial.EndDate
            },
            passwordHasher,
            manglerService);

        var twoFactorProviders = BuildTwoFactorProviders(request, user.Email);
        if (twoFactorProviders.Count > 0)
        {
            user.SetTwoFactorProviders(twoFactorProviders);
            // UserService.SetTwoFactorProvider generates a recovery code on enrollment; mirror it.
            user.TwoFactorRecoveryCode = CoreHelpers.SecureRandomString(32, upper: false, special: false);
        }

        if (request.CorruptPrivateKey)
        {
            // Corrupt the first IV char so the MAC check fails (mirrors QA's manual DB script).
            var privateKey = user.PrivateKey!;
            user.PrivateKey = privateKey[..2] + (privateKey[2] == 'X' ? 'Y' : 'X') + privateKey[3..];
        }

        await userRepository.CreateAsync(user);

        var licenseOutcome = default(LicenseWriteOutcome);
        if (request.SelfHosted && user.Premium)
        {
            licenseOutcome = await SelfHostLicenseService.WriteLicenseAsync(licenseServiceFactory, licenseSigner, user, logger);
        }

        return new SceneResult<SingleUserSceneResult>(
            result: new SingleUserSceneResult
            {
                PremiumLicenseWritten = licenseOutcome.Written,
                PremiumLicenseWarning = licenseOutcome.Warning,
                UserId = user.Id,
                TwoFactorRecoveryCode = user.TwoFactorRecoveryCode,
                AuthenticatorKey = GetMetaData(twoFactorProviders, TwoFactorProviderType.Authenticator, "Key"),
                YubiKeyId = GetMetaData(twoFactorProviders, TwoFactorProviderType.YubiKey, "Key1"),
                Kdf = user.Kdf.ToString(),
                KdfIterations = user.KdfIterations,
                Key = user.Key!,
                PublicKey = user.PublicKey!,
                PrivateKey = user.PrivateKey!,
                ApiKey = user.ApiKey!,
                DecryptedKeyB64 = keys.Key,
                CreationDate = user.CreationDate,
                ReversePremiumTrialGroup = user.ReversePremiumTrialGroup,
                ReversePremiumTrialEndDate = user.ReversePremiumTrialEndDate
            },
            mangleMap: manglerService.GetMangleMap());
    }

    private static Dictionary<TwoFactorProviderType, TwoFactorProvider> BuildTwoFactorProviders(
        Request request, string email)
    {
        var providers = new Dictionary<TwoFactorProviderType, TwoFactorProvider>();

        if (request.EnrollInEmail2Fa)
        {
            providers[TwoFactorProviderType.Email] = new TwoFactorProvider
            {
                MetaData = new Dictionary<string, object> { ["Email"] = email.ToLowerInvariant() },
                Enabled = true
            };
        }

        if (request.EnrollInAuthenticator2Fa)
        {
            providers[TwoFactorProviderType.Authenticator] = new TwoFactorProvider
            {
                MetaData = new Dictionary<string, object>
                {
                    ["Key"] = Base32Encoding.ToString(KeyGeneration.GenerateRandomKey(20))
                },
                Enabled = true
            };
        }

        if (request.EnrollInYubiKey2Fa)
        {
            providers[TwoFactorProviderType.YubiKey] = new TwoFactorProvider
            {
                MetaData = new Dictionary<string, object?>
                {
                    ["Key1"] = CoreHelpers.SecureRandomString(12, upper: false, numeric: false),
                    ["Key2"] = null,
                    ["Key3"] = null,
                    ["Key4"] = null,
                    ["Key5"] = null,
                    ["Nfc"] = false
                }!,
                Enabled = true
            };
        }

        return providers;
    }

    private static string? GetMetaData(
        Dictionary<TwoFactorProviderType, TwoFactorProvider> providers, TwoFactorProviderType type, string key) =>
        providers.TryGetValue(type, out var provider) ? provider.MetaData[key] as string : null;
}
