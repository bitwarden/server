CREATE PROCEDURE [dbo].[ServiceAccountTrustPolicy_ReadById]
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
