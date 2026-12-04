CREATE PROCEDURE [dbo].[OrganizationPartnershipReconciliationExport_ReadActiveByOrganizationPartnershipId]
    @OrganizationPartnershipId UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON

    -- Status 0 is Pending and 1 is Running
    SELECT TOP 1
        *
    FROM
        [dbo].[OrganizationPartnershipReconciliationExportView]
    WHERE
        [OrganizationPartnershipId] = @OrganizationPartnershipId
        AND [Status] IN (0, 1)
    ORDER BY
        [CreationDate] ASC
END
