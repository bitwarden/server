CREATE OR ALTER PROCEDURE [dbo].[Send_ReadItemSendsPage]
    @AfterId UNIQUEIDENTIFIER = NULL,
    @Take INT
AS
BEGIN
    SET NOCOUNT ON

    -- Keyset page of item-type Sends (Type 2 = SendType.Item) that have an owner. The cipher is read from Data by the caller.
    -- Ordered by Id so callers can resume from the last Id returned.
    SELECT TOP (@Take)
        *
    FROM
        [dbo].[SendView]
    WHERE
        [Type] = 2
        AND [UserId] IS NOT NULL
        AND [Id] > ISNULL(@AfterId, '00000000-0000-0000-0000-000000000000')
    ORDER BY
        [Id]
END
GO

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
