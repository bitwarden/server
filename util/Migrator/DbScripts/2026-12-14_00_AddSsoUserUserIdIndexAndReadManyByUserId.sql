IF NOT EXISTS (
    SELECT
        *
    FROM
        sys.indexes
    WHERE
        name = 'IX_SsoUser_UserId'
        AND object_id = OBJECT_ID('[dbo].[SsoUser]')
)
BEGIN
    CREATE NONCLUSTERED INDEX [IX_SsoUser_UserId]
        ON [dbo].[SsoUser]([UserId] ASC);
END
GO

CREATE OR ALTER PROCEDURE [dbo].[SsoUser_ReadManyByUserId]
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
GO
