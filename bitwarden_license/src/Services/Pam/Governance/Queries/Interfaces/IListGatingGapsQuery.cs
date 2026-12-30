using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Queries.Interfaces;

/// <summary>
/// The organization's gating gaps, recomputed from its current inventory on every call. The whole list is returned; it
/// is not paged, since the Coverage page sorts, searches and exports all of it.
/// </summary>
public interface IListGatingGapsQuery
{
    Task<IReadOnlyList<GatingGap>> ListAsync(Guid organizationId);
}
