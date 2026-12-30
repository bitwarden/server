-- Adds Details to Event so an event can carry the values it describes, such as the old and new
-- seat count, as a language-neutral string that clients localize when rendering the log.
IF COL_LENGTH('[dbo].[Event]', 'Details') IS NULL
BEGIN
    ALTER TABLE [dbo].[Event]
        ADD [Details] VARCHAR(256) NULL;
END
GO

-- Refresh the view so SELECT * surfaces the new column.
EXECUTE sp_refreshview N'[dbo].[EventView]';
GO

CREATE OR ALTER PROCEDURE [dbo].[Event_Create]
    @Id UNIQUEIDENTIFIER OUTPUT,
    @Type INT,
    @UserId UNIQUEIDENTIFIER,
    @OrganizationId UNIQUEIDENTIFIER,
    @InstallationId UNIQUEIDENTIFIER,
    @ProviderId UNIQUEIDENTIFIER,
    @CipherId UNIQUEIDENTIFIER,
    @CollectionId UNIQUEIDENTIFIER,
    @PolicyId UNIQUEIDENTIFIER,
    @GroupId UNIQUEIDENTIFIER,
    @OrganizationUserId UNIQUEIDENTIFIER,
    @ProviderUserId UNIQUEIDENTIFIER,
    @ProviderOrganizationId UNIQUEIDENTIFIER = null,
    @ActingUserId UNIQUEIDENTIFIER,
    @DeviceType SMALLINT,
    @IpAddress VARCHAR(50),
    @Date DATETIME2(7),
    @SystemUser TINYINT = null,
    @DomainName VARCHAR(256),
    @SecretId UNIQUEIDENTIFIER = null,
    @ServiceAccountId UNIQUEIDENTIFIER = null,
    @ProjectId UNIQUEIDENTIFIER = null,
    @GrantedServiceAccountId UNIQUEIDENTIFIER = null,
    @SendId UNIQUEIDENTIFIER = null,
    @AccessRequestId UNIQUEIDENTIFIER = null,
    @AccessLeaseId UNIQUEIDENTIFIER = null,
    @Details VARCHAR(256) = null
AS
BEGIN
    SET NOCOUNT ON

    INSERT INTO [dbo].[Event]
    (
        [Id],
        [Type],
        [UserId],
        [OrganizationId],
        [InstallationId],
        [ProviderId],
        [CipherId],
        [CollectionId],
        [PolicyId],
        [GroupId],
        [OrganizationUserId],
        [ProviderUserId],
        [ProviderOrganizationId],
        [ActingUserId],
        [DeviceType],
        [IpAddress],
        [Date],
        [SystemUser],
        [DomainName],
        [SecretId],
        [ServiceAccountId],
        [ProjectId],
        [GrantedServiceAccountId],
        [SendId],
        [AccessRequestId],
        [AccessLeaseId],
        [Details]
    )
    VALUES
    (
        @Id,
        @Type,
        @UserId,
        @OrganizationId,
        @InstallationId,
        @ProviderId,
        @CipherId,
        @CollectionId,
        @PolicyId,
        @GroupId,
        @OrganizationUserId,
        @ProviderUserId,
        @ProviderOrganizationId,
        @ActingUserId,
        @DeviceType,
        @IpAddress,
        @Date,
        @SystemUser,
        @DomainName,
        @SecretId,
        @ServiceAccountId,
        @ProjectId,
        @GrantedServiceAccountId,
        @SendId,
        @AccessRequestId,
        @AccessLeaseId,
        @Details
    )
END
GO
