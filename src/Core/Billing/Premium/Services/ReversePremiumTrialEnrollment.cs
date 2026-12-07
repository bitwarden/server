using Bit.Core.Auth.Enums;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Settings;
using Bitwarden.Server.Sdk.Features;
using Microsoft.Extensions.Logging;

namespace Bit.Core.Billing.Premium.Services;

public class ReversePremiumTrialEnrollment : IReversePremiumTrialEnrollment
{
    public const int TrialLengthDays = 30;

    /// <summary>
    /// Share of eligible accounts given the trial when the percentage flag has no value.
    /// </summary>
    public const int DefaultTrialPercentage = 50;

    private readonly IGlobalSettings _globalSettings;
    private readonly IFeatureService _featureService;
    private readonly ReversePremiumTrialEnrollmentMetrics _metrics;
    private readonly ILogger<ReversePremiumTrialEnrollment> _logger;

    public ReversePremiumTrialEnrollment(
        IGlobalSettings globalSettings,
        IFeatureService featureService,
        ReversePremiumTrialEnrollmentMetrics metrics,
        ILogger<ReversePremiumTrialEnrollment> logger)
    {
        _globalSettings = globalSettings;
        _featureService = featureService;
        _metrics = metrics;
        _logger = logger;
    }

    public ReversePremiumTrialAssignment? Assign(
        User user, RegistrationPath registrationPath, RegistrationSource? registrationSource = null)
    {
        // The end date alone grants access and both values are insert-only, so they are decided here
        // and nowhere else. Anything already on the user is discarded before the outcome is applied.
        user.ReversePremiumTrialGroup = null;
        user.ReversePremiumTrialEndDate = null;

        if (_globalSettings.SelfHosted || !_featureService.IsEnabled(FeatureFlagKeys.PM35254_ReversePremiumTrial))
        {
            // Not evaluated: both columns stay null and there is nothing to record.
            return null;
        }

        var ineligibleReason = GetIneligibleReason(user, registrationPath, registrationSource);
        if (ineligibleReason is not null)
        {
            user.ReversePremiumTrialGroup = ReversePremiumTrialGroup.Ineligible;
        }
        else if (DrawPercentile() < GetTrialPercentage())
        {
            user.ReversePremiumTrialGroup = ReversePremiumTrialGroup.Trial;
            user.ReversePremiumTrialEndDate = user.CreationDate.AddDays(TrialLengthDays);
        }
        else
        {
            // Eligible but held out, so the two groups can be compared.
            user.ReversePremiumTrialGroup = ReversePremiumTrialGroup.Control;
        }

        return new ReversePremiumTrialAssignment(
            user.ReversePremiumTrialGroup.Value, ineligibleReason ?? "eligible", registrationPath);
    }

    public void RecordEnrollment(ReversePremiumTrialAssignment? assignment)
    {
        if (assignment is null)
        {
            return;
        }

        // Counted in aggregate only. Never add the user's id or email here. The counter is what
        // production observes: its console logging drops entries below Warning.
        _metrics.Record(assignment);
        _logger.LogInformation(
            "Reverse Premium trial enrollment: {Result}, reason {Reason}, path {RegistrationPath}",
            assignment.Group, assignment.Reason, assignment.RegistrationPath);
    }

    /// <summary>
    /// A number from 0 to 99. Each new account gets its own independent draw.
    /// This splits an experiment; it is not a security control.
    /// </summary>
    protected virtual int DrawPercentile() => Random.Shared.Next(100);

    private int GetTrialPercentage() =>
        Math.Clamp(
            _featureService.GetIntVariation(
                FeatureFlagKeys.PM35254_ReversePremiumTrialPercentage, DefaultTrialPercentage),
            0, 100);

    /// <summary>
    /// Returns why the account is ineligible, or null when it is eligible.
    /// </summary>
    private static string? GetIneligibleReason(
        User user, RegistrationPath registrationPath, RegistrationSource? registrationSource) =>
        registrationPath switch
        {
            RegistrationPath.EmergencyAccessInvite => null,
            RegistrationPath.EmailVerification when !user.EmailVerified => "email-not-verified",
            RegistrationPath.EmailVerification => registrationSource switch
            {
                RegistrationSource.Standard => null,
                RegistrationSource.PremiumIntent => "premium-intent",
                RegistrationSource.PaidPlanTrial => "paid-plan-trial",
                // Null (a token from before the source was recorded) or a value this code does not know.
                _ => "source-unknown",
            },
            RegistrationPath.EmailVerificationWithOpenOrganizationInvite => "organization-invite",
            RegistrationPath.OrganizationInvite => "organization-invite",
            RegistrationPath.SponsoredFamilies => "sponsored-families",
            RegistrationPath.ProviderInvite => "provider-invite",
            RegistrationPath.SalesAssisted => "sales-assisted",
            RegistrationPath.SsoProvisioned => "sso-provisioned",
            _ => "unsupported-path",
        };
}
