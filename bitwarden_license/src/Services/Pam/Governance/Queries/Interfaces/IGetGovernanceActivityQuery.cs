using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Queries.Interfaces;

public interface IGetGovernanceActivityQuery
{
    /// <summary>One point per UTC day from the start's day to the end's day, zero-filled.</summary>
    /// <exception cref="Bit.Core.Exceptions.BadRequestException">The range is wider than the retention window.</exception>
    Task<GovernanceActivity> GetAsync(Guid organizationId, DateTime? start, DateTime? end);
}
