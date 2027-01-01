using Bit.RustSDK;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Services;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Factories;

public class ProviderOrganizationSeederTests
{
    [Fact]
    public void Create_WrapsRawOrganizationKeyBytes()
    {
        var mangler = new NoOpManglerService();
        var provider = ProviderSeeder.Create(
            new ProviderSeed { Name = "Acme MSP", Domain = "acme-msp.example" }, mangler);
        var organization = OrganizationSeeder.Create(
            new OrganizationSeed { Name = "Client 1", Domain = "client1.acme-msp.example", Seats = 6 }, mangler);

        var link = ProviderOrganizationSeeder.Create(
            provider,
            organization,
            RustSdkService.GenerateOrganizationKeys().Key,
            RustSdkService.GenerateOrganizationKeys().Key);

        // A 64-byte key pads to 80 encrypted bytes. Its base64 text, which clients cannot unwrap, would be 96.
        var encryptedData = Convert.FromBase64String(link.Key.Split('|')[1]);
        Assert.Equal(80, encryptedData.Length);
    }
}
