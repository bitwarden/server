CREATE OR ALTER PROCEDURE [dbo].[Send_ReadItemSendsByUserIds]
    @UserIds [dbo].[GuidIdArray] READONLY
AS
BEGIN
    SET NOCOUNT ON

    -- Item-type Sends (Type 2 = SendType.Item) owned by any of the given users.
    -- IN rather than JOIN so duplicate user IDs in the TVP cannot duplicate rows.
    SELECT
        *
    FROM
        [dbo].[SendView]
    WHERE
        [Type] = 2
        AND [UserId] IN (SELECT [Id] FROM @UserIds)
END
GO
