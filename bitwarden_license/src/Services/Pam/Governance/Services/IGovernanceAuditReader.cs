using Bit.Pam.Enums;
using Bit.Pam.Models;

namespace Bit.Services.Pam.Governance.Services;

/// <summary>The events one bounded walk of the audit trail returned, and whether the walk stopped at its cap.</summary>
public record GovernanceAuditWalk(IReadOnlyList<AccessAuditEvent> Events, bool Truncated);

/// <summary>Reads whole kinds of audit event out of the trail, for the figures only the trail records.</summary>
public interface IGovernanceAuditReader
{
    /// <summary>False while the SQL audit kill switch is on: the trail is then incomplete and is not read.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Every event of <paramref name="kinds"/> in the inclusive range, newest first, up to
    /// <see cref="GovernanceAuditReader.MaxEvents"/>. Attempt/Outcome pairs arrive collapsed, as in the trail.
    /// </summary>
    Task<GovernanceAuditWalk> ReadAsync(
        Guid organizationId, DateTime since, DateTime until, IReadOnlyCollection<AccessAuditEventKind> kinds);
}
