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
        AND (@AfterId IS NULL OR [Id] > @AfterId)
    ORDER BY
        [Id]
END
GO
