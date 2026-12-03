CREATE PROCEDURE [dbo].[OrganizationPartnershipReconciliationExport_ReadManyRunningStartedBefore]
    @StartedBefore DATETIME2(7)
AS
BEGIN
    SET NOCOUNT ON

    -- Status 1 is Running. StartIfPending sets RevisionDate when it claims the export.
    SELECT
        *
    FROM
        [dbo].[OrganizationPartnershipReconciliationExportView]
    WHERE
        [Status] = 1
        AND [RevisionDate] <= @StartedBefore
END
