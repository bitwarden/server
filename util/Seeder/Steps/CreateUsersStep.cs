using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Seeder.Data.Distributions;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.Steps;

/// <summary>
/// Creates member users and links them to the current organization.
/// When <c>realisticStatusMix</c> is enabled (and count >= 10), users receive a
/// realistic distribution of Confirmed/Invited/Accepted/Revoked statuses.
/// An explicit <c>statusMix</c> takes precedence at any count. The first <c>adminCount</c>
/// Confirmed members are Admins; every other member is a User.
/// </summary>
internal sealed class CreateUsersStep(
    int count,
    bool realisticStatusMix = false,
    Distribution<OrganizationUserStatusType>? statusMix = null,
    int adminCount = 0) : IAsyncStep
{
    /// <summary>
    /// Invited, Accepted and Confirmed members, as <c>OrganizationUser_ReadOccupiedSmSeatCountByOrganizationId</c>
    /// counts them. Revoked members don't.
    /// </summary>
    internal static int CountSeatOccupants(
        int count,
        bool realisticStatusMix,
        Distribution<OrganizationUserStatusType>? statusMix = null) =>
        ResolveStatusMix(count, realisticStatusMix, statusMix)
            .GetCounts(count)
            .Where(c => c.Value is OrganizationUserStatusType.Invited
                or OrganizationUserStatusType.Accepted
                or OrganizationUserStatusType.Confirmed)
            .Sum(c => c.Count);

    public async Task ExecuteAsync(SeederContext context)
    {
        var org = context.RequireOrganization();
        var orgKey = context.RequireOrgKey();
        var domain = context.RequireDomain();

        var statusDistribution = ResolveStatusMix(count, realisticStatusMix, statusMix);

        var password = context.Password;
        var kdfIterations = context.KdfIterations;
        var mangler = context.Mangler;
        var passwordHasher = context.PasswordHasher;
        var progress = context.Progress;

        // Pre-compute mangled emails and statuses (ManglerService is not thread-safe)
        var mangledEmails = new string[count];
        var statuses = new OrganizationUserStatusType[count];
        var types = new OrganizationUserType[count];
        var adminsLeft = adminCount;
        for (var i = 0; i < count; i++)
        {
            mangledEmails[i] = mangler.Mangle($"user{i}@{domain}");
            statuses[i] = statusDistribution.Select(i, count);
            types[i] = statuses[i] == OrganizationUserStatusType.Confirmed && adminsLeft-- > 0
                ? OrganizationUserType.Admin
                : OrganizationUserType.User;
        }

        if (adminsLeft > 0)
        {
            throw new InvalidOperationException(
                $"'users.adminCount' {adminCount} exceeds the {adminCount - adminsLeft} Confirmed members the status mix " +
                $"gives {count} users. Lower adminCount or raise the Confirmed weight.");
        }

        var results = new (User User, OrganizationUser OrgUser, V1MasterPasswordRegistrationResponse Keys, bool IsConfirmed)[count];

        using var client = new SeederClient();
        await client.LoadOrganizationKeysAsync(org, orgKey);
        using var keySharing = client.KeySharing();
        var orgId = org.Id.ToString();

        progress?.Report(new PhaseStarted(SeederPhases.CreatingUsers, count));
        var batchSize = Math.Max(1, count / 100);

        Parallel.For(
            0,
            count,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            localInit: () => 0,
            body: (i, _, localTicked) =>
            {
                var userKeys = UserSeeder.MakeKeys(mangledEmails[i], password, kdfIterations);
                var (user, _) = UserSeeder.Create(
                    new UserSeed
                    {
                        Email = mangledEmails[i],
                        Keys = userKeys,
                        Password = password,
                        KdfIterations = kdfIterations
                    },
                    passwordHasher,
                    mangler);

                var memberOrgKey = StatusRequiresOrgKey(statuses[i])
                    ? keySharing.ShareOrganizationKeyWithMember(orgId, userKeys.PublicKey)
                    : null;

                var orgUser = org.CreateOrganizationUserWithKey(
                    user, types[i], statuses[i], memberOrgKey);

                results[i] = (user, orgUser, userKeys, statuses[i] == OrganizationUserStatusType.Confirmed);

                localTicked++;
                if (progress is not null && localTicked >= batchSize)
                {
                    progress.Report(new PhaseAdvanced(SeederPhases.CreatingUsers, localTicked));
                    localTicked = 0;
                }
                return localTicked;
            },
            localFinally: localTicked =>
            {
                if (progress is not null && localTicked > 0)
                {
                    progress.Report(new PhaseAdvanced(SeederPhases.CreatingUsers, localTicked));
                }
            });

        var users = new List<User>(count);
        var organizationUsers = new List<OrganizationUser>(count);
        var hardenedOrgUserIds = new List<Guid>(count);
        var inactiveOrgUserIds = new List<Guid>();
        var userDigests = new List<EntityRegistry.UserDigest>(count);
        var userCredentials = new List<SeededUserCredentials>(count);

        for (var i = 0; i < count; i++)
        {
            var r = results[i];
            users.Add(r.User);
            organizationUsers.Add(r.OrgUser);
            userCredentials.Add(SeededUserCredentials.ForOrganizationMember(r.User, r.OrgUser, r.Keys));

            if (r.IsConfirmed)
            {
                hardenedOrgUserIds.Add(r.OrgUser.Id);
                userDigests.Add(new EntityRegistry.UserDigest(r.User.Id, r.OrgUser.Id, r.Keys.UserKey, r.User.PrivateKey!));
            }
            else
            {
                inactiveOrgUserIds.Add(r.OrgUser.Id);
            }
        }

        context.Users.AddRange(users);
        context.OrganizationUsers.AddRange(organizationUsers);
        context.Registry.HardenedOrgUserIds.AddRange(hardenedOrgUserIds);
        context.Registry.InactiveOrgUserIds.AddRange(inactiveOrgUserIds);
        context.Registry.UserDigests.AddRange(userDigests);
        context.Registry.UserCredentials.AddRange(userCredentials);

        progress?.Report(new PhaseCompleted(SeederPhases.CreatingUsers));
    }

    private static Distribution<OrganizationUserStatusType> ResolveStatusMix(
        int count,
        bool realisticStatusMix,
        Distribution<OrganizationUserStatusType>? statusMix) =>
        statusMix
            ?? (realisticStatusMix && count >= 10
                ? UserStatusDistributions.Realistic
                : UserStatusDistributions.AllConfirmed);

    private static bool StatusRequiresOrgKey(OrganizationUserStatusType status) =>
        status is OrganizationUserStatusType.Confirmed or OrganizationUserStatusType.Revoked;
}
