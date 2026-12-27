using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Seeder.Data.Distributions;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Steps;
using Microsoft.AspNetCore.Identity;
using Xunit;
using static Bit.SeederApi.IntegrationTest.Steps.SeederStepTestHelpers;

namespace Bit.SeederApi.IntegrationTest.Steps;

public class CreateUsersStepTests
{
    // Invited comes first so the leading members are not Confirmed and must not take the Admin slots.
    private static readonly Distribution<OrganizationUserStatusType> _statusMix = new(
        (OrganizationUserStatusType.Invited, 0.25),
        (OrganizationUserStatusType.Confirmed, 0.5),
        (OrganizationUserStatusType.Accepted, 0),
        (OrganizationUserStatusType.Revoked, 0.25));

    [Fact]
    public async Task Execute_StatusMix_AssignsExactStatusCounts()
    {
        var context = await ExecuteWithStatusMixAndTwoAdmins();

        var byStatus = context.OrganizationUsers.GroupBy(ou => ou.Status).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(10, byStatus[OrganizationUserStatusType.Confirmed]);
        Assert.Equal(5, byStatus[OrganizationUserStatusType.Invited]);
        Assert.False(byStatus.ContainsKey(OrganizationUserStatusType.Accepted));
        Assert.Equal(5, byStatus[OrganizationUserStatusType.Revoked]);
    }

    [Fact]
    public async Task Execute_AdminCount_MakesThatManyConfirmedMembersAdmins()
    {
        var context = await ExecuteWithStatusMixAndTwoAdmins();

        var admins = context.OrganizationUsers.Where(ou => ou.Type == OrganizationUserType.Admin).ToList();
        Assert.Equal(2, admins.Count);
        Assert.All(admins, a => Assert.Equal(OrganizationUserStatusType.Confirmed, a.Status));
        Assert.All(
            context.OrganizationUsers.Except(admins),
            ou => Assert.Equal(OrganizationUserType.User, ou.Type));
    }

    [Fact]
    public async Task Execute_StatusMix_RegistersOnlyConfirmedMembersAsDigests()
    {
        var context = await ExecuteWithStatusMixAndTwoAdmins();

        var confirmedIds = context.OrganizationUsers
            .Where(ou => ou.Status == OrganizationUserStatusType.Confirmed)
            .Select(ou => ou.Id);
        Assert.Equal(confirmedIds, context.Registry.UserDigests.Select(d => d.OrgUserId));
    }

    [Fact]
    public async Task Execute_StatusMix_RegistersNonConfirmedMembersAsInactive()
    {
        var context = await ExecuteWithStatusMixAndTwoAdmins();

        var nonConfirmedIds = context.OrganizationUsers
            .Where(ou => ou.Status != OrganizationUserStatusType.Confirmed)
            .Select(ou => ou.Id);
        Assert.Equal(nonConfirmedIds, context.Registry.InactiveOrgUserIds);
    }

    [Fact]
    public async Task Execute_StatusMix_RecordsEachUsersHashAndKeyBesideTheirOwnEmail()
    {
        var context = await ExecuteWithStatusMixAndTwoAdmins();
        var passwordHasher = new PasswordHasher<User>();

        Assert.All(context.Users, user =>
        {
            var credentials = Assert.Single(context.Registry.UserCredentials, c => c.Email == user.Email);
            Assert.NotNull(user.MasterPassword);
            Assert.Equal(
                PasswordVerificationResult.Success,
                passwordHasher.VerifyHashedPassword(user, user.MasterPassword, credentials.MasterPasswordHash));
            Assert.Equal(user.KdfIterations, credentials.KdfIterations);
        });
        Assert.All(context.Registry.UserDigests, digest =>
        {
            var user = Assert.Single(context.Users, u => u.Id == digest.UserId);
            var credentials = Assert.Single(context.Registry.UserCredentials, c => c.Email == user.Email);
            Assert.Equal(digest.SymmetricKey, credentials.UserKeyB64);
        });
    }

    [Fact]
    public async Task Execute_StatusMix_RecordsEachUsersOwnMembershipStatus()
    {
        var context = await ExecuteWithStatusMixAndTwoAdmins();

        Assert.All(context.Users, user =>
        {
            var credentials = Assert.Single(context.Registry.UserCredentials, c => c.Email == user.Email);
            var membership = Assert.Single(
                context.OrganizationUsers,
                ou => ou.UserId == user.Id || ou.Email == user.Email);
            Assert.Equal(membership.Status, credentials.Status);
        });
    }

    [Fact]
    public async Task Execute_AdminCountAboveConfirmedCount_Throws()
    {
        var context = NewContext(new SeederSettings());
        PreloadOrganization(context);
        var step = new CreateUsersStep(20, statusMix: _statusMix, adminCount: 11);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => step.ExecuteAsync(context));

        Assert.Contains("'users.adminCount' 11 exceeds the 10 Confirmed members", ex.Message);
    }

    [Fact]
    public void CountSeatOccupants_RealisticMix_ExcludesRevoked()
    {
        Assert.Equal(19, CreateUsersStep.CountSeatOccupants(20, realisticStatusMix: true));
    }

    private static async Task<SeederContext> ExecuteWithStatusMixAndTwoAdmins()
    {
        var context = NewContext(new SeederSettings());
        PreloadOrganization(context);

        await new CreateUsersStep(20, statusMix: _statusMix, adminCount: 2).ExecuteAsync(context);

        return context;
    }
}
