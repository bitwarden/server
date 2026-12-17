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

GO
CREATE NONCLUSTERED INDEX [IX_ServiceAccountTrustPolicy_ServiceAccountId]
    ON [dbo].[ServiceAccountTrustPolicy]([ServiceAccountId] ASC);
