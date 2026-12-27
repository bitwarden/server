using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Premium.Services;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Utilities;
using Bit.Seeder.Models;
using Bit.Seeder.Sdk;
using Bit.Seeder.Services;
using Microsoft.AspNetCore.Identity;

namespace Bit.Seeder.Factories;

internal static class UserSeeder
{
    internal const string DefaultPassword = "asdfasdfasdf";

    internal static (User user, V1MasterPasswordRegistrationResponse keys) Create(
        UserSeed seed,
        IPasswordHasher<User> passwordHasher,
        IManglerService manglerService)
    {
        var hasPasswordOrHint = seed.Password is not null || seed.MasterPasswordHint is not null;
        if (seed.UsesSsoAuth && hasPasswordOrHint)
        {
            throw new InvalidOperationException(
                "UsesSsoAuth accounts have no master password, so Password and MasterPasswordHint must not be set.");
        }

        // When keys are provided, caller owns email/key consistency - don't mangle
        var keys = seed.Keys;
        var mangledEmail = keys == null ? manglerService.Mangle(seed.Email) : seed.Email;

        keys ??= MakeKeys(mangledEmail, seed.Password ?? DefaultPassword, seed.KdfIterations);

        var user = new User
        {
            Id = CombGuid.Generate(),
            Name = seed.Name ?? mangledEmail.Split('@')[0],
            Email = mangledEmail,
            EmailVerified = seed.EmailVerified,
            MasterPassword = null,
            MasterPasswordHint = seed.MasterPasswordHint,
            SecurityStamp = Guid.NewGuid().ToString(),
            Key = seed.UsesSsoAuth ? null : keys.MasterPasswordUnlock.MasterKeyWrappedUserKey,
            PublicKey = keys.PublicKey,
            PrivateKey = ((WrappedAccountCryptographicState.V1)keys.AccountCryptographicState).PrivateKey,
            Premium = seed.Premium,
            PremiumExpirationDate = seed.Premium ? DateTime.UtcNow.AddYears(1) : null,
            MaxStorageGb = seed.MaxStorageGb,
            Gateway = seed.Gateway,
            GatewayCustomerId = seed.GatewayCustomerId,
            GatewaySubscriptionId = seed.GatewaySubscriptionId,
            AvatarColor = seed.AvatarColor,
            ForcePasswordReset = seed.ForcePasswordReset,
            UsesKeyConnector = seed.UsesKeyConnector,
            ApiKey = CoreHelpers.SecureRandomString(30),
            Kdf = KdfType.PBKDF2_SHA256,
            KdfIterations = seed.KdfIterations
        };

        // Set only when supplied so the entity's own default ("en-US") survives.
        if (seed.Culture is not null)
        {
            user.Culture = seed.Culture;
        }

        if (seed.CreationDate is not null)
        {
            user.CreationDate = seed.CreationDate.Value;
        }

        if (seed.TwoFactorProviders is not null)
        {
            user.SetTwoFactorProviders(seed.TwoFactorProviders);
        }

        if (!seed.UsesSsoAuth)
        {
            user.MasterPassword = passwordHasher.HashPassword(
                user, keys.MasterPasswordAuthentication.MasterPasswordAuthenticationHash);
        }

        return (user, keys);
    }

    /// <summary>
    /// Registers a master password account with user encryption V1, as a client does.
    /// </summary>
    internal static V1MasterPasswordRegistrationResponse MakeKeys(string email, string password, int kdfIterations)
    {
        using var client = new SeederClient();
        using var keyCreation = client.KeyCreation();
        return keyCreation.MakeV1MasterPasswordRegistration(
            new MasterPasswordRegistrationRequest(email, password), new Kdf.Pbkdf2((uint)kdfIterations));
    }

    /// <summary>
    /// Sets the user's reverse Premium trial group and end date, and moves the creation date to match. Explicit values
    /// win over the ones <paramref name="trialDaysLeft"/> derives, and values left unset keep what the user has.
    /// </summary>
    internal static void SetReversePremiumTrial(
        User user,
        DateTime now,
        int? accountAgeDays,
        int? trialDaysLeft,
        DateTime? endDate,
        ReversePremiumTrialGroup? group)
    {
        var resolvedEndDate = endDate is { } explicitEnd ? ToUtc(explicitEnd) : (DateTime?)null;

        if (trialDaysLeft is { } daysLeft)
        {
            resolvedEndDate ??= now.AddDays(daysLeft);
            group ??= ReversePremiumTrialGroup.Trial;
            user.CreationDate = resolvedEndDate.Value.AddDays(-ReversePremiumTrialEnrollment.TrialLengthDays);
        }

        if (accountAgeDays > 0)
        {
            user.CreationDate = now.AddDays(-accountAgeDays.Value);
        }

        user.ReversePremiumTrialGroup = group ?? user.ReversePremiumTrialGroup;
        user.ReversePremiumTrialEndDate = resolvedEndDate ??
            (user.ReversePremiumTrialGroup == ReversePremiumTrialGroup.Trial ? user.ReversePremiumTrialEndDate : null);
    }

    /// <summary>
    /// Returns the user to never evaluated by clearing the reverse Premium trial group and end date.
    /// </summary>
    internal static void ClearReversePremiumTrial(User user)
    {
        user.ReversePremiumTrialGroup = null;
        user.ReversePremiumTrialEndDate = null;
    }

    // JSON binding turns a value with a numeric offset into local time, and the columns store the clock value only.
    private static DateTime ToUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();
}
