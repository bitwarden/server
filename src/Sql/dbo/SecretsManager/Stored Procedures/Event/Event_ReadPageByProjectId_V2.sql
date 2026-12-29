CREATE PROCEDURE [dbo].[Event_ReadPageByProjectId_V2]
    @OrganizationId UNIQUEIDENTIFIER,
    @ProjectId UNIQUEIDENTIFIER,
    @StartDate DATETIME2(7),
    @EndDate DATETIME2(7),
    @BeforeDate DATETIME2(7),
    @PageSize INT,
    @BeforeId UNIQUEIDENTIFIER = NULL
AS
BEGIN
    SET NOCOUNT ON

    -- [Date] is not unique, so [Id] breaks ties. No index covers both, and ordering by both in one step would sort
    -- every matching event. WITH TIES reads only as far as the page's last date, so only those events are sorted.
    SELECT TOP (@PageSize)
        *
    FROM (
        SELECT TOP (@PageSize) WITH TIES
            e.Id,
            e.Date,
            e.Type,
            e.UserId,
            e.OrganizationId,
            e.InstallationId,
            e.ProviderId,
            e.CipherId,
            e.CollectionId,
            e.PolicyId,
            e.GroupId,
            e.OrganizationUserId,
            e.ProviderUserId,
            e.ProviderOrganizationId,
            e.DeviceType,
            e.IpAddress,
            e.ActingUserId,
            e.SystemUser,
            e.DomainName,
            e.SecretId,
            e.ServiceAccountId,
            e.ProjectId
        FROM
            [dbo].[EventView] e
        WHERE
            [Date] >= @StartDate
            -- A single upper bound, so that later pages seek to @BeforeDate instead of reading from the newest event
            AND [Date] <= COALESCE(@BeforeDate, @EndDate)
            AND (
                @BeforeDate IS NULL
                OR [Date] < @BeforeDate
                OR ([Date] = @BeforeDate AND [Id] < @BeforeId)
            )
            AND [OrganizationId] = @OrganizationId
            AND [ProjectId] = @ProjectId
        ORDER BY [Date] DESC
    ) [Page]
    ORDER BY [Date] DESC, [Id] DESC
END
