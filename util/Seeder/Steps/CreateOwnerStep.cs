using Bit.Core.Enums;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.Steps;

/// <summary>
/// Creates the owner user and links them to the current organization.
/// </summary>
internal sealed class CreateOwnerStep : IAsyncStep
{
    public async Task ExecuteAsync(SeederContext context)
    {
        var org = context.RequireOrganization();
        var password = context.Password;
        var kdfIterations = context.KdfIterations;
        var emailOverride = context.OwnerEmailOverride;
        var ownerEmail = !string.IsNullOrWhiteSpace(emailOverride)
            ? context.Mangler.Mangle(emailOverride)
            : context.Mangler.Mangle($"owner@{context.RequireDomain()}");
        var userKeys = UserSeeder.MakeKeys(ownerEmail, password, kdfIterations);
        var (owner, _) = UserSeeder.Create(
            new UserSeed
            {
                Email = ownerEmail,
                Keys = userKeys,
                Password = password,
                KdfIterations = kdfIterations
            },
            context.PasswordHasher,
            context.Mangler);

        var orgKey = context.EnsureOrgKey(userKeys.PublicKey);
        using var client = new SeederClient();
        await client.LoadOrganizationKeysAsync(org, orgKey);
        using var keySharing = client.KeySharing();
        var ownerOrgKey = keySharing.ShareOrganizationKeyWithMember(org.Id.ToString(), userKeys.PublicKey);
        var ownerOrgUser = org.CreateOrganizationUserWithKey(
            owner, OrganizationUserType.Owner, OrganizationUserStatusType.Confirmed, ownerOrgKey);

        context.Owner = owner;
        context.OwnerOrgUser = ownerOrgUser;

        context.Users.Add(owner);
        context.OrganizationUsers.Add(ownerOrgUser);
        context.Registry.HardenedOrgUserIds.Add(ownerOrgUser.Id);
        context.Registry.UserDigests.Add(new EntityRegistry.UserDigest(owner.Id, ownerOrgUser.Id, userKeys.UserKey, owner.PrivateKey!));
        context.Registry.UserCredentials.Add(SeededUserCredentials.ForOrganizationMember(owner, ownerOrgUser, userKeys));
    }
}
