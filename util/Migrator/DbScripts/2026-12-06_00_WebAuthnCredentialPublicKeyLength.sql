IF EXISTS (
    SELECT
        *
    FROM
        INFORMATION_SCHEMA.COLUMNS
    WHERE
        TABLE_SCHEMA = 'dbo'
        AND TABLE_NAME = 'WebAuthnCredential'
        AND COLUMN_NAME = 'PublicKey'
        AND DATA_TYPE = 'varchar'
        AND CHARACTER_MAXIMUM_LENGTH = 256
)
BEGIN
    ALTER TABLE [dbo].[WebAuthnCredential]
    ALTER COLUMN [PublicKey] VARCHAR(MAX) NOT NULL
END
GO

EXECUTE sp_refreshview N'[dbo].[WebAuthnCredentialView]'
GO

IF OBJECT_ID('[dbo].[WebAuthnCredential_ReadById]') IS NOT NULL
BEGIN
    EXECUTE sp_refreshsqlmodule N'[dbo].[WebAuthnCredential_ReadById]';
END
GO

IF OBJECT_ID('[dbo].[WebAuthnCredential_ReadByIdUserId]') IS NOT NULL
BEGIN
    EXECUTE sp_refreshsqlmodule N'[dbo].[WebAuthnCredential_ReadByIdUserId]';
END
GO

IF OBJECT_ID('[dbo].[WebAuthnCredential_ReadByUserId]') IS NOT NULL
BEGIN
    EXECUTE sp_refreshsqlmodule N'[dbo].[WebAuthnCredential_ReadByUserId]';
END
GO

CREATE OR ALTER PROCEDURE [dbo].[WebAuthnCredential_Create]
    @Id UNIQUEIDENTIFIER OUTPUT,
    @UserId UNIQUEIDENTIFIER,
    @Name NVARCHAR(50),
    @PublicKey VARCHAR(MAX),
    @CredentialId VARCHAR(256),
    @Counter INT,
    @Type VARCHAR(20),
    @AaGuid UNIQUEIDENTIFIER,
    @EncryptedUserKey VARCHAR(MAX),
    @EncryptedPrivateKey VARCHAR(MAX),
    @EncryptedPublicKey VARCHAR(MAX),
    @SupportsPrf BIT,
    @CreationDate DATETIME2(7),
    @RevisionDate DATETIME2(7)
AS
BEGIN
    SET NOCOUNT ON

    INSERT INTO [dbo].[WebAuthnCredential]
    (
        [Id],
        [UserId],
        [Name],
        [PublicKey],
        [CredentialId],
        [Counter],
        [Type],
        [AaGuid],
        [EncryptedUserKey],
        [EncryptedPrivateKey],
        [EncryptedPublicKey],
        [SupportsPrf],
        [CreationDate],
        [RevisionDate]
    )
    VALUES
    (
        @Id,
        @UserId,
        @Name,
        @PublicKey,
        @CredentialId,
        @Counter,
        @Type,
        @AaGuid,
        @EncryptedUserKey,
        @EncryptedPrivateKey,
        @EncryptedPublicKey,
        @SupportsPrf,
        @CreationDate,
        @RevisionDate
    )
END
GO

CREATE OR ALTER PROCEDURE [dbo].[WebAuthnCredential_Update]
    @Id UNIQUEIDENTIFIER,
    @UserId UNIQUEIDENTIFIER,
    @Name NVARCHAR(50),
    @PublicKey VARCHAR(MAX),
    @CredentialId VARCHAR(256),
    @Counter INT,
    @Type VARCHAR(20),
    @AaGuid UNIQUEIDENTIFIER,
    @EncryptedUserKey VARCHAR(MAX),
    @EncryptedPrivateKey VARCHAR(MAX),
    @EncryptedPublicKey VARCHAR(MAX),
    @SupportsPrf BIT,
    @CreationDate DATETIME2(7),
    @RevisionDate DATETIME2(7)
AS
BEGIN
    SET NOCOUNT ON

    UPDATE
        [dbo].[WebAuthnCredential]
    SET
        [UserId] = @UserId,
        [Name] = @Name,
        [PublicKey] = @PublicKey,
        [CredentialId] = @CredentialId,
        [Counter] = @Counter,
        [Type] = @Type,
        [AaGuid] = @AaGuid,
        [EncryptedUserKey] = @EncryptedUserKey,
        [EncryptedPrivateKey] = @EncryptedPrivateKey,
        [EncryptedPublicKey] = @EncryptedPublicKey,
        [SupportsPrf] = @SupportsPrf,
        [CreationDate] = @CreationDate,
        [RevisionDate] = @RevisionDate
    WHERE
        [Id] = @Id
END
GO
