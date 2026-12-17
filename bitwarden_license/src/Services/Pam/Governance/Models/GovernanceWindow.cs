using Bit.Services.Pam.OrganizationFeatures.Queries;

namespace Bit.Services.Pam.Governance.Models;

/// <summary>The time range every governance read is evaluated over.</summary>
public static class GovernanceWindow
{
    /// <summary>The span read when the caller names no start.</summary>
    public const int DefaultLookbackDays = 30;

    /// <summary>
    /// Resolves the caller's range through <see cref="AccessHistoryWindow"/>, so the retention limit and its
    /// <c>BadRequestException</c> are the audit trail's own. A missing start reaches back
    /// <see cref="DefaultLookbackDays"/> from the end; the end is never later than <paramref name="now"/>.
    /// </summary>
    public static (DateTime Start, DateTime End) Resolve(DateTime? start, DateTime? end, DateTime now)
    {
        var requestedEnd = end ?? now;
        var requestedStart = start ?? requestedEnd.AddDays(-DefaultLookbackDays);

        var (since, until) = AccessHistoryWindow.ResolveRange(requestedStart, requestedEnd, now);
        if (until > now)
        {
            until = now;
        }

        // A window entirely in the future, or entirely before retention, is empty rather than inverted.
        return (since > until ? until : since, until);
    }
}
