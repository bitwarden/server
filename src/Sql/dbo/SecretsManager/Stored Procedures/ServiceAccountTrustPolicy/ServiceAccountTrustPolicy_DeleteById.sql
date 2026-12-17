CREATE PROCEDURE [dbo].[ServiceAccountTrustPolicy_DeleteById]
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
