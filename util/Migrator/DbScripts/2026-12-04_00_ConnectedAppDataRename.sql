-- Rename the ConnectedApp [Key] column to [Data]. The field holds the opaque, user-key-sealed
-- agent-access payload (not just a key), so "Data" is the accurate name. Pre-release (feature flag off,
-- no production data), so this is a straight rename rather than a dual-column transition.

IF COL_LENGTH('[dbo].[ConnectedApp]', 'Key') IS NOT NULL
    AND COL_LENGTH('[dbo].[ConnectedApp]', 'Data') IS NULL
BEGIN
    EXEC sp_rename '[dbo].[ConnectedApp].[Key]', 'Data', 'COLUMN';
END
GO

-- Refresh the view + read procs so their SELECT * surfaces the renamed column.
EXECUTE sp_refreshview N'[dbo].[ConnectedAppView]'
GO

IF OBJECT_ID('[dbo].[ConnectedApp_ReadById]') IS NOT NULL
BEGIN
    EXECUTE sp_refreshsqlmodule N'[dbo].[ConnectedApp_ReadById]'
END
GO

IF OBJECT_ID('[dbo].[ConnectedApp_ReadByUserId]') IS NOT NULL
BEGIN
    EXECUTE sp_refreshsqlmodule N'[dbo].[ConnectedApp_ReadByUserId]'
END
GO

CREATE OR ALTER PROCEDURE [dbo].[ConnectedApp_Create]
    @Id UNIQUEIDENTIFIER OUTPUT,
    @UserId UNIQUEIDENTIFIER,
    @PartnerClientId NVARCHAR(200),
    @Name NVARCHAR(200),
    @Data VARCHAR(MAX),
    @CreationDate DATETIME2(7),
    @RevisionDate DATETIME2(7),
    @RevokedDate DATETIME2(7) = NULL,
    @Type TINYINT = 1
AS
BEGIN
    SET NOCOUNT ON

    INSERT INTO [dbo].[ConnectedApp]
    (
        [Id],
        [UserId],
        [PartnerClientId],
        [Name],
        [Data],
        [CreationDate],
        [RevisionDate],
        [RevokedDate],
        [Type]
    )
    VALUES
    (
        @Id,
        @UserId,
        @PartnerClientId,
        @Name,
        @Data,
        @CreationDate,
        @RevisionDate,
        @RevokedDate,
        @Type
    )

    EXEC [dbo].[User_BumpAccountRevisionDate] @UserId
END
GO

CREATE OR ALTER PROCEDURE [dbo].[ConnectedApp_Update]
    @Id UNIQUEIDENTIFIER,
    @UserId UNIQUEIDENTIFIER,
    @PartnerClientId NVARCHAR(200),
    @Name NVARCHAR(200),
    @Data VARCHAR(MAX),
    @CreationDate DATETIME2(7),
    @RevisionDate DATETIME2(7),
    @RevokedDate DATETIME2(7) = NULL,
    @Type TINYINT = 1
AS
BEGIN
    SET NOCOUNT ON

    UPDATE
        [dbo].[ConnectedApp]
    SET
        [UserId] = @UserId,
        [PartnerClientId] = @PartnerClientId,
        [Name] = @Name,
        [Data] = @Data,
        [CreationDate] = @CreationDate,
        [RevisionDate] = @RevisionDate,
        [RevokedDate] = @RevokedDate,
        [Type] = @Type
    WHERE
        [Id] = @Id

    EXEC [dbo].[User_BumpAccountRevisionDate] @UserId
END
GO
