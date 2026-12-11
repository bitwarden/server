#nullable enable
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Business.Tokenables;
using Bit.Core.Billing.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Tokens;
using Bit.Core.Utilities;

namespace Bit.Core.Billing.TrialInitiation.Registration.Implementations;

public class SendTrialInitiationEmailForRegistrationCommand(
    IUserRepository userRepository,
    GlobalSettings globalSettings,
    IMailService mailService,
    IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable> tokenDataFactory,
    IRegistrationEmailVerificationTokenableFactory tokenableFactory)
    : ISendTrialInitiationEmailForRegistrationCommand
{
    public async Task<string?> Handle(
        string email,
        string? name,
        bool receiveMarketingEmails,
        ProductTierType productTier,
        IEnumerable<ProductType> products,
        int trialLength,
        bool paymentOptional = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        var requestedProducts = products as IReadOnlyCollection<ProductType> ?? [.. products];

        if (requestedProducts.Contains(ProductType.PrivilegedControls))
        {
            ValidatePrivilegedControlsConfiguration(productTier, requestedProducts);
        }

        var userExists = await CheckUserExistsConstantTimeAsync(email);
        var token = GenerateToken(email, name, receiveMarketingEmails, emailSent: globalSettings.EnableEmailVerification);

        if (!globalSettings.EnableEmailVerification)
        {
            await PerformConstantTimeOperationsAsync();

            if (userExists)
            {
                throw new BadRequestException($"Email {email} is already taken");
            }

            return token;
        }

        await PerformConstantTimeOperationsAsync();

        await mailService.SendTrialInitiationSignupEmailAsync(userExists, email, token, productTier, requestedProducts, trialLength, paymentOptional);

        return null;
    }

    private static void ValidatePrivilegedControlsConfiguration(
        ProductTierType productTier,
        IReadOnlyCollection<ProductType> products)
    {
        if (!products.Contains(ProductType.PasswordManager))
        {
            throw new BadRequestException("Privileged Controls requires Password Manager.");
        }

        if (productTier != ProductTierType.Enterprise)
        {
            throw new BadRequestException("Privileged Controls is only available on Password Manager Enterprise.");
        }

        if (products.Contains(ProductType.SecretsManager))
        {
            throw new BadRequestException("Privileged Controls cannot be combined with Secrets Manager.");
        }
    }

    /// <summary>
    /// Perform constant time operations to prevent timing attacks
    /// </summary>
    private static async Task PerformConstantTimeOperationsAsync()
    {
        await Task.Delay(130);
    }

    private string GenerateToken(string email, string? name, bool receiveMarketingEmails, bool emailSent)
    {
        var tokenable = tokenableFactory.CreateToken(
            email, name, receiveMarketingEmails, emailSent, RegistrationSource.PaidPlanTrial);
        return tokenDataFactory.Protect(tokenable);
    }

    private async Task<bool> CheckUserExistsConstantTimeAsync(string email)
    {
        var user = await userRepository.GetByEmailAsync(email);

        return CoreHelpers.FixedTimeEquals(user?.Email.ToLowerInvariant() ?? string.Empty, email.ToLowerInvariant());
    }
}
