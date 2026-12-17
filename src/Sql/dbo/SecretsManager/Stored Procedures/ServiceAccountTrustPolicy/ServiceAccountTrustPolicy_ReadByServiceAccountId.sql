CREATE PROCEDURE [dbo].[ServiceAccountTrustPolicy_ReadByServiceAccountId]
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
