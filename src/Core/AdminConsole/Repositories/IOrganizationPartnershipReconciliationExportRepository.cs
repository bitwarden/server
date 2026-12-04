using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums.Partnerships;
using Bit.Core.Repositories;

namespace Bit.Core.AdminConsole.Repositories;

public interface IOrganizationPartnershipReconciliationExportRepository
    : IRepository<OrganizationPartnershipReconciliationExport, Guid>
{
    /// <summary>
    /// Exports in <see cref="PartnershipReconciliationExportStatus.Pending"/>, oldest first.
    /// </summary>
    Task<ICollection<OrganizationPartnershipReconciliationExport>> GetManyPendingAsync();

    /// <summary>
    /// The partnership's oldest export that is still Pending or Running, or null when it has none.
    /// </summary>
    Task<OrganizationPartnershipReconciliationExport?> GetActiveByOrganizationPartnershipIdAsync(
        Guid organizationPartnershipId);

    /// <summary>
    /// Running exports that were started (claimed) at or before <paramref name="startedBefore"/>.
    /// </summary>
    Task<ICollection<OrganizationPartnershipReconciliationExport>> GetManyRunningStartedBeforeAsync(
        DateTime startedBefore);

    /// <summary>
    /// Exports whose ExpirationDate is at or before <paramref name="asOf"/>, in any status.
    /// </summary>
    Task<ICollection<OrganizationPartnershipReconciliationExport>> GetManyExpiredAsync(DateTime asOf);

    /// <summary>
    /// Moves the export from Pending to Running only if it is still Pending, so concurrent workers never process the
    /// same export twice.
    /// </summary>
    /// <returns>True if this caller claimed the export.</returns>
    Task<bool> StartIfPendingAsync(Guid id, DateTime revisionDate);
}
