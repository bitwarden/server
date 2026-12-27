using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.Steps;

/// <summary>
/// Loads a roster fixture and creates users, groups, and collections with permissions.
/// </summary>
internal sealed class CreateRosterStep(string fixtureName) : IAsyncStep
{
    public async Task ExecuteAsync(SeederContext context)
    {
        var org = context.RequireOrganization();
        var orgId = context.RequireOrgId();
        var domain = context.RequireDomain();
        var roster = context.SeedReader.Read<SeedRoster>($"rosters.{fixtureName}");
        var password = context.Password;
        var kdfIterations = context.KdfIterations;
        var mangler = context.Mangler;
        var passwordHasher = context.PasswordHasher;

        // Phase 1a: Validate the roster and choose emails (ManglerService is not thread-safe)
        var members = new (string EmailPrefix, string MangledEmail, OrganizationUserType Type)[roster.Users.Count];
        var emailPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var ownerEmailOverride = context.OwnerEmailOverride;

        int? ownerIndex = null;
        for (var i = 0; i < members.Length; i++)
        {
            var rosterUser = roster.Users[i];
            var emailPrefix = $"{rosterUser.FirstName}.{rosterUser.LastName}".ToLowerInvariant();

            if (!emailPrefixes.Add(emailPrefix))
            {
                throw new InvalidOperationException(
                    $"Duplicate email prefix '{emailPrefix}' in roster '{fixtureName}'. " +
                    "Each user must have a unique FirstName.LastName combination.");
            }

            var orgUserType = ParseRole(rosterUser.Role);

            // Email precedence: --owner-email CLI override (first owner only) → roster email override → derived.
            // Roster references (groups, collections) still resolve by FirstName.LastName prefix, so only the
            // stored email changes; downstream lookups continue to work.
            // The first owner-role user becomes the pipeline owner, unless an earlier step already set one.
            var isPipelineOwner = orgUserType == OrganizationUserType.Owner
                && context.Owner is null
                && ownerIndex is null;
            if (isPipelineOwner)
            {
                ownerIndex = i;
            }

            var email = isPipelineOwner && !string.IsNullOrWhiteSpace(ownerEmailOverride)
                ? ownerEmailOverride
                : !string.IsNullOrWhiteSpace(rosterUser.Email)
                    ? rosterUser.Email
                    : $"{emailPrefix}@{domain}";

            if (!emails.Add(email))
            {
                throw new InvalidOperationException(
                    $"Duplicate email '{email}' in roster '{fixtureName}'. " +
                    "Check the roster's email overrides for collisions.");
            }

            members[i] = (emailPrefix, mangler.Mangle(email), orgUserType);
        }

        // Phase 1b: Generate keys and users in parallel
        var results = new (User User, V1MasterPasswordRegistrationResponse Keys)[members.Length];

        Parallel.For(
            0,
            members.Length,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            i =>
            {
                var rosterUser = roster.Users[i];
                var mangledEmail = members[i].MangledEmail;
                var userKeys = UserSeeder.MakeKeys(mangledEmail, password, kdfIterations);
                var (user, _) = UserSeeder.Create(
                    new UserSeed
                    {
                        Email = mangledEmail,
                        Name = $"{rosterUser.FirstName} {rosterUser.LastName}",
                        Keys = userKeys,
                        Password = password,
                        KdfIterations = kdfIterations
                    },
                    passwordHasher,
                    mangler);

                results[i] = (user, userKeys);
            });

        // A roster without an owner runs before CreateOwnerStep, so its first member stands in for the owner here.
        var orgKey = context.EnsureOrgKey(results[ownerIndex ?? 0].Keys.PublicKey);
        using var client = new SeederClient();
        await client.LoadOrganizationKeysAsync(org, orgKey);
        using var keySharing = client.KeySharing();
        using var vaultCryptoClient = client.VaultCrypto();

        // Phase 1c: Record users in roster order and build the emailPrefix → orgUserId lookup
        var userLookup = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < members.Length; i++)
        {
            var rosterUser = roster.Users[i];
            var (emailPrefix, _, orgUserType) = members[i];
            var (user, userKeys) = results[i];
            var userOrgKey = keySharing.ShareOrganizationKeyWithMember(orgId.ToString(), userKeys.PublicKey);
            var orgUser = org.CreateOrganizationUserWithKey(
                user, orgUserType, OrganizationUserStatusType.Confirmed, userOrgKey);

            if (i == ownerIndex)
            {
                context.Owner = user;
                context.OwnerOrgUser = orgUser;
            }

            userLookup[emailPrefix] = orgUser.Id;

            context.Users.Add(user);
            context.OrganizationUsers.Add(orgUser);
            context.Registry.HardenedOrgUserIds.Add(orgUser.Id);
            context.Registry.UserDigests.Add(
                new EntityRegistry.UserDigest(user.Id, orgUser.Id, userKeys.UserKey, user.PrivateKey!));
            context.Registry.UserCredentials.Add(SeededUserCredentials.ForOrganizationMember(user, orgUser, userKeys));
            context.Registry.UserEmailPrefixToUserId[emailPrefix] = user.Id;

            // Create named folders declared on this user
            if (rosterUser.Folders is { Count: > 0 })
            {
                using var userVaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(
                    context.Registry.UserDigests[^1]);
                var namedFolders = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

                foreach (var folderName in rosterUser.Folders)
                {
                    if (namedFolders.ContainsKey(folderName))
                    {
                        throw new InvalidOperationException(
                            $"Duplicate folder name '{folderName}' for user '{emailPrefix}' in roster '{fixtureName}'.");
                    }

                    var folder = FolderSeeder.Create(user.Id, userVaultCryptoClient, folderName);
                    context.Folders.Add(folder);
                    namedFolders[folderName] = folder.Id;

                    if (!context.Registry.UserFolderIds.TryGetValue(user.Id, out var folderIds))
                    {
                        folderIds = [];
                        context.Registry.UserFolderIds[user.Id] = folderIds;
                    }
                    folderIds.Add(folder.Id);
                }

                context.Registry.UserNamedFolders[emailPrefix] = namedFolders;
            }
        }

