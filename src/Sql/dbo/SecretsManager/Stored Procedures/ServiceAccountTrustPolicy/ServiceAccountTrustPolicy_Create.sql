CREATE PROCEDURE [dbo].[ServiceAccountTrustPolicy_Create]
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
