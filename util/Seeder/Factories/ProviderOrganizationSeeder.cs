using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Entities.Provider;
using Bit.Core.Utilities;
using Bit.RustSDK;
using Provider = Bit.Core.AdminConsole.Entities.Provider.Provider;

namespace Bit.Seeder.Factories;

internal static class ProviderOrganizationSeeder
{
    /// <summary>
    /// Creates the link between the provider and a client organization, with the organization key wrapped by the
    /// provider key.
    /// </summary>
    internal static ProviderOrganization Create(
        Provider provider, Organization organization, string organizationKey, string providerKey)
    {
        return new ProviderOrganization
        {
            Id = CombGuid.Generate(),
            ProviderId = provider.Id,
            OrganizationId = organization.Id,
            Key = RustSdkService.WrapSymmetricKey(organizationKey, providerKey)
        };
    }
}
