CREATE TABLE [dbo].[OrganizationUser] (
    [Id]                            UNIQUEIDENTIFIER    NOT NULL,
    [OrganizationId]                UNIQUEIDENTIFIER    NOT NULL,
    [UserId]                        UNIQUEIDENTIFIER    NULL,
    [Email]                         NVARCHAR (256)      NULL,
    [Key]                           VARCHAR (MAX)       NULL,
    [ResetPasswordKey]              VARCHAR (MAX)       NULL,
    [Status]                        SMALLINT            NOT NULL,
    [Type]                          TINYINT             NOT NULL,
    [ExternalId]                    NVARCHAR (300)      NULL,
    [CreationDate]                  DATETIME2 (7)       NOT NULL,
    [RevisionDate]                  DATETIME2 (7)       NOT NULL,
    [Permissions]                   NVARCHAR (MAX)      NULL,
    [AccessSecretsManager]          BIT                 NOT NULL CONSTRAINT [DF_OrganizationUser_SecretsManager] DEFAULT (0),
    [RevocationReason]              TINYINT             NULL,
    [StatusNew]                     SMALLINT            NULL,
    [AccessPam]                     BIT                 NOT NULL CONSTRAINT [DF_OrganizationUser_Pam] DEFAULT (0),
    [V2UpgradeToken]                VARCHAR (MAX)       NULL,
    [InviteReminderDueDate]         DATETIME2(7)        NULL,
    [InviteRemindersSentCount]      TINYINT             NULL,
    [ExternalName]                  NVARCHAR (300)      NULL,
    [ResetPasswordKeyContainedKeyId] VARCHAR (32)       NULL,
    CONSTRAINT [PK_OrganizationUser] PRIMARY KEY CLUSTERED ([Id] ASC),
    CONSTRAINT [FK_OrganizationUser_Organization] FOREIGN KEY ([OrganizationId]) REFERENCES [dbo].[Organization] ([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_OrganizationUser_User] FOREIGN KEY ([UserId]) REFERENCES [dbo].[User] ([Id])
);

GO
CREATE NONCLUSTERED INDEX [IX_OrganizationUser_UserIdOrganizationIdStatusV2]
    ON [dbo].[OrganizationUser]([UserId] ASC, [OrganizationId] ASC, [Status] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_OrganizationUser_OrganizationId]
    ON [dbo].[OrganizationUser]([OrganizationId] ASC);
GO

CREATE NONCLUSTERED INDEX  IX_OrganizationUser_EmailOrganizationIdStatus
    ON OrganizationUser (Email ASC, OrganizationId ASC, [Status] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_OrganizationUser_OrganizationId_UserId]
    ON [dbo].[OrganizationUser] ([OrganizationId], [UserId])
    INCLUDE ([Email], [Status], [Type], [ExternalId], [CreationDate],
        [RevisionDate], [Permissions], [ResetPasswordKey], [AccessSecretsManager]);
GO

CREATE NONCLUSTERED INDEX [IX_OrganizationUser_UserId_Status_Filtered]
    ON [dbo].[OrganizationUser] ([UserId])
    INCLUDE ([Id], [OrganizationId])
    WHERE [Status] = 2; -- Confirmed

GO

CREATE NONCLUSTERED INDEX [IX_OrganizationUser_InviteReminders_Filtered]
    ON [dbo].[OrganizationUser]([InviteReminderDueDate] ASC)
    INCLUDE ([OrganizationId], [Email], [InviteRemindersSentCount])
    WHERE [Status] = 0 -- 0 = Invited
        AND [InviteReminderDueDate] IS NOT NULL;

GO
