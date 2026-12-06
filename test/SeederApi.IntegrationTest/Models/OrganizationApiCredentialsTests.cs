using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;
using Bit.Seeder.Models;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Models;

public class OrganizationApiCredentialsTests
{
    [Fact]
    public void From_OrganizationCannotUseApi_ReturnsNull()
    {
        var organization = new Organization { Id = Guid.NewGuid(), UseApi = false };
        var apiKey = new OrganizationApiKey { ApiKey = "organization-api-key" };

        Assert.Null(OrganizationApiCredentials.From(organization, apiKey));
    }
}
