using System.Text.Json;
using Bit.Core.Enums;
using Bit.Seeder.Models;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Models;

public class SeedCredentialsTests
{
    private const string _expectedDocument =
        """{"organizationApi":null,"users":[{"email":"member@test.example","masterPasswordHash":"hash","kdfIterations":5000,"status":"Confirmed"}]}""";

    [Fact]
    public void Serialize_NullOrganizationApi_WritesTheCredentialsDocument()
    {
        var credentials = new SeedCredentials
        {
            OrganizationApi = null,
            Users =
            [
                new SeededUserCredentials
                {
                    Email = "member@test.example",
                    MasterPasswordHash = "hash",
                    KdfIterations = 5_000,
                    Status = OrganizationUserStatusType.Confirmed
                }
            ]
        };

        Assert.Equal(_expectedDocument, JsonSerializer.Serialize(credentials));
    }

    [Fact]
    public void Serialize_WithOrganizationApi_WritesClientIdAndClientSecretNames()
    {
        var credentials = new SeedCredentials
        {
            OrganizationApi = new OrganizationApiCredentials { ClientId = "organization.id", ClientSecret = "secret" },
            Users = []
        };

        Assert.Equal(
            """{"organizationApi":{"clientId":"organization.id","clientSecret":"secret"},"users":[]}""",
            JsonSerializer.Serialize(credentials));
    }

    [Fact]
    public void Serialize_UserWithoutOrganizationStatus_WritesNullStatus()
    {
        var credentials = new SeedCredentials
        {
            OrganizationApi = null,
            Users =
            [
                new SeededUserCredentials
                {
                    Email = "solo@test.example",
                    MasterPasswordHash = "hash",
                    KdfIterations = 5_000,
                    Status = null
                }
            ]
        };

        Assert.Equal(
            """{"organizationApi":null,"users":[{"email":"solo@test.example","masterPasswordHash":"hash","kdfIterations":5000,"status":null}]}""",
            JsonSerializer.Serialize(credentials));
    }
}
