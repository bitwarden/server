CREATE PROCEDURE [dbo].[Organization_DeleteById]
    @Id UNIQUEIDENTIFIER,
    @OrganizationDeleteTasks NVARCHAR(MAX) = NULL
WITH RECOMPILE
AS
BEGIN
    SET NOCOUNT ON

    EXEC [dbo].[User_BumpAccountRevisionDateByOrganizationId] @Id

    DECLARE @BatchSize INT = 100
    WHILE @BatchSize > 0
    BEGIN
        BEGIN TRANSACTION Organization_DeleteById_Ciphers

        DELETE TOP(@BatchSize)
        FROM
            [dbo].[Cipher]
        WHERE
            [UserId] IS NULL
            AND [OrganizationId] = @Id

        SET @BatchSize = @@ROWCOUNT

        COMMIT TRANSACTION Organization_DeleteById_Ciphers
    END

    BEGIN TRANSACTION Organization_DeleteById

    DELETE
    FROM
        [dbo].[AuthRequest]
    WHERE
        [OrganizationId] = @Id

    DELETE
    FROM
        [dbo].[SsoUser]
    WHERE
        [OrganizationId] = @Id

    DELETE
    FROM
        [dbo].[SsoConfig]
    WHERE
        [OrganizationId] = @Id

    DELETE CU
    FROM
        [dbo].[CollectionUser] CU
    INNER JOIN
        [dbo].[OrganizationUser] OU ON [CU].[OrganizationUserId] = [OU].[Id]
    WHERE
        [OU].[OrganizationId] = @Id

    DELETE AP
    FROM
        [dbo].[AccessPolicy] AP
    INNER JOIN
        [dbo].[OrganizationUser] OU ON [AP].[OrganizationUserId] = [OU].[Id]
    WHERE
        [OU].[OrganizationId] = @Id

    DELETE GU
    FROM
        [dbo].[GroupUser] GU
    INNER JOIN
        [dbo].[OrganizationUser] OU ON [GU].[OrganizationUserId] = [OU].[Id]
    WHERE
        [OU].[OrganizationId] = @Id

    DELETE
    FROM
        [dbo].[OrganizationUser]
    WHERE
        [OrganizationId] = @Id

    DELETE
    FROM
         [dbo].[ProviderOrganization]
    WHERE
        [OrganizationId] = @Id

    EXEC [dbo].[OrganizationApiKey_OrganizationDeleted] @Id
    EXEC [dbo].[OrganizationConnection_OrganizationDeleted] @Id
    EXEC [dbo].[OrganizationSponsorship_OrganizationDeleted] @Id
    EXEC [dbo].[OrganizationDomain_OrganizationDeleted] @Id
    EXEC [dbo].[OrganizationIntegration_OrganizationDeleted] @Id

    DELETE
    FROM
        [dbo].[Project]
    WHERE
        [OrganizationId] = @Id

    DELETE
    FROM
        [dbo].[Secret]
    WHERE
        [OrganizationId] = @Id

    DELETE AK
    FROM
        [dbo].[ApiKey] AK
    INNER JOIN
        [dbo].[ServiceAccount] SA ON [AK].[ServiceAccountId] = [SA].[Id]
    WHERE
        [SA].[OrganizationId] = @Id

    DELETE AP
    FROM
        [dbo].[AccessPolicy] AP
    INNER JOIN
        [dbo].[ServiceAccount] SA ON [AP].[GrantedServiceAccountId] = [SA].[Id]
    WHERE
        [SA].[OrganizationId] = @Id

    DELETE
    FROM
        [dbo].[ServiceAccount]
    WHERE
        [OrganizationId] = @Id

    -- Delete Notification Status
    DELETE
        NS
    FROM
        [dbo].[NotificationStatus] NS
    INNER JOIN
        [dbo].[Notification] N ON N.[Id] = NS.[NotificationId]
    WHERE
        N.[OrganizationId] = @Id

    -- Delete Notification
    DELETE
    FROM
        [dbo].[Notification]
    WHERE
        [OrganizationId] = @Id

    -- Delete Organization Application
    DELETE
    FROM
        [dbo].[OrganizationApplication]
    WHERE
        [OrganizationId] = @Id

    -- Delete Organization Report
    DELETE
    FROM
        [dbo].[OrganizationReport]
    WHERE
        [OrganizationId] = @Id

    -- Delete Organization Owned Sends
    DELETE
    FROM
        [dbo].[Send]
    WHERE
        [OrganizationId] = @Id

    -- Delete Organization Partnership Reconciliation Exports
    DELETE
        OPRE
    FROM
        [dbo].[OrganizationPartnershipReconciliationExport] OPRE
    INNER JOIN
        [dbo].[OrganizationPartnership] OP ON OP.[Id] = OPRE.[OrganizationPartnershipId]
    WHERE
        OP.[OrganizationId] = @Id

    -- Delete Organization Partnership Entitlements
    DELETE
        OPE
    FROM
        [dbo].[OrganizationPartnershipEntitlement] OPE
    INNER JOIN
        [dbo].[OrganizationPartnership] OP ON OP.[Id] = OPE.[OrganizationPartnershipId]
    WHERE
        OP.[OrganizationId] = @Id

    -- Delete Organization Partnership
    DELETE
    FROM
        [dbo].[OrganizationPartnership]
    WHERE
        [OrganizationId] = @Id

    -- Atomically enqueue one or more OrganizationDeleteTasks (e.g. for purging Table
    -- Storage event logs) so downstream cleanup is durably recorded with the deletion.
    -- Tasks are passed as a JSON array of { Id, TaskType, CreationDate } objects, letting
    -- any number of teams enqueue their own cleanup type in the same transaction as the delete.
    IF @OrganizationDeleteTasks IS NOT NULL
    BEGIN
        -- [TaskType] and [CreationDate] are read straight from OPENJSON without the ISNULL
        -- fallbacks that bulk JSON procedures normally need. That guidance covers adding a
        -- NOT NULL column to an existing table, where an older server omits the new field and
        -- OPENJSON yields NULL. Here the parameter, the JSON contract, and the table all ship
        -- together: an older server sends no JSON at all, so the guard above skips the insert.
        -- An explicit NULL [TaskType] should fail rather than silently enqueue task type 0.
        INSERT INTO [dbo].[OrganizationDeleteTask]
        (
            [Id],
            [OrganizationId],
            [TaskType],
            [CreationDate],
            [RevisionDate]
        )
        SELECT
            [Id],
            @Id,
            [TaskType],
            [CreationDate],
            [CreationDate]
        FROM
            OPENJSON(@OrganizationDeleteTasks)
            WITH (
                [Id]           UNIQUEIDENTIFIER '$.Id',
                [TaskType]     TINYINT          '$.TaskType',
                [CreationDate] DATETIME2(7)     '$.CreationDate'
            )
    END

    DECLARE @AccessConnectorApiKeyIds TABLE ([Id] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY)

    INSERT INTO @AccessConnectorApiKeyIds
    SELECT
        [ApiKeyId]
    FROM
        [dbo].[PamAccessConnector]
    WHERE
        [OrganizationId] = @Id

    DELETE
    FROM
        [dbo].[Organization]
    WHERE
        [Id] = @Id

    DELETE AK
    FROM
        [dbo].[ApiKey] AK
    INNER JOIN
        @AccessConnectorApiKeyIds I ON I.[Id] = AK.[Id]

    COMMIT TRANSACTION Organization_DeleteById
END
