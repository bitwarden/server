-- Write ResetPasswordKeyContainedKeyId when the account recovery key changes in a V2 upgrade or a key rotation
CREATE OR ALTER PROCEDURE [dbo].[OrganizationUser_UpdateManyV2UpgradedAccountRecoveryKeys]
    @OrganizationId UNIQUEIDENTIFIER,
    @ExcludedType TINYINT,
    @OrganizationUserJson NVARCHAR(MAX),
    @RevisionDate DATETIME2(7)
AS
BEGIN
    SET NOCOUNT ON

    DECLARE @OrganizationUserInput AS TABLE (
        [Id] UNIQUEIDENTIFIER PRIMARY KEY,
        [UserKeyId] VARCHAR(32),
        [AccountRecoveryKey] VARCHAR(MAX),
        [AccountRecoveryKeyContainedKeyId] VARCHAR(32)
    )

    DECLARE @Updated AS TABLE (
        [OrganizationUserId] UNIQUEIDENTIFIER PRIMARY KEY,
        [UserId] UNIQUEIDENTIFIER
    )

    DECLARE @UpdatedUserIds [dbo].[GuidIdArray]

    INSERT INTO @OrganizationUserInput
    SELECT
        [Id],
        [UserKeyId],
        [AccountRecoveryKey],
        [AccountRecoveryKeyContainedKeyId]
    FROM OPENJSON(@OrganizationUserJson)
    WITH (
        [Id] UNIQUEIDENTIFIER '$.OrganizationUserId',
        [UserKeyId] VARCHAR(32) '$.UserKeyId',
        [AccountRecoveryKey] VARCHAR(MAX) '$.AccountRecoveryKey',
        [AccountRecoveryKeyContainedKeyId] VARCHAR(32) '$.AccountRecoveryKeyContainedKeyId'
    )

    -- The key id and the enrollment are checked in the statement, so a rotation or a withdrawal cannot slip in
    -- between the check and the write. A row that no longer matches is skipped. A NULL key unenrolls the member.
    UPDATE
        [dbo].[OrganizationUser]
    SET
        [ResetPasswordKey] = OUI.[AccountRecoveryKey],
        [ResetPasswordKeyContainedKeyId] = OUI.[AccountRecoveryKeyContainedKeyId],
        [V2UpgradeToken] = NULL,
        [RevisionDate] = @RevisionDate
    OUTPUT
        INSERTED.[Id],
        INSERTED.[UserId]
    INTO @Updated
    FROM
        [dbo].[OrganizationUser] OU
    INNER JOIN
        @OrganizationUserInput OUI ON OU.[Id] = OUI.[Id]
    INNER JOIN
        [dbo].[User] U ON U.[Id] = OU.[UserId] AND U.[UserKeyId] = OUI.[UserKeyId]
    WHERE
        OU.[OrganizationId] = @OrganizationId
        AND OU.[V2UpgradeToken] IS NOT NULL
        AND OU.[ResetPasswordKey] IS NOT NULL
        AND (@ExcludedType IS NULL OR OU.[Type] <> @ExcludedType)

    -- Bump the account revision date of the members whose row was updated.
    INSERT INTO @UpdatedUserIds ([Id])
    SELECT [UserId] FROM @Updated

    EXEC [dbo].[User_BumpManyAccountRevisionDates] @UpdatedUserIds

    SELECT [OrganizationUserId] FROM @Updated
END
GO

CREATE OR ALTER PROCEDURE [dbo].[OrganizationUser_UpdateDataForKeyRotation]
    @UserId UNIQUEIDENTIFIER,
    @OrganizationUserJson NVARCHAR(MAX)
AS
BEGIN
    SET NOCOUNT ON

    -- Parse the JSON string and insert into a temporary table
    DECLARE @OrganizationUserInput AS TABLE (
        [Id] UNIQUEIDENTIFIER,
        [ResetPasswordKey] VARCHAR(MAX),
        [ResetPasswordKeyContainedKeyId] VARCHAR(32),
        [V2UpgradeToken] VARCHAR(MAX)
    )

    INSERT INTO @OrganizationUserInput
    SELECT
        [Id],
        [ResetPasswordKey],
        [ResetPasswordKeyContainedKeyId],
        [V2UpgradeToken]
    FROM OPENJSON(@OrganizationUserJson)
    WITH (
        [Id] UNIQUEIDENTIFIER '$.Id',
        [ResetPasswordKey] VARCHAR(MAX) '$.ResetPasswordKey',
        [ResetPasswordKeyContainedKeyId] VARCHAR(32) '$.ResetPasswordKeyContainedKeyId',
        [V2UpgradeToken] VARCHAR(MAX) '$.V2UpgradeToken'
    )

    -- Perform the update
    UPDATE
        [dbo].[OrganizationUser]
    SET
        [ResetPasswordKey] = OUI.[ResetPasswordKey],
        [ResetPasswordKeyContainedKeyId] = OUI.[ResetPasswordKeyContainedKeyId],
        [V2UpgradeToken] = OUI.[V2UpgradeToken]
    FROM
        [dbo].[OrganizationUser] OU
    INNER JOIN
        @OrganizationUserInput OUI ON OU.Id = OUI.Id
    WHERE
        OU.[UserId] = @UserId

END
GO
