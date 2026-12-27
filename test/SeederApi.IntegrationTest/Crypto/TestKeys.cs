using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Sdk;

namespace Bit.SeederApi.IntegrationTest.Crypto;

/// <summary>
/// Creates users and organizations with matching keys.
/// </summary>
internal static class TestKeys
{
    internal static (User User, string UserKey) NewUser(string email = "user@example.com")
    {
        var keys = UserSeeder.MakeKeys(email, UserSeeder.DefaultPassword, UserSeed.DefaultKdfIterations);
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            PublicKey = keys.PublicKey,
            PrivateKey = ((WrappedAccountCryptographicState.V1)keys.AccountCryptographicState).PrivateKey
        };
        return (user, keys.UserKey);
    }

    internal static EntityRegistry.UserDigest NewUserDigest()
    {
        var (user, userKey) = NewUser();
        return new EntityRegistry.UserDigest(user.Id, Guid.Empty, userKey, user.PrivateKey!);
    }

    internal static (Organization Organization, string OrganizationKey) NewOrganization()
    {
        var keys = OrganizationSeeder.MakeKeys(NewUser().User.PublicKey!);
        var organization = new Organization
        {
            Id = Guid.NewGuid(),
            PublicKey = keys.KeyPair.PublicKey,
            PrivateKey = keys.KeyPair.WrappedPrivateKey
        };
        return (organization, keys.OrganizationKey);
    }
}
