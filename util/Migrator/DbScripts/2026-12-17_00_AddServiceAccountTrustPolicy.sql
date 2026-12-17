IF OBJECT_ID('[dbo].[ServiceAccountTrustPolicy]') IS NULL
BEGIN
    CREATE TABLE [dbo].[ServiceAccountTrustPolicy] (
        [Id]               UNIQUEIDENTIFIER NOT NULL,
        [ServiceAccountId] UNIQUEIDENTIFIER NOT NULL,
        [OrganizationId]   UNIQUEIDENTIFIER NOT NULL,
        [Name]             NVARCHAR (MAX)   NOT NULL,
        [IssuerUrl]        NVARCHAR (2000)  NOT NULL,
        [Template]         NVARCHAR (100)   NOT NULL,
        [ConditionsJson]   NVARCHAR (MAX)   NOT NULL,
        [CreationDate]     DATETIME2 (7)    NOT NULL,
        [RevisionDate]     DATETIME2 (7)    NOT NULL,
        CONSTRAINT [PK_ServiceAccountTrustPolicy] PRIMARY KEY CLUSTERED ([Id] ASC),
        CONSTRAINT [FK_ServiceAccountTrustPolicy_ServiceAccount] FOREIGN KEY ([ServiceAccountId]) REFERENCES [dbo].[ServiceAccount] ([Id]) ON DELETE CASCADE
    );
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_ServiceAccountTrustPolicy_ServiceAccountId'
      AND object_id = OBJECT_ID('[dbo].[ServiceAccountTrustPolicy]')
)
BEGIN
    CREATE NONCLUSTERED INDEX [IX_ServiceAccountTrustPolicy_ServiceAccountId]
        ON [dbo].[ServiceAccountTrustPolicy]([ServiceAccountId] ASC);
END
GO

CREATE OR ALTER VIEW [dbo].[ServiceAccountTrustPolicyView]
AS
SELECT
    *
FROM
    [dbo].[ServiceAccountTrustPolicy]
GO

CREATE OR ALTER PROCEDURE [dbo].[ServiceAccountTrustPolicy_Create]
    @Id UNIQUEIDENTIFIER OUTPUT,
    @ServiceAccountId UNIQUEIDENTIFIER,
    @OrganizationId UNIQUEIDENTIFIER,
    @Name NVARCHAR(MAX),
    @IssuerUrl NVARCHAR(2000),
    @Template NVARCHAR(100),
    @ConditionsJson NVARCHAR(MAX),
    @CreationDate DATETIME2(7),
    @RevisionDate DATETIME2(7)
AS
BEGIN
    SET NOCOUNT ON

    INSERT INTO [dbo].[ServiceAccountTrustPolicy]
    (
        [Id],
        [ServiceAccountId],
        [OrganizationId],
        [Name],
        [IssuerUrl],
        [Template],
        [ConditionsJson],
        [CreationDate],
        [RevisionDate]
    )
    VALUES
    (
        @Id,
        @ServiceAccountId,
        @OrganizationId,
        @Name,
        @IssuerUrl,
        @Template,
        @ConditionsJson,
        @CreationDate,
        @RevisionDate
    )
END

GO

CREATE OR ALTER PROCEDURE [dbo].[ServiceAccountTrustPolicy_Update]
    @Id UNIQUEIDENTIFIER,
    @ServiceAccountId UNIQUEIDENTIFIER,
    @OrganizationId UNIQUEIDENTIFIER,
    @Name NVARCHAR(MAX),
    @IssuerUrl NVARCHAR(2000),
    @Template NVARCHAR(100),
    @ConditionsJson NVARCHAR(MAX),
    @CreationDate DATETIME2(7),
    @RevisionDate DATETIME2(7)
AS
BEGIN
    SET NOCOUNT ON

    UPDATE
        [dbo].[ServiceAccountTrustPolicy]
    SET
        [ServiceAccountId] = @ServiceAccountId,
        [OrganizationId] = @OrganizationId,
        [Name] = @Name,
        [IssuerUrl] = @IssuerUrl,
        [Template] = @Template,
        [ConditionsJson] = @ConditionsJson,
        [CreationDate] = @CreationDate,
        [RevisionDate] = @RevisionDate
    WHERE
        [Id] = @Id
END

GO

CREATE OR ALTER PROCEDURE [dbo].[ServiceAccountTrustPolicy_DeleteById]
    @Id UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON

    DELETE
    FROM
        [dbo].[ServiceAccountTrustPolicy]
    WHERE
        [Id] = @Id
END

GO

CREATE OR ALTER PROCEDURE [dbo].[ServiceAccountTrustPolicy_ReadById]
    @Id UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON

    SELECT
        *
    FROM
        [dbo].[ServiceAccountTrustPolicyView]
    WHERE
        [Id] = @Id
END

GO

CREATE OR ALTER PROCEDURE [dbo].[ServiceAccountTrustPolicy_ReadByServiceAccountId]
    @ServiceAccountId UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON

    SELECT
        *
    FROM
        [dbo].[ServiceAccountTrustPolicyView]
    WHERE
        [ServiceAccountId] = @ServiceAccountId
END

GO

CREATE OR ALTER PROCEDURE [dbo].[ServiceAccountTrustPolicy_CountByServiceAccountId]
    @ServiceAccountId UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON

    SELECT
        COUNT(1)
    FROM
        [dbo].[ServiceAccountTrustPolicy]
    WHERE
        [ServiceAccountId] = @ServiceAccountId
END

GO