        // Phase 2: Create groups — build groupName → groupId lookup
        var groupLookup = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

        if (roster.Groups is not null)
        {
            foreach (var rosterGroup in roster.Groups)
            {
                var group = GroupSeeder.Create(orgId, rosterGroup.Name);
                groupLookup[rosterGroup.Name] = group.Id;
                context.Groups.Add(group);
                context.Registry.GroupIds.Add(group.Id);

                foreach (var memberPrefix in rosterGroup.Members)
                {
                    var orgUserId = RequireLookup(userLookup, memberPrefix,
                        $"Group '{rosterGroup.Name}' references unknown member '{memberPrefix}'.");
                    context.GroupUsers.Add(GroupUserSeeder.Create(group.Id, orgUserId));
                }
            }
        }

        // Phase 3: Create collections with group/user permission assignments
        if (roster.Collections is null)
        {
            return;
        }

        foreach (var rosterCollection in roster.Collections)
        {
            var collection = CollectionSeeder.Create(orgId, vaultCryptoClient, rosterCollection.Name);
            context.Collections.Add(collection);
            context.Registry.CollectionIds.Add(collection.Id);
            context.Registry.FixtureCollectionNameToId[rosterCollection.Name] = collection.Id;

            if (rosterCollection.Groups is not null)
            {
                foreach (var cg in rosterCollection.Groups)
                {
                    var groupId = RequireLookup(groupLookup, cg.Group,
                        $"Collection '{rosterCollection.Name}' references unknown group '{cg.Group}'.");
                    context.CollectionGroups.Add(
                        CollectionGroupSeeder.Create(collection.Id, groupId, cg.ReadOnly, cg.HidePasswords, cg.Manage));
                }
            }

            if (rosterCollection.Users is null)
            {
                continue;
            }

            foreach (var cu in rosterCollection.Users)
            {
                var orgUserId = RequireLookup(userLookup, cu.User,
                    $"Collection '{rosterCollection.Name}' references unknown user '{cu.User}'.");
                context.CollectionUsers.Add(
                    CollectionUserSeeder.Create(collection.Id, orgUserId, cu.ReadOnly, cu.HidePasswords, cu.Manage));
            }
        }
    }

    private static Guid RequireLookup(Dictionary<string, Guid> lookup, string key, string errorMessage) =>
        lookup.TryGetValue(key, out var value)
            ? value
            : throw new InvalidOperationException(errorMessage);

    private static OrganizationUserType ParseRole(string role) =>
        role.ToLowerInvariant() switch
        {
            "owner" => OrganizationUserType.Owner,
            "admin" => OrganizationUserType.Admin,
            "user" => OrganizationUserType.User,
            "custom" => OrganizationUserType.Custom,
            _ => throw new InvalidOperationException(
                $"Unknown role '{role}'. Valid roles: owner, admin, user, custom.")
        };
}
