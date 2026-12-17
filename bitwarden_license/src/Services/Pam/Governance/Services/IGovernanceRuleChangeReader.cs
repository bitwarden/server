using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Services;

/// <summary>Reads the rule created, updated and deleted events of a range, as ids, kinds and dates only.</summary>
public interface IGovernanceRuleChangeReader
{
    /// <summary>Newest first. Only confirmed changes count: an Attempt with no Outcome may not have happened.</summary>
    Task<GovernanceRuleChanges> ReadAsync(Guid organizationId, DateTime since, DateTime until);
}
