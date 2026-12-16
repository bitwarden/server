using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Premium.Services;
using Bit.Core.Settings;
using Bit.Seeder.Extensions;

namespace Bit.Seeder.Scenes;

/// <summary>
/// The creation date, group and end date a scene writes to a user.
/// </summary>
internal readonly record struct ReversePremiumTrialValues(
    DateTime? CreationDate,
    ReversePremiumTrialGroup? Group,
    DateTime? EndDate)
{
    /// <summary>
    /// Resolves a scene's trial inputs. Explicit values win over the ones <paramref name="trialDaysLeft"/> derives,
    /// and the current group and end date fill whatever the inputs leave unset.
    /// </summary>
    internal static ReversePremiumTrialValues Resolve(
        IGlobalSettings globalSettings,
        DateTime now,
        int? accountAgeDays,
        int? trialDaysLeft,
        DateTime? requestedEndDate,
        ReversePremiumTrialGroup? requestedGroup,
        ReversePremiumTrialGroup? currentGroup = null,
        DateTime? currentEndDate = null)
    {
        if (accountAgeDays < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(accountAgeDays), accountAgeDays,
                "AccountAgeDays must be 0 or greater.");
        }

        var endDate = requestedEndDate is { } explicitEnd ? ToUtc(explicitEnd) : (DateTime?)null;
        var group = requestedGroup;

        var creationDate = accountAgeDays > 0 ? now.AddDays(-accountAgeDays.Value) : (DateTime?)null;

        if (trialDaysLeft is null && endDate is null && group is null)
        {
            return new ReversePremiumTrialValues(creationDate, currentGroup, currentEndDate);
        }

        globalSettings.ThrowIfSelfHosted("A reverse Premium trial");

        if (trialDaysLeft is { } daysLeft)
        {
            if (daysLeft > ReversePremiumTrialEnrollment.TrialLengthDays)
            {
                throw new ArgumentOutOfRangeException(nameof(trialDaysLeft), daysLeft,
                    $"TrialDaysLeft must be {ReversePremiumTrialEnrollment.TrialLengthDays} or less, the length of a trial.");
            }

            endDate ??= now.AddDays(daysLeft);
            group ??= ReversePremiumTrialGroup.Trial;
            creationDate ??= endDate.Value.AddDays(-ReversePremiumTrialEnrollment.TrialLengthDays);
        }

        group ??= currentGroup;
        endDate ??= group == ReversePremiumTrialGroup.Trial ? currentEndDate : null;

        if (group == ReversePremiumTrialGroup.Trial && endDate is null)
        {
            throw new InvalidOperationException(
                "A Trial group needs an end date. Set ReversePremiumTrialEndDate or TrialDaysLeft.");
        }

        if (group != ReversePremiumTrialGroup.Trial && endDate is not null)
        {
            throw new InvalidOperationException(
                "A reverse Premium trial end date is only valid with the Trial group, " +
                $"but the group is {group?.ToString() ?? "not set"}.");
        }

        return new ReversePremiumTrialValues(creationDate, group, endDate);
    }

    // JSON binding turns a value with a numeric offset into local time, and the columns store the clock value only.
    private static DateTime ToUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();
}
