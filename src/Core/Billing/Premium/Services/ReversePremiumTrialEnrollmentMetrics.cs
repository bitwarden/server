using System.Diagnostics.Metrics;

namespace Bit.Core.Billing.Premium.Services;

/// <summary>
/// Counts reverse Premium trial enrollment outcomes. The reason and registration path are stored
/// nowhere else, and production console logging drops Information-level entries, so this counter
/// is how they are observed.
/// </summary>
/// <remarks>
/// Registered as a singleton so the counter is created once. Tags are aggregate values only. Never
/// add the user's id or email.
/// </remarks>
public sealed class ReversePremiumTrialEnrollmentMetrics
{
    // The Bitwarden.Server.Sdk exports meters named "Bitwarden.*".
    public const string MeterName = "Bitwarden.Billing";
    public const string EnrollmentsCounterName = "billing.reverse_premium_trial.enrollments";
    public const string ResultTagName = "result";
    public const string ReasonTagName = "reason";
    public const string RegistrationPathTagName = "registration_path";

    private readonly Counter<long> _enrollments;

    public ReversePremiumTrialEnrollmentMetrics(IMeterFactory meterFactory)
    {
        _enrollments = meterFactory.Create(MeterName).CreateCounter<long>(
            EnrollmentsCounterName,
            unit: "{account}",
            description: "New accounts evaluated for the reverse Premium trial, by outcome.");
    }

    public void Record(ReversePremiumTrialAssignment assignment) =>
        _enrollments.Add(1,
            new KeyValuePair<string, object?>(ResultTagName, assignment.Group.ToString()),
            new KeyValuePair<string, object?>(ReasonTagName, assignment.Reason),
            new KeyValuePair<string, object?>(RegistrationPathTagName, assignment.RegistrationPath.ToString()));
}
