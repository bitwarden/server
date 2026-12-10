CREATE OR ALTER PROCEDURE [dbo].[AccessRule_ReadCollectionGatesByCipherId]
    @OrganizationId UNIQUEIDENTIFIER,
    @CipherId UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON

    SELECT
        CC.[CollectionId],
        CAST(CASE WHEN C.[OrganizationId] = @OrganizationId AND AR.[Enabled] = 1 THEN 1 ELSE 0 END AS BIT) AS [HasEnabledAccessRule]
    FROM
        [dbo].[CollectionCipher] CC
    INNER JOIN
        [dbo].[Collection] C ON C.[Id] = CC.[CollectionId]
    LEFT JOIN
        [dbo].[AccessRule] AR ON AR.[Id] = C.[AccessRuleId] AND AR.[OrganizationId] = @OrganizationId
    WHERE
        CC.[CipherId] = @CipherId
END
GO
