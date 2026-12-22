CREATE OR ALTER VIEW [dbo].[UserProviderAccessView]
AS
SELECT DISTINCT
    PU.[UserId],
    PO.[OrganizationId]
FROM
    [dbo].[ProviderUserView] PU
INNER JOIN
    [dbo].[ProviderOrganizationView] PO ON PO.[ProviderId] = PU.[ProviderId]
WHERE
    PU.[Status] = 2 -- Confirmed
GO

CREATE OR ALTER PROCEDURE [dbo].[PolicyDetails_ReadByUserIdsPolicyType]
    @UserIds AS [dbo].[GuidIdArray] READONLY,
    @PolicyType AS TINYINT
AS
BEGIN
    SET NOCOUNT ON;

    WITH AcceptedUsers AS (
        -- Branch 1: Accepted users linked by UserId
        SELECT
            OU.[Id]          AS OrganizationUserId,
            P.[OrganizationId],
            P.[Type]         AS PolicyType,
            P.[Data]         AS PolicyData,
            OU.[Type]        AS OrganizationUserType,
            OU.[Status]      AS OrganizationUserStatus,
            OU.[Permissions] AS OrganizationUserPermissionsData,
            OU.[UserId]      AS UserId
        FROM [dbo].[PolicyView] P
                 INNER JOIN [dbo].[OrganizationUserView] OU ON P.[OrganizationId] = OU.[OrganizationId]
                 INNER JOIN [dbo].[OrganizationView] O ON P.[OrganizationId] = O.[Id]
                 INNER JOIN @UserIds UI ON OU.[UserId] = UI.Id -- Direct join with TVP
        WHERE
            P.Enabled = 1
          AND O.Enabled = 1
          AND O.UsePolicies = 1
          AND OU.[Status] IN (-1, 1, 2) -- Non-invited users
          AND P.[Type] = @PolicyType
    ),
         InvitedUsers AS (
             -- Branch 2: Invited users matched by email
             SELECT
                 OU.[Id]          AS OrganizationUserId,
                 P.[OrganizationId],
                 P.[Type]         AS PolicyType,
                 P.[Data]         AS PolicyData,
                 OU.[Type]        AS OrganizationUserType,
                 OU.[Status]      AS OrganizationUserStatus,
                 OU.[Permissions] AS OrganizationUserPermissionsData,
                 U.[Id]           AS UserId
             FROM [dbo].[PolicyView] P
                      INNER JOIN [dbo].[OrganizationUserView] OU ON P.[OrganizationId] = OU.[OrganizationId]
                      INNER JOIN [dbo].[OrganizationView] O ON P.[OrganizationId] = O.[Id]
                      INNER JOIN [dbo].[UserView] U ON U.[Email] = OU.[Email] -- Join on email
                      INNER JOIN @UserIds UI ON U.[Id] = UI.Id -- Join with TVP
             WHERE
                 P.Enabled = 1
               AND O.Enabled = 1
               AND O.UsePolicies = 1
               AND OU.[Status] = 0 -- Invited users only
               AND P.[Type] = @PolicyType
         ),
         AllUsers AS (
             -- Combine both user sets
             SELECT * FROM AcceptedUsers
             UNION
             SELECT * FROM InvitedUsers
         ),
         ProviderLookup AS (
             -- Pre-calculate provider relationships for all relevant user/org combinations
             SELECT DISTINCT
                 PU.[UserId],
                 PO.[OrganizationId]
             FROM [dbo].[ProviderUserView] PU
                      INNER JOIN [dbo].[ProviderOrganizationView] PO ON PO.[ProviderId] = PU.[ProviderId]
                      INNER JOIN AllUsers AU ON PU.[UserId] = AU.UserId AND PO.[OrganizationId] = AU.OrganizationId
             WHERE PU.[Status] = 2 -- Confirmed
         )
    -- Final result with efficient IsProvider lookup
    SELECT
        AU.OrganizationUserId,
        AU.OrganizationId,
        AU.PolicyType,
        AU.PolicyData,
        AU.OrganizationUserType,
        AU.OrganizationUserStatus,
        AU.OrganizationUserPermissionsData,
        AU.UserId,
        IIF(PL.UserId IS NOT NULL, 1, 0) AS IsProvider
    FROM AllUsers AU
             LEFT JOIN ProviderLookup PL
                       ON AU.UserId = PL.UserId
                           AND AU.OrganizationId = PL.OrganizationId
