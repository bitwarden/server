namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

internal record SeededOrganization(
    Guid OrganizationId, Guid OrganizationUserId, string OrganizationKeyB64, SeededUser Owner);
