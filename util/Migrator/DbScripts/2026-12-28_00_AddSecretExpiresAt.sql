IF COL_LENGTH('[dbo].[Secret]', 'ExpiresAt') IS NULL
BEGIN
    ALTER TABLE [dbo].[Secret]
        ADD [ExpiresAt] DATETIME2(7) NULL;
END
GO
