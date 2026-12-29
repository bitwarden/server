CREATE OR ALTER PROCEDURE [dbo].[Event_ReadPageByCipherId]
    @OrganizationId UNIQUEIDENTIFIER,
    @UserId UNIQUEIDENTIFIER,
    @CipherId UNIQUEIDENTIFIER,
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
            *
        FROM
            [dbo].[EventView]
        WHERE
            [Date] >= @StartDate
            -- A single upper bound, so that later pages seek to @BeforeDate instead of reading from the newest event
            AND [Date] <= COALESCE(@BeforeDate, @EndDate)
            AND (
                @BeforeDate IS NULL
                OR [Date] < @BeforeDate
                OR ([Date] = @BeforeDate AND [Id] < @BeforeId)
            )
            AND (
                -- An organization item's events are scoped by the organization alone. Some of them carry a
                -- UserId (for example, PAM events record the requester), and they still belong to the item.
                (@OrganizationId IS NOT NULL AND [OrganizationId] = @OrganizationId)
                OR (
                    @OrganizationId IS NULL
                    AND [OrganizationId] IS NULL
                    AND (
                        (@UserId IS NULL AND [UserId] IS NULL)
                        OR (@UserId IS NOT NULL AND [UserId] = @UserId)
                    )
                )
            )
            AND [CipherId]  = @CipherId
        ORDER BY [Date] DESC
    ) [Page]
    ORDER BY [Date] DESC, [Id] DESC
END
GO

CREATE OR ALTER PROCEDURE [dbo].[Event_ReadPageByOrganizationId]
    @OrganizationId UNIQUEIDENTIFIER,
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
            *
        FROM
            [dbo].[EventView]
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
        ORDER BY [Date] DESC
    ) [Page]
    ORDER BY [Date] DESC, [Id] DESC
END
GO

CREATE OR ALTER PROCEDURE [dbo].[Event_ReadPageByOrganizationIdActingUserId]
    @OrganizationId UNIQUEIDENTIFIER,
    @ActingUserId UNIQUEIDENTIFIER,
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
            *
        FROM
            [dbo].[EventView]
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
            AND [ActingUserId] = @ActingUserId
        ORDER BY [Date] DESC
    ) [Page]
    ORDER BY [Date] DESC, [Id] DESC
END
GO

CREATE OR ALTER PROCEDURE [dbo].[Event_ReadPageByProviderId]
    @ProviderId UNIQUEIDENTIFIER,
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
            *
        FROM
            [dbo].[EventView]
        WHERE
            [Date] >= @StartDate
            -- A single upper bound, so that later pages seek to @BeforeDate instead of reading from the newest event
            AND [Date] <= COALESCE(@BeforeDate, @EndDate)
            AND (
                @BeforeDate IS NULL
                OR [Date] < @BeforeDate
                OR ([Date] = @BeforeDate AND [Id] < @BeforeId)
            )
            AND [ProviderId] = @ProviderId
        ORDER BY [Date] DESC
    ) [Page]
    ORDER BY [Date] DESC, [Id] DESC
END
GO

CREATE OR ALTER PROCEDURE [dbo].[Event_ReadPageByProviderIdActingUserId]
    @ProviderId UNIQUEIDENTIFIER,
    @ActingUserId UNIQUEIDENTIFIER,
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
            *
        FROM
            [dbo].[EventView]
        WHERE
            [Date] >= @StartDate
            -- A single upper bound, so that later pages seek to @BeforeDate instead of reading from the newest event
            AND [Date] <= COALESCE(@BeforeDate, @EndDate)
            AND (
                @BeforeDate IS NULL
                OR [Date] < @BeforeDate
                OR ([Date] = @BeforeDate AND [Id] < @BeforeId)
            )
            AND [ProviderId] = @ProviderId
            AND [ActingUserId] = @ActingUserId
        ORDER BY [Date] DESC
    ) [Page]
    ORDER BY [Date] DESC, [Id] DESC
END
GO

CREATE OR ALTER PROCEDURE [dbo].[Event_ReadPageBySendId]
    @OrganizationId UNIQUEIDENTIFIER,
    @SendId UNIQUEIDENTIFIER,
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
            *
        FROM
            [dbo].[EventView]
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
            AND [SendId] = @SendId
        ORDER BY [Date] DESC
    ) [Page]
    ORDER BY [Date] DESC, [Id] DESC
END
GO

CREATE OR ALTER PROCEDURE [dbo].[Event_ReadPageByUserId]
    @UserId UNIQUEIDENTIFIER,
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
            *
        FROM
            [dbo].[EventView]
        WHERE
            [Date] >= @StartDate
            -- A single upper bound, so that later pages seek to @BeforeDate instead of reading from the newest event
            AND [Date] <= COALESCE(@BeforeDate, @EndDate)
            AND (
                @BeforeDate IS NULL
                OR [Date] < @BeforeDate
                OR ([Date] = @BeforeDate AND [Id] < @BeforeId)
            )
            AND [OrganizationId] IS NULL
            AND [ActingUserId] = @UserId
        ORDER BY [Date] DESC
    ) [Page]
    ORDER BY [Date] DESC, [Id] DESC
END
GO

CREATE OR ALTER PROCEDURE [dbo].[Event_ReadPageByOrganizationIdServiceAccountId]
    @OrganizationId UNIQUEIDENTIFIER,
    @ServiceAccountId UNIQUEIDENTIFIER,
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
            *
        FROM
            [dbo].[EventView]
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
            AND ([ServiceAccountId] = @ServiceAccountId OR [GrantedServiceAccountId] = @ServiceAccountId)
        ORDER BY [Date] DESC
    ) [Page]
    ORDER BY [Date] DESC, [Id] DESC
END
GO

CREATE OR ALTER PROCEDURE [dbo].[Event_ReadPageByProjectId_V2]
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
GO

CREATE OR ALTER PROCEDURE [dbo].[Event_ReadPageBySecretId_V2]
    @OrganizationId UNIQUEIDENTIFIER,
    @SecretId UNIQUEIDENTIFIER,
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
            AND [SecretId] = @SecretId
        ORDER BY [Date] DESC
    ) [Page]
    ORDER BY [Date] DESC, [Id] DESC
END
GO
