using Bit.Core.Repositories;
using Bit.Pam.Entities;
using Bit.Pam.Models;

namespace Bit.Pam.Repositories;

public interface IAccessRuleRepository : IRepository<AccessRule, Guid>
{
    Task<ICollection<AccessRule>> GetManyByOrganizationIdAsync(Guid organizationId);

    Task<AccessRuleDetails?> GetDetailsByIdAsync(Guid id);

    Task<ICollection<AccessRuleDetails>> GetManyDetailsByOrganizationIdAsync(Guid organizationId);

    /// <summary>
    /// Every collection the cipher is in, each flagged with whether an enabled access rule of
    /// <paramref name="organizationId"/> gates it. A collection outside the organization is never flagged.
    /// </summary>
    Task<ICollection<CipherCollectionGate>> GetCollectionGatesByCipherIdAsync(Guid organizationId, Guid cipherId);
}
