using Bit.Core.Repositories;
using Bit.Pam.Entities;

namespace Bit.Pam.Repositories;

public interface IPamTargetSystemRepository : IRepository<PamTargetSystem, Guid>
{
    Task<ICollection<PamTargetSystem>> GetManyByOrganizationIdAsync(Guid organizationId);

    /// <summary>
    /// Deletes the target's assignments and then the target in one transaction. Returns false while a rotation config
    /// names the target. The foreign key from the config to the target also refuses the delete when a config commits
    /// during the delete, so the delete cannot orphan a credential.
    /// </summary>
    Task<bool> DeleteWithAssignmentsAsync(Guid targetSystemId);
}
