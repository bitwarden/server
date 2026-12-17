CREATE PROCEDURE [dbo].[ServiceAccountTrustPolicy_CountByServiceAccountId]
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
