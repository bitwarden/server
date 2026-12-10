namespace Bit.SeederApi.IntegrationTest.Fixtures;

internal record SeededOrganization(
    Guid OrganizationId, Guid OrganizationUserId, string OrganizationKeyB64, SeededUser Owner);
