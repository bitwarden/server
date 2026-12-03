using Bit.Core.AdminConsole.Enums.Partnerships;
using Bit.Core.AdminConsole.OrganizationFeatures.Partnerships.Interfaces;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.AdminConsole.Services;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Settings;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Partnerships;

public class GetPartnershipReconciliationExportQuery(
    IOrganizationPartnershipReconciliationExportRepository exportRepository,
    IPartnershipReconciliationExportStorageService storageService,
    GlobalSettings globalSettings,
    TimeProvider timeProvider)
    : IGetPartnershipReconciliationExportQuery
{
    public async Task<CommandResult<PartnershipReconciliationExportDetails>> GetAsync(
        Guid organizationPartnershipId, Guid exportId)
    {
        var export = await exportRepository.GetByIdAsync(exportId);
        if (export is null || export.OrganizationPartnershipId != organizationPartnershipId)
        {
            return new ReconciliationExportNotFound();
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var downloadable = export is { Status: PartnershipReconciliationExportStatus.Completed, BlobName: not null } &&
                           export.ExpirationDate > now;
        var downloadUrl = downloadable ? await storageService.GetDownloadUrlAsync(export.BlobName!) : null;
        // Issued with the same lifetime just before this point, so this errs early rather than late.
        DateTime? downloadUrlExpiresAt = downloadUrl is null
            ? null
            : now.Add(globalSettings.Partnerships.ReconciliationExportDownloadUrlLifetime);

        return new PartnershipReconciliationExportDetails(export, downloadUrl, downloadUrlExpiresAt);
    }
}
