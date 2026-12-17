IF COL_LENGTH('[dbo].[ApiKey]', 'Kind') IS NULL
BEGIN
    ALTER TABLE [dbo].[ApiKey]
        ADD [Kind] TINYINT NOT NULL CONSTRAINT [DF_ApiKey_Kind] DEFAULT 0;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = 'CK_ApiKey_DecryptOnly' AND parent_object_id = OBJECT_ID('[dbo].[ApiKey]')
)
BEGIN
    ALTER TABLE [dbo].[ApiKey]
        ADD CONSTRAINT [CK_ApiKey_DecryptOnly] CHECK (
            [Kind] <> 1
            OR ([ServiceAccountId] IS NOT NULL AND [ClientSecretHash] IS NOT NULL AND [EncryptedPayload] IS NOT NULL));
END
GO

-- Refresh views
IF OBJECT_ID('[dbo].[ApiKeyDetailsView]') IS NOT NULL
BEGIN
    EXECUTE sp_refreshview N'[dbo].[ApiKeyDetailsView]';
END
GO

IF OBJECT_ID('[dbo].[ApiKeyView]') IS NOT NULL
BEGIN
    EXECUTE sp_refreshview N'[dbo].[ApiKeyView]';
END
GO

CREATE OR ALTER PROCEDURE [dbo].[ApiKey_Create]
    @Id UNIQUEIDENTIFIER OUTPUT,
    @ServiceAccountId UNIQUEIDENTIFIER,
    @Name VARCHAR(200),
    @ClientSecretHash VARCHAR(128),
    @Scope NVARCHAR(4000),
    @EncryptedPayload NVARCHAR(4000),
    @Key VARCHAR(MAX),
    @Kind TINYINT = 0,
    @ExpireAt DATETIME2(7),
    @CreationDate DATETIME2(7),
    @RevisionDate DATETIME2(7)
AS
BEGIN
    SET NOCOUNT ON

    INSERT INTO [dbo].[ApiKey]
    (
        [Id],
        [ServiceAccountId],
        [Name],
        [ClientSecretHash],
        [Scope],
        [EncryptedPayload],
        [Key],
        [Kind],
        [ExpireAt],
        [CreationDate],
        [RevisionDate]
    )
    VALUES
    (
        @Id,
        @ServiceAccountId,
        @Name,
        @ClientSecretHash,
        @Scope,
        @EncryptedPayload,
        @Key,
        @Kind,
        @ExpireAt,
        @CreationDate,
        @RevisionDate
    )
END
GO