END
GO

CREATE OR ALTER PROCEDURE [dbo].[PolicyDetails_ReadByOrganizationId]
    @OrganizationId UNIQUEIDENTIFIER,
    @PolicyType  TINYINT
AS
BEGIN
    SET NOCOUNT ON;

    -- Get users in the given organization (@OrganizationId) by matching either on UserId or Email.
    ;WITH GivenOrgUsers AS (
        SELECT
            OU.[UserId],
            U.[Email]
         FROM [dbo].[OrganizationUserView] OU
            INNER JOIN [dbo].[UserView] U ON U.[Id] = OU.[UserId]
         WHERE OU.[OrganizationId] = @OrganizationId

         UNION ALL

        SELECT
            U.[Id] AS [UserId],
            U.[Email]
        FROM [dbo].[OrganizationUserView] OU
            INNER JOIN [dbo].[UserView] U ON U.[Email] = OU.[Email]
        WHERE OU.[OrganizationId] = @OrganizationId
    ),

    -- Retrieve all organization users that match on either UserId or Email from GivenOrgUsers.
    AllOrgUsers AS (
        SELECT
            OU.[Id] AS [OrganizationUserId],
            OU.[UserId],
            OU.[OrganizationId],
            AU.[Email],
            OU.[Type] AS [OrganizationUserType],
            OU.[Status] AS [OrganizationUserStatus],
            OU.[Permissions] AS [OrganizationUserPermissionsData]
        FROM [dbo].[OrganizationUserView] OU
            INNER JOIN GivenOrgUsers AU ON AU.[UserId] = OU.[UserId]
        UNION ALL
        SELECT
            OU.[Id] AS [OrganizationUserId],
            AU.[UserId],
            OU.[OrganizationId],
            AU.[Email],
            OU.[Type] AS [OrganizationUserType],
            OU.[Status] AS [OrganizationUserStatus],
            OU.[Permissions] AS [OrganizationUserPermissionsData]
        FROM [dbo].[OrganizationUserView] OU
            INNER JOIN GivenOrgUsers AU ON AU.[Email] = OU.[Email]
    )

    -- Return policy details for each matching organization user.
    SELECT
        OU.[OrganizationUserId],
        OU.[UserId],
        P.[OrganizationId],
        P.[Type] AS [PolicyType],
            P.[Data] AS [PolicyData],
            OU.[OrganizationUserType],
            OU.[OrganizationUserStatus],
            OU.[OrganizationUserPermissionsData],
            -- Check if user is a provider for the organization
            CASE
                WHEN EXISTS (
                    SELECT 1
                    FROM [dbo].[ProviderUserView] PU
                    INNER JOIN [dbo].[ProviderOrganizationView] PO ON PO.[ProviderId] = PU.[ProviderId]
                    WHERE PU.[UserId] = OU.[UserId]
                    AND PO.[OrganizationId] = P.[OrganizationId]
                    AND PU.[Status] = 2 -- Confirmed
                ) THEN 1
                ELSE 0
            END AS [IsProvider]
    FROM [dbo].[PolicyView] P
    INNER JOIN [dbo].[OrganizationView] O ON P.[OrganizationId] = O.[Id]
    INNER JOIN AllOrgUsers OU ON OU.[OrganizationId] = O.[Id]
    WHERE P.[Enabled] = 1
      AND O.[Enabled] = 1
      AND O.[UsePolicies] = 1
      AND P.[Type] = @PolicyType

END
GO
