using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Queries.Interfaces;

public interface IListGatingGapsQuery
{
    /// <summary>One page of the items gated in one collection but reachable ungated through another, by item id.</summary>
    Task<GovernancePage<GatingGap>> ListAsync(Guid organizationId, int offset, int pageSize);
}
