CREATE PROCEDURE [dbo].[SsoUser_ReadManyByUserId]
    @UserId UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON

    SELECT
        *
    FROM
        [dbo].[SsoUserView]
    WHERE
        [UserId] = @UserId
END
