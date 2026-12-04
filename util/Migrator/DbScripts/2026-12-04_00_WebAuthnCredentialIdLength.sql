-- WebAuthn Level 3 allows credential IDs of up to 1023 bytes. CredentialId is stored
-- base64url-encoded without padding, which needs up to 1364 characters.
IF EXISTS (
    SELECT *
    FROM INFORMATION_SCHEMA.COLUMNS
    WHERE COLUMN_NAME = 'CredentialId' AND
        DATA_TYPE = 'varchar' AND
        TABLE_NAME = 'WebAuthnCredential' AND
        CHARACTER_MAXIMUM_LENGTH = 256)
BEGIN
    ALTER TABLE [dbo].[WebAuthnCredential]
    ALTER COLUMN [CredentialId] VARCHAR (1364) NOT NULL
END
GO

-- Refresh the view so its metadata picks up the new column length
EXEC sp_refreshview N'[dbo].[WebAuthnCredentialView]';
GO

-- Update WebAuthnCredential_Create to use VARCHAR(1364) for CredentialId
CREATE OR ALTER PROCEDURE [dbo].[WebAuthnCredential_Create]
    @Id UNIQUEIDENTIFIER OUTPUT,
    @UserId UNIQUEIDENTIFIER,
    @Name NVARCHAR(50),
    @PublicKey VARCHAR (256),
    @CredentialId VARCHAR(1364),
    @Counter INT,
    @Type VARCHAR(20),
    @AaGuid UNIQUEIDENTIFIER,
    @EncryptedUserKey VARCHAR (MAX),
    @EncryptedPrivateKey VARCHAR (MAX),
    @EncryptedPublicKey VARCHAR (MAX),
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

-- Update WebAuthnCredential_Update to use VARCHAR(1364) for CredentialId
CREATE OR ALTER PROCEDURE [dbo].[WebAuthnCredential_Update]
    @Id UNIQUEIDENTIFIER,
    @UserId UNIQUEIDENTIFIER,
    @Name NVARCHAR(50),
    @PublicKey VARCHAR (256),
    @CredentialId VARCHAR(1364),
    @Counter INT,
    @Type VARCHAR(20),
    @AaGuid UNIQUEIDENTIFIER,
    @EncryptedUserKey VARCHAR (MAX),
    @EncryptedPrivateKey VARCHAR (MAX),
    @EncryptedPublicKey VARCHAR (MAX),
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
