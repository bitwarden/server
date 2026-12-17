CREATE PROCEDURE [dbo].[ServiceAccountTrustPolicy_Update]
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
