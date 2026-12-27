using AutoMapper;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Options;
using Bit.Seeder.Sdk;
using Bit.Seeder.Services;
using LinqToDB.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using EfOrganization = Bit.Infrastructure.EntityFramework.AdminConsole.Models.Organization;
using EfOrganizationUser = Bit.Infrastructure.EntityFramework.Models.OrganizationUser;
using EfUser = Bit.Infrastructure.EntityFramework.Models.User;

namespace Bit.Seeder.Recipes;

/// <summary>
/// Lower-level recipe that seeds an organization and a flat list of member users directly.
/// </summary>
/// <remarks>
/// This recipe bypasses the Pipeline architecture and is used exclusively by performance tests
/// in <c>Api.IntegrationTest</c> to set up large, fast baseline datasets.
/// It is not called by any CLI command — use <see cref="OrganizationRecipe"/> for preset-driven
/// or options-driven organization seeding from the CLI.
/// </remarks>
public class OrganizationWithUsersRecipe(
    DatabaseContext db,
    IMapper mapper,
    IPasswordHasher<User> passwordHasher,
    IManglerService manglerService)
{
    public async Task<Guid> SeedAsync(string name, string domain, int users, OrganizationUserStatusType usersStatus = OrganizationUserStatusType.Confirmed)
    {
        var seats = Math.Max(users + 1, 1000);

        var (ownerUser, _) = UserSeeder.Create(
            new UserSeed { Email = $"owner@{domain}", KdfIterations = SeederKdfIterations.Min }, passwordHasher, manglerService);

        var orgKeys = OrganizationSeeder.MakeKeys(ownerUser.PublicKey!);
        var organization = OrganizationSeeder.Create(
            new OrganizationSeed
            {
                Name = name,
                Domain = domain,
                Seats = seats,
                PublicKey = orgKeys.KeyPair.PublicKey,
                PrivateKey = orgKeys.KeyPair.WrappedPrivateKey
            },
            manglerService);

        var ownerOrgUser = organization.CreateOrganizationUserWithKey(
            ownerUser, OrganizationUserType.Owner, OrganizationUserStatusType.Confirmed, orgKeys.EncapsulatedOrganizationKey);

        using var client = new SeederClient();
        await client.LoadOrganizationKeysAsync(organization, orgKeys.OrganizationKey);
        using var keySharing = client.KeySharing();

        var additionalUsers = new List<User>();
        var additionalOrgUsers = new List<OrganizationUser>();
        for (var i = 0; i < users; i++)
        {
            var (additionalUser, _) = UserSeeder.Create(
                new UserSeed { Email = $"user{i}@{domain}", KdfIterations = SeederKdfIterations.Min }, passwordHasher, manglerService);
            additionalUsers.Add(additionalUser);

            // Generate org key for confirmed/revoked users
            var shouldHaveKey = usersStatus == OrganizationUserStatusType.Confirmed
                || usersStatus == OrganizationUserStatusType.Revoked;
            var userOrgKey = shouldHaveKey
                ? keySharing.ShareOrganizationKeyWithMember(organization.Id.ToString(), additionalUser.PublicKey!)
                : null;

            additionalOrgUsers.Add(organization.CreateOrganizationUserWithKey(
                additionalUser, OrganizationUserType.User, usersStatus, userOrgKey));
        }

        // Map Core entities to EF entities before adding to DbContext
        db.Add(mapper.Map<EfOrganization>(organization));
        db.Add(mapper.Map<EfUser>(ownerUser));
        db.Add(mapper.Map<EfOrganizationUser>(ownerOrgUser));

        // Map and BulkCopy additional users
        var efAdditionalUsers = additionalUsers.Select(mapper.Map<EfUser>).ToList();
        var efAdditionalOrgUsers = additionalOrgUsers.Select(mapper.Map<EfOrganizationUser>).ToList();

        db.BulkCopy(efAdditionalUsers);
        db.BulkCopy(efAdditionalOrgUsers);

        db.SaveChanges();

        return organization.Id;
    }
}
