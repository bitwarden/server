using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.AutoConfirmUser;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.RestoreUser.v1;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.Enforcement.AutoConfirm;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements.Errors;
using Bit.Core.Auth.UserFeatures.EmergencyAccess.Interfaces;
using Bit.Core.Auth.UserFeatures.TwoFactorAuth.Interfaces;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Organizations;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Billing.Organizations.Queries;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models;
using Bit.Core.Models.Data.Organizations.OrganizationUsers;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Test.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.Test.AutoFixture.OrganizationUserFixtures;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;
using static Bit.Core.AdminConsole.Utilities.v2.Validation.ValidationResultHelpers;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.OrganizationUsers.RestoreUser;

[SutProviderCustomize]
public class RestoreOrganizationUserCommandTests
{
    [Theory, BitAutoData]
    public async Task RestoreUser_Success(Organization organization, [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser, SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Invited);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_Restored);
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncOrgKeys && n.TargetId == organizationUser.UserId!.Value));
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_RestoresToPriorStatusAndClearsRevocation(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        organization.PlanType = PlanType.EnterpriseAnnually;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        organizationUser.RevocationReason = RevocationReason.Manual;
        organizationUser.Email = null;
        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>());

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        Assert.Equal(OrganizationUserStatusType.Confirmed, organizationUser.Status);
        Assert.Null(organizationUser.StatusNew);
        Assert.Null(organizationUser.RevocationReason);
        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Confirmed);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WhenRestoredToInvited_StartsReminderSequenceDueNow(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser)
    {
        var now = new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);
        var sutProvider = new SutProvider<RestoreOrganizationUserCommand>().WithFakeTimeProvider().Create();
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Invited;
        organizationUser.UserId = null;
        sutProvider.GetDependency<FakeTimeProvider>().SetUtcNow(now);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1)
            .StartInviteReminderSequencesAsync(
                Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == 1 && ids.Contains(organizationUser.Id)),
                now.UtcDateTime);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WhenRestoredToNonInvitedStatus_DoesNotStartReminders(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        organization.PlanType = PlanType.EnterpriseAnnually;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        organizationUser.Email = null;

        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>());

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await sutProvider.GetDependency<IOrganizationUserRepository>().DidNotReceive()
            .StartInviteReminderSequencesAsync(Arg.Any<IEnumerable<Guid>>(), Arg.Any<DateTime>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_StartsReminderSequenceForInvitedUsers(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser firstInvited,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser secondInvited)
    {
        var now = new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);
        var sutProvider = new SutProvider<RestoreOrganizationUserCommand>().WithFakeTimeProvider().Create();
        RestoreUser_Setup(organization, owner, firstInvited, sutProvider);
        organization.PlanType = PlanType.EnterpriseAnnually;
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var userService = Substitute.For<IUserService>();

        foreach (var invited in new[] { firstInvited, secondInvited })
        {
            invited.StatusNew = OrganizationUserStatusTypeNew.Invited;
            invited.UserId = null;
            invited.OrganizationId = organization.Id;
        }

        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(firstInvited.Id) && ids.Contains(secondInvited.Id)))
            .Returns([firstInvited, secondInvited]);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Sponsored = 0, Users = 1 });
        sutProvider.GetDependency<FakeTimeProvider>().SetUtcNow(now);

        await sutProvider.Sut.RestoreUsersAsync(
            organization.Id, new[] { firstInvited.Id, secondInvited.Id }, owner.Id, userService, null);

        await organizationUserRepository.Received(1)
            .StartInviteReminderSequencesAsync(
                Arg.Is<IEnumerable<Guid>>(ids =>
                    ids.Count() == 2 && ids.Contains(firstInvited.Id) && ids.Contains(secondInvited.Id)),
                now.UtcDateTime);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WithEventSystemUser_Success(Organization organization, [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser, EventSystemUser eventSystemUser, SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        await sutProvider.Sut.RestoreUserAsync(organizationUser, eventSystemUser);

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Invited);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_Restored, eventSystemUser);
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncOrgKeys && n.TargetId == organizationUser.UserId!.Value));
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_RestoreThemselves_Fails(Organization organization, [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser, SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organizationUser.UserId = owner.Id;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Contains("you cannot restore yourself", exception.Message.ToLowerInvariant());

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogOrganizationUserEventAsync(Arg.Any<OrganizationUser>(), Arg.Any<EventType>(), Arg.Any<EventSystemUser>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Admin)]
    [BitAutoData(OrganizationUserType.Custom)]
    public async Task RestoreUser_AdminRestoreOwner_Fails(OrganizationUserType restoringUserType,
        Organization organization, [OrganizationUser(OrganizationUserStatusType.Confirmed)] OrganizationUser restoringUser,
        [OrganizationUser(OrganizationUserStatusType.Revoked, OrganizationUserType.Owner)] OrganizationUser organizationUser, SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        restoringUser.Type = restoringUserType;
        RestoreUser_Setup(organization, restoringUser, organizationUser, sutProvider);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, restoringUser.Id, null));

        Assert.Contains("only owners can restore other owners", exception.Message.ToLowerInvariant());

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogOrganizationUserEventAsync(Arg.Any<OrganizationUser>(), Arg.Any<EventType>(), Arg.Any<EventSystemUser>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_CustomUserRestoreAdmin_Fails(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Custom)] OrganizationUser customUser,
        [OrganizationUser(OrganizationUserStatusType.Revoked, OrganizationUserType.Admin)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, customUser, organizationUser, sutProvider);

        // Act
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, customUser.Id, null));

        // Assert
        Assert.Contains("custom users can not restore admins", exception.Message.ToLowerInvariant());
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_AdminRestoreAdmin_Success(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Admin)] OrganizationUser admin,
        [OrganizationUser(OrganizationUserStatusType.Revoked, OrganizationUserType.Admin)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, admin, organizationUser, sutProvider);

        // Act
        await sutProvider.Sut.RestoreUserAsync(organizationUser, admin.Id, null);

        // Assert
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(organizationUser.Id, Arg.Any<OrganizationUserStatusType>());
    }

    [Theory]
    [BitAutoData(OrganizationUserStatusType.Invited)]
    [BitAutoData(OrganizationUserStatusType.Accepted)]
    [BitAutoData(OrganizationUserStatusType.Confirmed)]
    public async Task RestoreUser_WithStatusOtherThanRevoked_Fails(OrganizationUserStatusType userStatus, Organization organization, [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser] OrganizationUser organizationUser, SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organizationUser.Status = userStatus;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Contains("already active", exception.Message.ToLowerInvariant());

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogOrganizationUserEventAsync(Arg.Any<OrganizationUser>(), Arg.Any<EventType>(), Arg.Any<EventSystemUser>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_With2FAPolicyEnabled_WithoutUser2FAConfigured_Fails(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organizationUser.Email = null;
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Is<IEnumerable<Guid>>(i => i.Contains(organizationUser.UserId.Value)))
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>() { (organizationUser.UserId.Value, false) });

        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organizationUser.OrganizationId,
                    OrganizationUserStatus = OrganizationUserStatusType.Revoked,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new SingleOrganizationPolicyRequirement([]));

        var user = new User();
        user.Email = "test@bitwarden.com";
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(organizationUser.UserId.Value).Returns(user);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Contains("test@bitwarden.com is not compliant with the two-step login policy", exception.Message.ToLowerInvariant());

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogOrganizationUserEventAsync(Arg.Any<OrganizationUser>(), Arg.Any<EventType>(), Arg.Any<EventSystemUser>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_With2FAPolicyEnabled_WithUser2FAConfigured_Success(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organizationUser.Email = null; // this is required to mock that the user as had already been confirmed before the revoke

        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Is<IEnumerable<Guid>>(i => i.Contains(organizationUser.UserId.Value)))
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>() { (organizationUser.UserId.Value, true) });
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organizationUser.OrganizationId,
                    OrganizationUserStatus = OrganizationUserStatusType.Revoked,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new SingleOrganizationPolicyRequirement([]));

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Confirmed);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_Restored);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WithSingleOrgPolicyEnabled_And_2FA_Policy_Fails(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        [OrganizationUser(OrganizationUserStatusType.Accepted)] OrganizationUser secondOrganizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organizationUser.Email = null; // this is required to mock that the user as had already been confirmed before the revoke
        secondOrganizationUser.UserId = organizationUser.UserId;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyByUserAsync(organizationUser.UserId.Value)
            .Returns(new[] { organizationUser, secondOrganizationUser });

        // Mock SingleOrganizationPolicyRequirement via IPolicyRequirementQuery (new path)
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(SingleOrganizationPolicyRequirementTestFactory.EnabledForTargetOrganization(organization.Id));

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organizationUser.OrganizationId,
                    OrganizationUserStatus = OrganizationUserStatusType.Revoked,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        var user = new User { Email = "test@bitwarden.com" };
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(organizationUser.UserId.Value).Returns(user);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Contains(new UserCannotBeRestoredNotCompliantWithPolicies("test@bitwarden.com").Message.ToLowerInvariant(), exception.Message.ToLowerInvariant());

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogOrganizationUserEventAsync(Arg.Any<OrganizationUser>(), Arg.Any<EventType>(), Arg.Any<EventSystemUser>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WithOtherOrgSingleOrgPolicy_Fails(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        OrganizationUser otherOrganizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organizationUser.Email = null; // required to mock that user was previously confirmed
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });

        // Other org has SingleOrg policy (not the target org)
        otherOrganizationUser.OrganizationId = Guid.NewGuid();
        otherOrganizationUser.UserId = organizationUser.UserId;
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(SingleOrganizationPolicyRequirementTestFactory.EnabledForAnotherOrganization());

        // No 2FA policy
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new RequireTwoFactorPolicyRequirement([]));

        var user = new User { Email = "test@bitwarden.com" };
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(organizationUser.UserId.Value).Returns(user);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Contains(new UserCannotBeRestoredForbiddenByOtherOrg("test@bitwarden.com").Message.ToLowerInvariant(), exception.Message.ToLowerInvariant());

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUse_WithSingleOrgPolicyEnabled_Fails(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        [OrganizationUser(OrganizationUserStatusType.Accepted)] OrganizationUser secondOrganizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organizationUser.Email = null; // required to mock that user was previously confirmed
        secondOrganizationUser.UserId = organizationUser.UserId;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyByUserAsync(organizationUser.UserId.Value)
            .Returns(new[] { organizationUser, secondOrganizationUser });

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });

        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Is<IEnumerable<Guid>>(i => i.Contains(organizationUser.UserId.Value)))
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>() { (organizationUser.UserId.Value, true) });

        // Target org has SingleOrg policy, user is a regular User (not exempt)
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(SingleOrganizationPolicyRequirementTestFactory.EnabledForTargetOrganization(organization.Id));

        var user = new User { Email = "test@bitwarden.com" };
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(organizationUser.UserId.Value).Returns(user);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Contains(new UserCannotBeRestoredMemberOfAnotherOrg("test@bitwarden.com").Message.ToLowerInvariant(), exception.Message.ToLowerInvariant());

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WhenUserOwningAnotherFreeOrganization_ThenRestoreUserFails(
        Organization organization,
        Organization otherOrganization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked, OrganizationUserType.Owner)] OrganizationUser organizationUser,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser orgUserOwnerFromDifferentOrg,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.PlanType = PlanType.Free;
        organizationUser.Email = null; // this is required to mock that the user as had already been confirmed before the revoke

        orgUserOwnerFromDifferentOrg.UserId = organizationUser.UserId;
        otherOrganization.Id = orgUserOwnerFromDifferentOrg.OrganizationId;
        otherOrganization.PlanType = PlanType.Free;

        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyByUserAsync(organizationUser.UserId.Value)
            .Returns([orgUserOwnerFromDifferentOrg]);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetManyByUserIdAsync(organizationUser.UserId.Value)
            .Returns([otherOrganization]);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organizationUser.OrganizationId,
                    OrganizationUserStatus = OrganizationUserStatusType.Revoked,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new SingleOrganizationPolicyRequirement([]));

        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Is<IEnumerable<Guid>>(i => i.Contains(organizationUser.UserId.Value)))
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)> { (organizationUser.UserId.Value, true) });

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Equal(new UserCannotBeRestoredFreeOrgAdminLimit().Message, exception.Message);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WhenUserOwningAnotherFreeOrganizationAndIsOnlyAUserInCurrentOrg_ThenUserShouldBeRestored(
        Organization organization,
        Organization otherOrganization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser orgUserOwnerFromDifferentOrg,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.PlanType = PlanType.Free;
        organizationUser.Email = null; // this is required to mock that the user as had already been confirmed before the revoke

        orgUserOwnerFromDifferentOrg.UserId = organizationUser.UserId;
        otherOrganization.Id = orgUserOwnerFromDifferentOrg.OrganizationId;
        otherOrganization.PlanType = PlanType.Free;

        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        organizationUserRepository
            .GetManyByUserAsync(organizationUser.UserId.Value)
            .Returns([orgUserOwnerFromDifferentOrg]);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetManyByUserIdAsync(organizationUser.UserId.Value)
            .Returns([otherOrganization]);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organizationUser.OrganizationId,
                    OrganizationUserStatus = OrganizationUserStatusType.Revoked,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new SingleOrganizationPolicyRequirement([]));

        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Is<IEnumerable<Guid>>(i => i.Contains(organizationUser.UserId.Value)))
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)> { (organizationUser.UserId.Value, true) });

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await organizationUserRepository
            .Received(1)
            .RestoreAsync(organizationUser.Id,
                Arg.Is<OrganizationUserStatusType>(x => x != OrganizationUserStatusType.Revoked));
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WhenUserOwningAnotherFreeOrganizationAndCurrentOrgIsNotFree_ThenUserShouldBeRestored(
        Organization organization,
        Organization otherOrganization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked, OrganizationUserType.Owner)] OrganizationUser organizationUser,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser orgUserOwnerFromDifferentOrg,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.PlanType = PlanType.EnterpriseAnnually2023;

        organizationUser.Email = null; // this is required to mock that the user as had already been confirmed before the revoke

        orgUserOwnerFromDifferentOrg.UserId = organizationUser.UserId;
        otherOrganization.Id = orgUserOwnerFromDifferentOrg.OrganizationId;
        otherOrganization.PlanType = PlanType.Free;

        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        organizationUserRepository
            .GetManyByUserAsync(organizationUser.UserId.Value)
            .Returns([orgUserOwnerFromDifferentOrg]);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetManyByUserIdAsync(organizationUser.UserId.Value)
            .Returns([otherOrganization]);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organizationUser.OrganizationId,
                    OrganizationUserStatus = OrganizationUserStatusType.Revoked,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(organizationUser.UserId.Value)
            .Returns(new SingleOrganizationPolicyRequirement([]));

        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Is<IEnumerable<Guid>>(i => i.Contains(organizationUser.UserId.Value)))
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)> { (organizationUser.UserId.Value, true) });

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await organizationUserRepository
            .Received(1)
            .RestoreAsync(organizationUser.Id,
                Arg.Is<OrganizationUserStatusType>(x => x != OrganizationUserStatusType.Revoked));
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_InvitedUserInFreeOrganization_Success(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.PlanType = PlanType.Free;
        organizationUser.UserId = null;
        organizationUser.Key = null;
        organizationUser.Status = OrganizationUserStatusType.Revoked;

        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, "");

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Invited);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_Restored);
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_StagedUserInFreeOrganization_Success(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // A staged user has no linked account (UserId == null) and its pre-revoke status is snapshotted
        // onto StatusNew by the revoke flow. It must skip the account-level policy checks in
        // CheckPoliciesBeforeRestoreAsync (which would otherwise dereference the null UserId).
        organization.PlanType = PlanType.Free;
        organizationUser.UserId = null;
        organizationUser.Key = null;
        organizationUser.Status = OrganizationUserStatusType.Revoked;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Staged;

        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, "");

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Staged);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_Restored);
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_PriorStatusStaged_NoAvailableSeats_DoesNotAddSeats(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.Seats = 1;
        SetupRevokedStagedMember(organizationUser);
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await sutProvider.GetDependency<IOrganizationService>()
            .DidNotReceiveWithAnyArgs()
            .AutoAddSeatsAsync(default!, default);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Staged);
    }

    [Theory]
    [BitAutoData(EventSystemUser.SCIM)]
    [BitAutoData(EventSystemUser.PublicApi)]
    public async Task RestoreUser_WithEventSystemUser_PriorStatusStaged_NoAvailableSeats_DoesNotAddSeats(
        EventSystemUser eventSystemUser,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.Seats = 1;
        SetupRevokedStagedMember(organizationUser);
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, eventSystemUser);

        await sutProvider.GetDependency<IOrganizationService>()
            .DidNotReceiveWithAnyArgs()
            .AutoAddSeatsAsync(default!, default);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Staged);
    }

    [Theory]
    [BitAutoData(OrganizationUserStatusTypeNew.Invited)]
    [BitAutoData(OrganizationUserStatusTypeNew.Accepted)]
    [BitAutoData(OrganizationUserStatusTypeNew.Confirmed)]
    public async Task RestoreUser_PriorStatusUsesSeat_NoAvailableSeats_AddsOneSeat(
        OrganizationUserStatusTypeNew priorStatus,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.Seats = 1;
        organization.UsePam = false;
        organization.PlanType = PlanType.EnterpriseAnnually;
        organizationUser.StatusNew = priorStatus;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await sutProvider.GetDependency<IOrganizationService>()
            .Received(1)
            .AutoAddSeatsAsync(organization, 1);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_NoAvailableSeats_AddsSeatsOnlyForMembersReturningToSeatUsingStatus(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser stagedMember,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser invitedMember,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.Seats = 1;
        organization.UsePam = false;
        organization.PlanType = PlanType.EnterpriseAnnually;
        var userService = Substitute.For<IUserService>();
        RestoreUser_Setup(organization, owner, stagedMember, sutProvider);
        SetupRevokedStagedMember(stagedMember);
        invitedMember.OrganizationId = organization.Id;
        invitedMember.StatusNew = OrganizationUserStatusTypeNew.Invited;
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([stagedMember, invitedMember]);

        var result = await sutProvider.Sut.RestoreUsersAsync(organization.Id, [stagedMember.Id, invitedMember.Id],
            owner.Id, userService, null);

        Assert.All(result, r => Assert.Empty(r.Item2));
        await sutProvider.GetDependency<IOrganizationService>()
            .Received(1)
            .AutoAddSeatsAsync(organization, 1);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_OnlyStagedMembers_NoAvailableSeats_DoesNotAddSeats(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser stagedMember1,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser stagedMember2,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.Seats = 1;
        organization.UsePam = false;
        var userService = Substitute.For<IUserService>();
        RestoreUser_Setup(organization, owner, stagedMember1, sutProvider);
        SetupRevokedStagedMember(stagedMember1);
        SetupRevokedStagedMember(stagedMember2);
        stagedMember2.OrganizationId = organization.Id;
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([stagedMember1, stagedMember2]);

        var result = await sutProvider.Sut.RestoreUsersAsync(organization.Id, [stagedMember1.Id, stagedMember2.Id],
            owner.Id, userService, null);

        Assert.All(result, r => Assert.Empty(r.Item2));
        await sutProvider.GetDependency<IOrganizationService>()
            .DidNotReceive()
            .AutoAddSeatsAsync(organization, Arg.Is<int>(seats => seats > 0));
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(stagedMember1.Id, OrganizationUserStatusType.Staged);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(stagedMember2.Id, OrganizationUserStatusType.Staged);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WithAutoConfirmPolicyEnabled_DeletesEmergencyAccess(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        organizationUser.Email = null;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        var user = new User { Id = organizationUser.UserId!.Value, Email = "test@bitwarden.com" };
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(organizationUser.UserId.Value).Returns(user);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([new PolicyDetails { OrganizationId = organization.Id }]));

        sutProvider.GetDependency<IAutomaticUserConfirmationPolicyEnforcementHandler>()
            .IsCompliantAsync(Arg.Any<AutomaticUserConfirmationPolicyEnforcementRequest>(), Arg.Any<AutomaticUserConfirmationPolicyRequirement>())
            .Returns(Valid(new AutomaticUserConfirmationPolicyEnforcementRequest(organization.Id, [organizationUser], user)));

        // Act
        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        // Assert
        await sutProvider.GetDependency<IDeleteEmergencyAccessCommand>()
            .Received(1)
            .DeleteAllByUserIdAsync(user.Id);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WithAutoConfirmPolicyNotEnabled_DoesNotDeleteEmergencyAccess(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        organizationUser.Email = null;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        var user = new User { Id = organizationUser.UserId!.Value, Email = "test@bitwarden.com" };
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(organizationUser.UserId.Value).Returns(user);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([]));

        sutProvider.GetDependency<IAutomaticUserConfirmationPolicyEnforcementHandler>()
            .IsCompliantAsync(Arg.Any<AutomaticUserConfirmationPolicyEnforcementRequest>(), Arg.Any<AutomaticUserConfirmationPolicyRequirement>())
            .Returns(Valid(new AutomaticUserConfirmationPolicyEnforcementRequest(organization.Id, [organizationUser], user)));

        // Act
        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        // Assert
        await sutProvider.GetDependency<IDeleteEmergencyAccessCommand>()
            .DidNotReceiveWithAnyArgs()
            .DeleteAllByUserIdAsync(Arg.Any<Guid>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WithAutoConfirmNonCompliant_DoesNotDeleteEmergencyAccess(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        organizationUser.Email = null;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        var user = new User { Id = organizationUser.UserId!.Value, Email = "test@bitwarden.com" };
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(organizationUser.UserId.Value).Returns(user);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([new PolicyDetails { OrganizationId = organization.Id }]));

        sutProvider.GetDependency<IAutomaticUserConfirmationPolicyEnforcementHandler>()
            .IsCompliantAsync(Arg.Any<AutomaticUserConfirmationPolicyEnforcementRequest>(), Arg.Any<AutomaticUserConfirmationPolicyRequirement>())
            .Returns(Invalid(
                new AutomaticUserConfirmationPolicyEnforcementRequest(organization.Id, [organizationUser], user),
                new UserCannotBelongToAnotherOrganization(user.Email)));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Contains(new UserCannotBeRestoredMemberOfAnotherOrg(user.Email).Message, exception.Message);
        await sutProvider.GetDependency<IDeleteEmergencyAccessCommand>()
            .DidNotReceiveWithAnyArgs()
            .DeleteAllByUserIdAsync(Arg.Any<Guid>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_Success(Organization organization,
    [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
    [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
    [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
    SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var eventService = sutProvider.GetDependency<IEventService>();
        var twoFactorIsEnabledQuery = sutProvider.GetDependency<ITwoFactorIsEnabledQuery>();
        var userService = Substitute.For<IUserService>();

        orgUser1.Email = orgUser2.Email = null; // Mock that users were previously confirmed
        orgUser1.OrganizationId = orgUser2.OrganizationId = organization.Id;
        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.Id) && ids.Contains(orgUser2.Id)))
            .Returns([orgUser1, orgUser2]);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        twoFactorIsEnabledQuery
            .TwoFactorIsEnabledAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.UserId!.Value) && ids.Contains(orgUser2.UserId!.Value)))
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>
            {
                (orgUser1.UserId!.Value, true),
                (orgUser2.UserId!.Value, false)
            });

        // Act
        var result = await sutProvider.Sut.RestoreUsersAsync(organization.Id, new[] { orgUser1.Id, orgUser2.Id }, owner.Id, userService, null);

        // Assert
        Assert.Equal(2, result.Count);
        Assert.All(result, r => Assert.Empty(r.Item2)); // No error messages
        await organizationUserRepository
            .Received(1)
            .RestoreAsync(orgUser1.Id, OrganizationUserStatusType.Confirmed);
        await organizationUserRepository
            .Received(1)
            .RestoreAsync(orgUser2.Id, OrganizationUserStatusType.Confirmed);
        await eventService.Received(1)
            .LogOrganizationUserEventAsync(orgUser1, EventType.OrganizationUser_Restored);
        await eventService.Received(1)
            .LogOrganizationUserEventAsync(orgUser2, EventType.OrganizationUser_Restored);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_RestoresToPriorStatusAndClearsRevocation(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        organization.PlanType = PlanType.EnterpriseAnnually;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        organizationUser.RevocationReason = RevocationReason.Manual;
        organizationUser.Email = null;
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(organizationUser.Id)))
            .Returns([organizationUser]);
        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>());

        var result = await sutProvider.Sut.RestoreUsersAsync(organization.Id, [organizationUser.Id], owner.Id,
            Substitute.For<IUserService>(), null);

        Assert.Empty(Assert.Single(result).Item2);
        Assert.Equal(OrganizationUserStatusType.Confirmed, organizationUser.Status);
        Assert.Null(organizationUser.StatusNew);
        Assert.Null(organizationUser.RevocationReason);
        await organizationUserRepository.Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Confirmed);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_CustomUserRestoreAdmin_ReturnsErrorForAdmin(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Custom)] OrganizationUser customUser,
        [OrganizationUser(OrganizationUserStatusType.Revoked, OrganizationUserType.Admin)] OrganizationUser adminUser,
        [OrganizationUser(OrganizationUserStatusType.Revoked, OrganizationUserType.User)] OrganizationUser regularUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, customUser, adminUser, sutProvider);
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var userService = Substitute.For<IUserService>();

        adminUser.Email = regularUser.Email = null;
        adminUser.OrganizationId = regularUser.OrganizationId = organization.Id;
        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(adminUser.Id) && ids.Contains(regularUser.Id)))
            .Returns([adminUser, regularUser]);

        // Act
        var result = await sutProvider.Sut.RestoreUsersAsync(organization.Id, [adminUser.Id, regularUser.Id], customUser.Id, userService, null);

        // Assert
        Assert.Equal(2, result.Count);
        var adminResult = result.Single(r => r.Item1.Id == adminUser.Id);
        var regularResult = result.Single(r => r.Item1.Id == regularUser.Id);
        Assert.Contains("custom users can not restore admins", adminResult.Item2.ToLowerInvariant());
        Assert.Empty(regularResult.Item2);

        await organizationUserRepository
            .DidNotReceive()
            .RestoreAsync(adminUser.Id, Arg.Any<OrganizationUserStatusType>());
        await organizationUserRepository
            .Received(1)
            .RestoreAsync(regularUser.Id, Arg.Any<OrganizationUserStatusType>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_With2FAPolicy_BlocksNonCompliantUser(Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser3,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);

        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var userRepository = sutProvider.GetDependency<IUserRepository>();
        var userService = Substitute.For<IUserService>();

        orgUser1.Email = orgUser2.Email = null;
        orgUser3.UserId = null;
        orgUser3.Key = null;
        orgUser1.OrganizationId = orgUser2.OrganizationId = orgUser3.OrganizationId = organization.Id;
        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.Id) && ids.Contains(orgUser2.Id) && ids.Contains(orgUser3.Id)))
            .Returns(new[] { orgUser1, orgUser2, orgUser3 });

        userRepository.GetByIdAsync(orgUser2.UserId!.Value).Returns(new User { Email = "test@example.com" });

        // Setup 2FA policy
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organization.Id,
                    OrganizationUserStatus = OrganizationUserStatusType.Revoked,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));

        // No SingleOrg policy
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new SingleOrganizationPolicyRequirement([]));

        // User1 has 2FA, User2 doesn't
        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.UserId!.Value) && ids.Contains(orgUser2.UserId!.Value)))
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>
            {
                (orgUser1.UserId!.Value, true),
                (orgUser2.UserId!.Value, false)
            });

        // Act
        var result = await sutProvider.Sut.RestoreUsersAsync(organization.Id, [orgUser1.Id, orgUser2.Id, orgUser3.Id], owner.Id, userService, null);

        // Assert
        Assert.Equal(3, result.Count);
        Assert.Empty(result[0].Item2); // First user should succeed
        Assert.Contains("two-step login", result[1].Item2); // Second user should fail
        Assert.Empty(result[2].Item2); // Third user should succeed
        await organizationUserRepository
            .Received(1)
            .RestoreAsync(orgUser1.Id, OrganizationUserStatusType.Confirmed);
        await organizationUserRepository
            .DidNotReceive()
            .RestoreAsync(orgUser2.Id, Arg.Any<OrganizationUserStatusType>());
        await organizationUserRepository
            .Received(1)
            .RestoreAsync(orgUser3.Id, OrganizationUserStatusType.Invited);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_UserOwnsAnotherFreeOrganization_BlocksOwnerUserFromBeingRestored(Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked, OrganizationUserType.Owner)] OrganizationUser orgUser1,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser3,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser orgUserFromOtherOrg,
        Organization otherOrganization,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var userRepository = sutProvider.GetDependency<IUserRepository>();
        var userService = Substitute.For<IUserService>();

        orgUser1.Email = orgUser2.Email = null;
        orgUser3.UserId = null;
        orgUser3.Key = null;
        orgUser1.OrganizationId = orgUser2.OrganizationId = orgUser3.OrganizationId = organization.Id;

        orgUserFromOtherOrg.UserId = orgUser1.UserId;
        otherOrganization.Id = orgUserFromOtherOrg.OrganizationId;
        otherOrganization.PlanType = PlanType.Free;

        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.Id) && ids.Contains(orgUser2.Id) && ids.Contains(orgUser3.Id)))
            .Returns([orgUser1, orgUser2, orgUser3]);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        userRepository.GetByIdAsync(orgUser2.UserId!.Value).Returns(new User { Email = "test@example.com" });

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyByManyUsersAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([orgUserFromOtherOrg]);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetManyByIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUserFromOtherOrg.OrganizationId)))
            .Returns([otherOrganization]);

        // Setup 2FA policy
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organization.Id,
                    OrganizationUserStatus = OrganizationUserStatusType.Revoked,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new SingleOrganizationPolicyRequirement([]));

        // User1 has 2FA, User2 doesn't
        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.UserId!.Value) && ids.Contains(orgUser2.UserId!.Value)))
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>
            {
                (orgUser1.UserId!.Value, true),
                (orgUser2.UserId!.Value, false)
            });

        // Act
        var result = await sutProvider.Sut.RestoreUsersAsync(organization.Id, [orgUser1.Id, orgUser2.Id, orgUser3.Id], owner.Id, userService, null);

        // Assert
        Assert.Equal(3, result.Count);
        Assert.Contains("owner", result[0].Item2); // Owner should fail
        await organizationUserRepository
            .DidNotReceive()
            .RestoreAsync(orgUser1.Id, OrganizationUserStatusType.Confirmed);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_UserOwnsAnotherFreeOrganizationButReactivatingOrgIsPaid_RestoresUser(Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked, OrganizationUserType.Owner)] OrganizationUser orgUser1,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser orgUserFromOtherOrg,
        Organization otherOrganization,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        organization.PlanType = PlanType.EnterpriseAnnually2023;

        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var userService = Substitute.For<IUserService>();

        orgUser1.OrganizationId = organization.Id;

        orgUserFromOtherOrg.UserId = orgUser1.UserId;

        otherOrganization.Id = orgUserFromOtherOrg.OrganizationId;
        otherOrganization.PlanType = PlanType.Free;

        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.Id)))
            .Returns([orgUser1]);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        organizationUserRepository
            .GetManyByManyUsersAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([orgUserFromOtherOrg]);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetManyByIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUserFromOtherOrg.OrganizationId)))
            .Returns([otherOrganization]);

        // Setup 2FA policy
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organization.Id,
                    OrganizationUserStatus = OrganizationUserStatusType.Revoked,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new SingleOrganizationPolicyRequirement([]));

        // User1 has 2FA
        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.UserId!.Value)))
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>
            {
                (orgUser1.UserId!.Value, true)
            });

        // Act
        var result = await sutProvider.Sut.RestoreUsersAsync(organization.Id, [orgUser1.Id], owner.Id, userService, null);

        // Assert
        Assert.Single(result);
        Assert.Equal(string.Empty, result[0].Item2);
        await organizationUserRepository
            .Received(1)
            .RestoreAsync(orgUser1.Id, Arg.Is<OrganizationUserStatusType>(x => x != OrganizationUserStatusType.Revoked));
    }

    [Theory]
    [BitAutoData]
    public async Task RestoreUsers_UserOwnsAnotherOrganizationButIsOnlyUserOfCurrentOrganization_UserShouldBeRestored(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked, OrganizationUserType.User)] OrganizationUser orgUser1,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser orgUserFromOtherOrg,
        Organization otherOrganization,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        organization.PlanType = PlanType.Free;

        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var userService = Substitute.For<IUserService>();

        orgUser1.OrganizationId = organization.Id;

        orgUserFromOtherOrg.UserId = orgUser1.UserId;

        otherOrganization.Id = orgUserFromOtherOrg.OrganizationId;
        otherOrganization.PlanType = PlanType.Free;

        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.Id)))
            .Returns([orgUser1]);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        organizationUserRepository
            .GetManyByManyUsersAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([orgUserFromOtherOrg]);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organization.Id,
                    OrganizationUserStatus = OrganizationUserStatusType.Revoked,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new SingleOrganizationPolicyRequirement([]));

        // Act
        var result = await sutProvider.Sut.RestoreUsersAsync(organization.Id, [orgUser1.Id], owner.Id, userService, null);

        Assert.Single(result);
        Assert.Equal(string.Empty, result[0].Item2);
        await organizationUserRepository
            .Received(1)
            .RestoreAsync(orgUser1.Id, Arg.Is<OrganizationUserStatusType>(x => x != OrganizationUserStatusType.Revoked));
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_MemberWithPrivilegedControls_ReservesOneSeat(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .Received(1)
            .RunAsync(organization, 1);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Confirmed);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_MemberWithPrivilegedControls_AtLimit_ThrowsSeatLimitMessage(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatLimitReachedError()));

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Equal(new PrivilegedControlsSeatLimitReachedError().Message, exception.Message);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_MemberWithPrivilegedControls_SelfHostedShortfall_ThrowsSelfHostMessage(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new CannotAutoscalePrivilegedControlsSeatsOnSelfHostError()));

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Equal(new CannotAutoscalePrivilegedControlsSeatsOnSelfHostError().Message, exception.Message);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_MemberWithPrivilegedControls_AtLimit_GivesBackThePasswordManagerSeatItBought(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 1;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        SetupAutoAddSeatsRaisesSeatCount(organization, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatLimitReachedError()));

        await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        var organizationService = sutProvider.GetDependency<IOrganizationService>();
        Received.InOrder(() =>
        {
            organizationService.AutoAddSeatsAsync(organization, 1);
            organizationService.AdjustSeatsAsync(organization.Id, -1);
        });
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_MemberWithPrivilegedControls_ReservationFails_GivesBackThePasswordManagerSeatAndThrowsBadRequest(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 1;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        SetupAutoAddSeatsRaisesSeatCount(organization, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(
                new PrivilegedControlsSeatExpansionFailedError("Stripe rejected the update."),
                new BadRequestException("Stripe rejected the update.")));

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Equal("Stripe rejected the update.", exception.Message);
        await sutProvider.GetDependency<IOrganizationService>().Received(1).AdjustSeatsAsync(organization.Id, -1);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_MemberWithPrivilegedControls_ReservationFailsUnexpectedly_GivesBackThePasswordManagerSeatAndThrowsWithTheOriginalFailure(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 1;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        SetupAutoAddSeatsRaisesSeatCount(organization, sutProvider);
        var failure = new TimeoutException("Stripe is unreachable.");
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatReservationUnexpectedError(), failure));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Same(failure, exception.InnerException);
        await sutProvider.GetDependency<IOrganizationService>().Received(1).AdjustSeatsAsync(organization.Id, -1);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_MemberWithPrivilegedControls_AtLimit_GivingBackTheSeatFails_StillThrowsSeatLimitMessage(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 1;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        SetupAutoAddSeatsRaisesSeatCount(organization, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatLimitReachedError()));
        sutProvider.GetDependency<IOrganizationService>()
            .AdjustSeatsAsync(organization.Id, -1)
            .ThrowsAsync(new GatewayException("Stripe is unavailable."));

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Equal(new PrivilegedControlsSeatLimitReachedError().Message, exception.Message);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_MemberWithPrivilegedControls_AtLimitWithFreePasswordManagerSeat_GivesNothingBack(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 5;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatLimitReachedError()));

        await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        await sutProvider.GetDependency<IOrganizationService>()
            .DidNotReceiveWithAnyArgs()
            .AdjustSeatsAsync(default, default);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_MemberWithPrivilegedControls_ValidationRejects_ThrowsItsMessageWithoutBuyingSeats(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 1;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);
        sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .RunAsync(organization, 1, 1)
            .Returns(new PrivilegedControlsSeatLimitReachedError());

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null));

        Assert.Equal(new PrivilegedControlsSeatLimitReachedError().Message, exception.Message);
        var organizationService = sutProvider.GetDependency<IOrganizationService>();
        await organizationService.DidNotReceiveWithAnyArgs().AutoAddSeatsAsync(default!, default);
        await organizationService.DidNotReceiveWithAnyArgs().AdjustSeatsAsync(default, default);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_MemberWithPrivilegedControls_NoFreePasswordManagerSeat_ValidatesWithOnePasswordManagerSeatAdded(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 1;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .Received(1)
            .RunAsync(organization, 1, 1);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_MemberWithPrivilegedControls_FreePasswordManagerSeat_ValidatesWithNoPasswordManagerSeatsAdded(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 5;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .Received(1)
            .RunAsync(organization, 1, 0);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Scim_MemberWithPrivilegedControls_DoesNotValidateUpFront(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, EventSystemUser.SCIM);

        await sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default, default);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_PublicApi_MemberWithPrivilegedControls_DoesNotValidateUpFront(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);
        sutProvider.GetDependency<ICountNewPamSeatsRequiredQuery>()
            .CountNewPamSeatsRequiredAsync(organization, 1)
            .Returns(0);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, EventSystemUser.PublicApi);

        await sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default, default);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Admin_PriorStatusStaged_DoesNotReserve(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Staged;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Scim_AtLimit_RestoresWithoutPrivilegedControlsAndSaves(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        organizationUser.Email = "member@example.com";
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatLimitReachedError()));

        await sutProvider.Sut.RestoreUserAsync(organizationUser, EventSystemUser.SCIM);

        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var sendSeatNeededEmailCommand = sutProvider.GetDependency<ISendPrivilegedControlsSeatNeededEmailCommand>();
        Received.InOrder(() =>
        {
            organizationUserRepository.ReplaceAsync(Arg.Is<OrganizationUser>(ou => ou.Id == organizationUser.Id && !ou.AccessPam));
            organizationUserRepository.RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Confirmed);
            sendSeatNeededEmailCommand.RunAsync(organization, "member@example.com");
        });
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Scim_SelfHostedShortfall_RestoresWithoutPrivilegedControlsOrEmail(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new CannotAutoscalePrivilegedControlsSeatsOnSelfHostError()));

        await sutProvider.Sut.RestoreUserAsync(organizationUser, EventSystemUser.SCIM);

        Assert.False(organizationUser.AccessPam);
        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Confirmed);
        await sutProvider.GetDependency<ISendPrivilegedControlsSeatNeededEmailCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default!);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Scim_AtLimit_LinkedMember_EmailsOwnersWithAccountEmail(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        User user,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        organizationUser.Email = null;
        organizationUser.UserId = user.Id;
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatLimitReachedError()));

        await sutProvider.Sut.RestoreUserAsync(organizationUser, EventSystemUser.SCIM);

        await sutProvider.GetDependency<ISendPrivilegedControlsSeatNeededEmailCommand>()
            .Received(1)
            .RunAsync(organization, user.Email);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Scim_ReservationFailed_RestoresWithoutPrivilegedControlsOrEmail(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(
                new PrivilegedControlsSeatReservationUnexpectedError(), new TimeoutException("Stripe is unreachable.")));

        await sutProvider.Sut.RestoreUserAsync(organizationUser, EventSystemUser.SCIM);

        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        await organizationUserRepository.Received(1)
            .ReplaceAsync(Arg.Is<OrganizationUser>(ou => ou.Id == organizationUser.Id && !ou.AccessPam));
        await organizationUserRepository.Received(1).RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Confirmed);
        await sutProvider.GetDependency<ISendPrivilegedControlsSeatNeededEmailCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default!);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_Scim_SeatAvailable_RestoresWithPrivilegedControls(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, EventSystemUser.SCIM);

        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>().Received(1).RunAsync(organization, 1);
        await organizationUserRepository.DidNotReceiveWithAnyArgs().ReplaceAsync(default!);
        await organizationUserRepository.Received(1).RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Confirmed);
        await sutProvider.GetDependency<ISendPrivilegedControlsSeatNeededEmailCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default!);
        Assert.True(organizationUser.AccessPam);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_PublicApi_MemberWithPrivilegedControls_AtLimit_ThrowsContactSalesMessageWithoutBuyingSeats(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 1;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);
        sutProvider.GetDependency<ICountNewPamSeatsRequiredQuery>()
            .CountNewPamSeatsRequiredAsync(organization, 1)
            .Returns(1);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, EventSystemUser.PublicApi));

        Assert.Equal(new NotEnoughPrivilegedControlsSeatsError().Message, exception.Message);
        await sutProvider.GetDependency<IOrganizationService>()
            .DidNotReceiveWithAnyArgs()
            .AutoAddSeatsAsync(default!, default);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_PublicApi_MemberWithPrivilegedControls_SelfHostedShortfall_ThrowsSelfHostMessage(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);
        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(true);
        sutProvider.GetDependency<ICountNewPamSeatsRequiredQuery>()
            .CountNewPamSeatsRequiredAsync(organization, 1)
            .Returns(1);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUserAsync(organizationUser, EventSystemUser.PublicApi));

        Assert.Equal(new CannotAutoscalePrivilegedControlsSeatsOnSelfHostError().Message, exception.Message);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_PublicApi_MemberWithPrivilegedControls_SeatAvailable_RestoresWithoutReserving(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organizationUser.AccessPam = true;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        RestoreUser_Setup(organization, null, organizationUser, sutProvider);
        sutProvider.GetDependency<ICountNewPamSeatsRequiredQuery>()
            .CountNewPamSeatsRequiredAsync(organization, 1)
            .Returns(0);

        await sutProvider.Sut.RestoreUserAsync(organizationUser, EventSystemUser.PublicApi);

        await sutProvider.GetDependency<ICountNewPamSeatsRequiredQuery>()
            .Received(1)
            .CountNewPamSeatsRequiredAsync(organization, 1);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .RestoreAsync(organizationUser.Id, OrganizationUserStatusType.Confirmed);
        Assert.True(organizationUser.AccessPam);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_Bulk_CountsOnlyRevokedMembersWithPrivilegedControlsReturningToSeatUsingStatus(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser confirmedWithPrivilegedControls,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser acceptedWithPrivilegedControls,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser invitedWithPrivilegedControls,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser stagedWithPrivilegedControls,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser confirmedWithoutPrivilegedControls,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        var userService = Substitute.For<IUserService>();
        RestoreUser_Setup(organization, owner, confirmedWithPrivilegedControls, sutProvider);
        confirmedWithPrivilegedControls.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        acceptedWithPrivilegedControls.StatusNew = OrganizationUserStatusTypeNew.Accepted;
        invitedWithPrivilegedControls.StatusNew = OrganizationUserStatusTypeNew.Invited;
        stagedWithPrivilegedControls.StatusNew = OrganizationUserStatusTypeNew.Staged;
        confirmedWithoutPrivilegedControls.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        OrganizationUser[] orgUsers = [confirmedWithPrivilegedControls, acceptedWithPrivilegedControls, invitedWithPrivilegedControls, stagedWithPrivilegedControls, confirmedWithoutPrivilegedControls];
        foreach (var orgUser in orgUsers)
        {
            orgUser.OrganizationId = organization.Id;
            orgUser.AccessPam = true;
        }
        confirmedWithoutPrivilegedControls.AccessPam = false;
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(orgUsers);

        await sutProvider.Sut.RestoreUsersAsync(organization.Id, orgUsers.Select(ou => ou.Id).ToList(), owner.Id, userService, null);

        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .Received(1)
            .RunAsync(organization, 3);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_Bulk_AtLimit_ThrowsBeforeRestoringAnyone(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        var userService = Substitute.For<IUserService>();
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        orgUser1.AccessPam = true;
        orgUser1.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([orgUser1]);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatLimitReachedError()));

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUsersAsync(organization.Id, [orgUser1.Id], owner.Id, userService, null));

        Assert.Equal(new PrivilegedControlsSeatLimitReachedError().Message, exception.Message);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .RestoreAsync(Arg.Any<Guid>(), Arg.Any<OrganizationUserStatusType>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_Bulk_AtLimit_GivesBackThePasswordManagerSeatsItBought(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 1;
        var userService = Substitute.For<IUserService>();
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        SetupAutoAddSeatsRaisesSeatCount(organization, sutProvider);
        OrganizationUser[] orgUsers = [orgUser1, orgUser2];
        foreach (var orgUser in orgUsers)
        {
            orgUser.OrganizationId = organization.Id;
            orgUser.AccessPam = true;
            orgUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        }
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(orgUsers);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 2)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatLimitReachedError()));

        await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUsersAsync(organization.Id, [orgUser1.Id, orgUser2.Id], owner.Id, userService, null));

        var organizationService = sutProvider.GetDependency<IOrganizationService>();
        Received.InOrder(() =>
        {
            organizationService.AutoAddSeatsAsync(organization, 2);
            organizationService.AdjustSeatsAsync(organization.Id, -2);
        });
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_Bulk_ReservationFailsUnexpectedly_GivesBackThePasswordManagerSeatsAndThrows(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 1;
        var userService = Substitute.For<IUserService>();
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        SetupAutoAddSeatsRaisesSeatCount(organization, sutProvider);
        orgUser1.AccessPam = true;
        orgUser1.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([orgUser1]);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(
                new PrivilegedControlsSeatReservationUnexpectedError(), new TimeoutException("Stripe is unreachable.")));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => sutProvider.Sut.RestoreUsersAsync(organization.Id, [orgUser1.Id], owner.Id, userService, null));

        await sutProvider.GetDependency<IOrganizationService>().Received(1).AdjustSeatsAsync(organization.Id, -1);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_Bulk_AtLimitWithFreePasswordManagerSeats_GivesNothingBack(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 5;
        var userService = Substitute.For<IUserService>();
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        orgUser1.AccessPam = true;
        orgUser1.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([orgUser1]);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatLimitReachedError()));

        await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUsersAsync(organization.Id, [orgUser1.Id], owner.Id, userService, null));

        await sutProvider.GetDependency<IOrganizationService>()
            .DidNotReceiveWithAnyArgs()
            .AdjustSeatsAsync(default, default);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_PrivilegedControlsMembers_ValidationRejects_ThrowsItsMessageWithoutBuyingSeats(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 1;
        var userService = Substitute.For<IUserService>();
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        OrganizationUser[] orgUsers = [orgUser1, orgUser2];
        foreach (var orgUser in orgUsers)
        {
            orgUser.OrganizationId = organization.Id;
            orgUser.AccessPam = true;
            orgUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        }
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(orgUsers);
        sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .RunAsync(organization, 2, 2)
            .Returns(new PrivilegedControlsSeatLimitReachedError());

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RestoreUsersAsync(organization.Id, [orgUser1.Id, orgUser2.Id], owner.Id, userService, null));

        Assert.Equal(new PrivilegedControlsSeatLimitReachedError().Message, exception.Message);
        await sutProvider.GetDependency<IOrganizationService>()
            .DidNotReceiveWithAnyArgs()
            .AutoAddSeatsAsync(default!, default);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_PrivilegedControlsMembers_ValidatesWithTheSeatsAboutToBeBought(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 1;
        var userService = Substitute.For<IUserService>();
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        OrganizationUser[] orgUsers = [orgUser1, orgUser2];
        foreach (var orgUser in orgUsers)
        {
            orgUser.OrganizationId = organization.Id;
            orgUser.AccessPam = true;
            orgUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        }
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(orgUsers);

        await sutProvider.Sut.RestoreUsersAsync(organization.Id, [orgUser1.Id, orgUser2.Id], owner.Id, userService, null);

        await sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .Received(1)
            .RunAsync(organization, 2, 2);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_PrivilegedControlsMembers_SpareSeats_ValidatesWithNoPasswordManagerSeatsAdded(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        organization.UsePam = true;
        organization.Seats = 10;
        var userService = Substitute.For<IUserService>();
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        OrganizationUser[] orgUsers = [orgUser1, orgUser2];
        foreach (var orgUser in orgUsers)
        {
            orgUser.OrganizationId = organization.Id;
            orgUser.AccessPam = true;
            orgUser.StatusNew = OrganizationUserStatusTypeNew.Confirmed;
        }
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(orgUsers);

        await sutProvider.Sut.RestoreUsersAsync(organization.Id, [orgUser1.Id, orgUser2.Id], owner.Id, userService, null);

        await sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .Received(1)
            .RunAsync(organization, 2, 0);
    }

    /// <summary>
    /// Raises the organization's seat count when seats are auto-added, as the real <see cref="IOrganizationService"/> does.
    /// </summary>
    private static void SetupAutoAddSeatsRaisesSeatCount(
        Organization organization,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        sutProvider.GetDependency<IOrganizationService>()
            .When(service => service.AutoAddSeatsAsync(organization, Arg.Is<int>(seats => seats > 0)))
            .Do(callInfo => organization.Seats += callInfo.ArgAt<int>(1));
    }

    /// <summary>
    /// Shapes a member as a revoked Staged member: no linked account, with Staged snapshotted onto StatusNew by revoke.
    /// </summary>
    private static void SetupRevokedStagedMember(OrganizationUser organizationUser)
    {
        organizationUser.UserId = null;
        organizationUser.Key = null;
        organizationUser.Status = OrganizationUserStatusType.Revoked;
        organizationUser.StatusNew = OrganizationUserStatusTypeNew.Staged;
    }

    private static void RestoreUser_Setup(
        Organization organization,
        OrganizationUser? requestingOrganizationUser,
        OrganizationUser targetOrganizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        if (requestingOrganizationUser != null)
        {
            requestingOrganizationUser.OrganizationId = organization.Id;
        }
        targetOrganizationUser.OrganizationId = organization.Id;

        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        organizationRepository.GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
        {
            Sponsored = 0,
            Users = 1
        });
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, Arg.Any<int>())
            .Returns(new PrivilegedControlsSeatReservationResult());

        sutProvider.GetDependency<ICurrentContext>().OrganizationOwner(organization.Id).Returns(requestingOrganizationUser != null && requestingOrganizationUser.Type is OrganizationUserType.Owner);
        sutProvider.GetDependency<ICurrentContext>().OrganizationAdmin(organization.Id).Returns(requestingOrganizationUser != null && requestingOrganizationUser.Type is OrganizationUserType.Owner or OrganizationUserType.Admin);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(requestingOrganizationUser != null && (requestingOrganizationUser.Type is OrganizationUserType.Owner or OrganizationUserType.Admin));

        // Setup default disabled OrganizationDataOwnershipPolicyRequirement for any user
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Disabled, []));

        // Setup default empty SingleOrganizationPolicyRequirement for any user
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SingleOrganizationPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new SingleOrganizationPolicyRequirement([]));

        // Setup default empty RequireTwoFactorPolicyRequirement for any user
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new RequireTwoFactorPolicyRequirement([]));

        // Setup default empty AutomaticUserConfirmationPolicyRequirement (no auto-confirm restrictions)
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(Arg.Any<Guid>())
            .Returns(new AutomaticUserConfirmationPolicyRequirement([]));

        sutProvider.GetDependency<IAutomaticUserConfirmationPolicyEnforcementHandler>()
            .IsCompliantAsync(Arg.Any<AutomaticUserConfirmationPolicyEnforcementRequest>(), Arg.Any<AutomaticUserConfirmationPolicyRequirement>())
            .Returns(Valid(new AutomaticUserConfirmationPolicyEnforcementRequest(targetOrganizationUser.OrganizationId, [], null!)));

        // Setup default user lookup — required when Email is null (previously-confirmed users reach
        // CheckPoliciesBeforeRestoreAsync, which calls userRepository.GetByIdAsync and uses user.Id).
        // Tests that need a specific User object override this after calling RestoreUser_Setup.
        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(Arg.Any<Guid>())
            .Returns(callInfo => new User { Id = callInfo.ArgAt<Guid>(0), Email = "test@example.com" });
    }

    private static void SetupOrganizationDataOwnershipPolicy(
        SutProvider<RestoreOrganizationUserCommand> sutProvider,
        Guid userId,
        Guid organizationId,
        OrganizationUserStatusType orgUserStatus,
        bool policyEnabled)
    {
        var policyDetails = policyEnabled
            ? new List<PolicyDetails>
              {
                  new()
                  {
                      OrganizationId = organizationId,
                      OrganizationUserId = Guid.NewGuid(),
                      OrganizationUserStatus = orgUserStatus,
                      PolicyType = PolicyType.OrganizationDataOwnership
                  }
              }
            : new List<PolicyDetails>();

        var policyRequirement = new OrganizationDataOwnershipPolicyRequirement(
            policyEnabled ? OrganizationDataOwnershipState.Enabled : OrganizationDataOwnershipState.Disabled,
            policyDetails);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(userId)
            .Returns(policyRequirement);
    }

    #region Single User Restore - Default Collection Tests

    [Theory, BitAutoData]
    public async Task RestoreUser_WithDataOwnershipPolicyEnabled_AndConfirmedUser_CreatesDefaultCollection(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        string defaultCollectionName,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        organizationUser.Email = null; // This causes user to restore to Confirmed status
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        SetupOrganizationDataOwnershipPolicy(
            sutProvider,
            organizationUser.UserId!.Value,
            organization.Id,
            OrganizationUserStatusType.Revoked,
            policyEnabled: true);

        // Act
        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, defaultCollectionName);

        // Assert
        await sutProvider.GetDependency<ICollectionRepository>()
            .Received(1)
            .CreateDefaultCollectionsAsync(
                organization.Id,
                Arg.Is<IEnumerable<Guid>>(ids => ids.Single() == organizationUser.Id),
                defaultCollectionName);
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WithDataOwnershipPolicyDisabled_DoesNotCreateDefaultCollection(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        string defaultCollectionName,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        organizationUser.Email = null; // This causes user to restore to Confirmed status
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        SetupOrganizationDataOwnershipPolicy(
            sutProvider,
            organizationUser.UserId!.Value,
            organization.Id,
            OrganizationUserStatusType.Revoked,
            policyEnabled: false);

        // Act
        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, defaultCollectionName);

        // Assert
        await sutProvider.GetDependency<ICollectionRepository>()
            .DidNotReceive()
            .CreateDefaultCollectionsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WithNullDefaultCollectionName_DoesNotCreateDefaultCollection(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        organizationUser.Email = null; // This causes user to restore to Confirmed status
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        SetupOrganizationDataOwnershipPolicy(
            sutProvider,
            organizationUser.UserId!.Value,
            organization.Id,
            OrganizationUserStatusType.Revoked,
            policyEnabled: true);

        // Act
        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, null);

        // Assert
        await sutProvider.GetDependency<ICollectionRepository>()
            .DidNotReceive()
            .CreateDefaultCollectionsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<string>());
    }

    [Theory]
    [BitAutoData("")]
    [BitAutoData("   ")]
    public async Task RestoreUser_WithEmptyOrWhitespaceDefaultCollectionName_DoesNotCreateDefaultCollection(
        string defaultCollectionName,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        organizationUser.Email = null; // This causes user to restore to Confirmed status
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        SetupOrganizationDataOwnershipPolicy(
            sutProvider,
            organizationUser.UserId!.Value,
            organization.Id,
            OrganizationUserStatusType.Revoked,
            policyEnabled: true);

        // Act
        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, defaultCollectionName);

        // Assert
        await sutProvider.GetDependency<ICollectionRepository>()
            .DidNotReceive()
            .CreateDefaultCollectionsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_UserRestoredToInvitedStatus_DoesNotCreateDefaultCollection(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        string defaultCollectionName,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        organization.PlanType = PlanType.EnterpriseAnnually; // Non-Free plan to avoid ownership check requiring UserId
        organizationUser.Email = "test@example.com"; // Non-null email means user restores to Invited status
        organizationUser.UserId = null; // User not linked to account yet
        organizationUser.Key = null;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        // Act
        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, defaultCollectionName);

        // Assert - User was restored to Invited status, so no collection should be created
        await sutProvider.GetDependency<ICollectionRepository>()
            .DidNotReceive()
            .CreateDefaultCollectionsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUser_WithNoUserId_DoesNotCreateDefaultCollection(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser organizationUser,
        string defaultCollectionName,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        organization.PlanType = PlanType.EnterpriseAnnually; // Non-Free plan to avoid ownership check requiring UserId
        organizationUser.UserId = null; // No linked user account
        organizationUser.Email = "test@example.com";
        organizationUser.Key = null;
        RestoreUser_Setup(organization, owner, organizationUser, sutProvider);

        // Act
        await sutProvider.Sut.RestoreUserAsync(organizationUser, owner.Id, defaultCollectionName);

        // Assert
        await sutProvider.GetDependency<ICollectionRepository>()
            .DidNotReceive()
            .CreateDefaultCollectionsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<string>());
    }

    #endregion

    #region Bulk User Restore - Default Collection Tests

    [Theory, BitAutoData]
    public async Task RestoreUsers_Bulk_WithDataOwnershipPolicy_CreatesCollectionsForEligibleUsers(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
        string defaultCollectionName,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var userService = Substitute.For<IUserService>();

        // orgUser1: Will restore to Confirmed (Email = null)
        orgUser1.Email = null;
        orgUser1.OrganizationId = organization.Id;

        // orgUser2: Will restore to Invited (Email not null)
        orgUser2.Email = "test@example.com";
        orgUser2.UserId = null;
        orgUser2.Key = null;
        orgUser2.OrganizationId = organization.Id;

        var orgUser1PolicyRequirement = new OrganizationDataOwnershipPolicyRequirement(
            OrganizationDataOwnershipState.Enabled,
            [new PolicyDetails { OrganizationId = organization.Id, OrganizationUserId = orgUser1.Id }]);

        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.Id) && ids.Contains(orgUser2.Id)))
            .Returns([orgUser1, orgUser2]);

        // Setup bulk policy query - returns org user IDs with policy enabled
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(
                Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.UserId.Value)))
            .Returns([(orgUser1.UserId!.Value, orgUser1PolicyRequirement)]);

        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>
            {
                (orgUser1.UserId!.Value, true)
            });

        // Act
        var result = await sutProvider.Sut.RestoreUsersAsync(
            organization.Id,
            [orgUser1.Id, orgUser2.Id],
            owner.Id,
            userService,
            defaultCollectionName);

        // Assert - Only orgUser1 should have a collection created (Confirmed with policy enabled)
        await sutProvider.GetDependency<ICollectionRepository>()
            .Received(1)
            .CreateDefaultCollectionsAsync(
                organization.Id,
                Arg.Is<IEnumerable<Guid>>(ids => ids.Single() == orgUser1.Id),
                defaultCollectionName);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_Bulk_WithMixedPolicyStates_OnlyCreatesForEnabledPolicy(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
        string defaultCollectionName,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var userService = Substitute.For<IUserService>();

        // Both users will restore to Confirmed
        orgUser1.Email = null;
        orgUser1.OrganizationId = organization.Id;
        orgUser2.Email = null;
        orgUser2.OrganizationId = organization.Id;

        var orgUser1PolicyRequirement = new OrganizationDataOwnershipPolicyRequirement(
            OrganizationDataOwnershipState.Enabled,
            [new PolicyDetails { OrganizationId = organization.Id, OrganizationUserId = orgUser1.Id }]);

        var orgUser2PolicyRequirement = new OrganizationDataOwnershipPolicyRequirement(
            OrganizationDataOwnershipState.Disabled, []);

        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.Id) && ids.Contains(orgUser2.Id)))
            .Returns([orgUser1, orgUser2]);

        // Setup bulk policy query - only orgUser1 has policy enabled
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(
                Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.UserId!.Value) && ids.Contains(orgUser2.UserId!.Value)))
            .Returns([(orgUser1.UserId!.Value, orgUser1PolicyRequirement), (orgUser2.UserId!.Value, orgUser2PolicyRequirement)]);

        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>
            {
                (orgUser1.UserId!.Value, true),
                (orgUser2.UserId!.Value, true)
            });

        // Act
        var result = await sutProvider.Sut.RestoreUsersAsync(
            organization.Id,
            [orgUser1.Id, orgUser2.Id],
            owner.Id,
            userService,
            defaultCollectionName);

        // Assert - Only orgUser1 should have a collection created (policy enabled)
        await sutProvider.GetDependency<ICollectionRepository>()
            .Received(1)
            .CreateDefaultCollectionsAsync(
                organization.Id,
                Arg.Is<IEnumerable<Guid>>(ids => ids.Single() == orgUser1.Id),
                defaultCollectionName);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsers_Bulk_WithNullCollectionName_DoesNotCreateAnyCollections(
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        [OrganizationUser(OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var userService = Substitute.For<IUserService>();

        // Both users will restore to Confirmed
        orgUser1.Email = null;
        orgUser1.OrganizationId = organization.Id;
        orgUser2.Email = null;
        orgUser2.OrganizationId = organization.Id;

        var orgUser1PolicyRequirement = new OrganizationDataOwnershipPolicyRequirement(
            OrganizationDataOwnershipState.Enabled,
            [new PolicyDetails { OrganizationId = organization.Id, OrganizationUserId = orgUser1.Id }]);

        var orgUser2PolicyRequirement = new OrganizationDataOwnershipPolicyRequirement(
            OrganizationDataOwnershipState.Enabled,
            [new PolicyDetails { OrganizationId = organization.Id, OrganizationUserId = orgUser2.Id }]);

        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.Id) && ids.Contains(orgUser2.Id)))
            .Returns([orgUser1, orgUser2]);

        // Setup bulk policy query - both users have policy enabled
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(
                Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.UserId!.Value) && ids.Contains(orgUser2.UserId!.Value)))
            .Returns([(orgUser1.UserId!.Value, orgUser1PolicyRequirement), (orgUser2.UserId!.Value, orgUser2PolicyRequirement)]);

        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>
            {
                (orgUser1.UserId!.Value, true),
                (orgUser2.UserId!.Value, true)
            });

        // Act
        var result = await sutProvider.Sut.RestoreUsersAsync(
            organization.Id,
            [orgUser1.Id, orgUser2.Id],
            owner.Id,
            userService,
            null); // Null collection name

        // Assert - No collections should be created
        await sutProvider.GetDependency<ICollectionRepository>()
            .DidNotReceive()
            .CreateDefaultCollectionsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<string>());
    }

    #endregion

    #region UseMyItems Tests

    [Theory, BitAutoData]
    public async Task RestoreUserAsync_UseMyItemsDisabled_DoesNotCreateCollection(
        Organization organization,
        [OrganizationUser(type: OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(status: OrganizationUserStatusType.Revoked)] OrganizationUser orgUser,
        string collectionName,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, owner, orgUser, sutProvider);
        organization.UseMyItems = false;

        // User will restore to Confirmed
        orgUser.Email = null;
        orgUser.OrganizationId = organization.Id;

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(orgUser.UserId!.Value)
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Enabled, []));

        // Act
        await sutProvider.Sut.RestoreUserAsync(orgUser, owner.Id, collectionName);

        // Assert - No collection should be created
        await sutProvider.GetDependency<ICollectionRepository>()
            .DidNotReceive()
            .CreateDefaultCollectionsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUserAsync_UseMyItemsEnabled_CreatesCollection(
        Organization organization,
        [OrganizationUser(type: OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(status: OrganizationUserStatusType.Revoked)] OrganizationUser orgUser,
        string collectionName,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, owner, orgUser, sutProvider);
        organization.UseMyItems = true;

        // User will restore to Confirmed
        orgUser.Email = null;
        orgUser.OrganizationId = organization.Id;

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(orgUser.UserId!.Value)
            .Returns(new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Enabled, []));

        // Act
        await sutProvider.Sut.RestoreUserAsync(orgUser, owner.Id, collectionName);

        // Assert - Collection should be created
        await sutProvider.GetDependency<ICollectionRepository>()
            .Received(1)
            .CreateDefaultCollectionsAsync(
                organization.Id,
                Arg.Is<IEnumerable<Guid>>(ids => ids.Single() == orgUser.Id),
                collectionName);
    }

    [Theory, BitAutoData]
    public async Task RestoreUsersAsync_UseMyItemsDisabled_DoesNotCreateCollections(
        Organization organization,
        [OrganizationUser(type: OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(status: OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        [OrganizationUser(status: OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
        string collectionName,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        organization.UseMyItems = false;

        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var userService = Substitute.For<IUserService>();

        // Both users will restore to Confirmed
        orgUser1.Email = null;
        orgUser1.OrganizationId = organization.Id;
        orgUser2.Email = null;
        orgUser2.OrganizationId = organization.Id;

        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.Id) && ids.Contains(orgUser2.Id)))
            .Returns([orgUser1, orgUser2]);

        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>
            {
                (orgUser1.UserId!.Value, true),
                (orgUser2.UserId!.Value, true)
            });

        // Act
        var result = await sutProvider.Sut.RestoreUsersAsync(
            organization.Id,
            [orgUser1.Id, orgUser2.Id],
            owner.Id,
            userService,
            collectionName);

        // Assert - No collections should be created
        await sutProvider.GetDependency<ICollectionRepository>()
            .DidNotReceive()
            .CreateDefaultCollectionsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task RestoreUsersAsync_UseMyItemsEnabled_CreatesCollections(
        Organization organization,
        [OrganizationUser(type: OrganizationUserType.Owner)] OrganizationUser owner,
        [OrganizationUser(status: OrganizationUserStatusType.Revoked)] OrganizationUser orgUser1,
        [OrganizationUser(status: OrganizationUserStatusType.Revoked)] OrganizationUser orgUser2,
        string collectionName,
        SutProvider<RestoreOrganizationUserCommand> sutProvider)
    {
        // Arrange
        RestoreUser_Setup(organization, owner, orgUser1, sutProvider);
        organization.UseMyItems = true;

        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var userService = Substitute.For<IUserService>();

        // Both users will restore to Confirmed
        orgUser1.Email = null;
        orgUser1.OrganizationId = organization.Id;
        orgUser2.Email = null;
        orgUser2.OrganizationId = organization.Id;

        organizationUserRepository
            .GetManyAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.Id) && ids.Contains(orgUser2.Id)))
            .Returns([orgUser1, orgUser2]);

        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<(Guid userId, bool twoFactorIsEnabled)>
            {
                (orgUser1.UserId!.Value, true),
                (orgUser2.UserId!.Value, true)
            });

        var policyDetails1 = new PolicyDetails
        {
            OrganizationId = organization.Id,
            OrganizationUserId = orgUser1.Id,
            IsProvider = false,
            OrganizationUserStatus = OrganizationUserStatusType.Confirmed,
            OrganizationUserType = orgUser1.Type,
            PolicyType = PolicyType.OrganizationDataOwnership
        };
        var policyDetails2 = new PolicyDetails
        {
            OrganizationId = organization.Id,
            OrganizationUserId = orgUser2.Id,
            IsProvider = false,
            OrganizationUserStatus = OrganizationUserStatusType.Confirmed,
            OrganizationUserType = orgUser2.Type,
            PolicyType = PolicyType.OrganizationDataOwnership
        };
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<OrganizationDataOwnershipPolicyRequirement>(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(orgUser1.UserId!.Value) && ids.Contains(orgUser2.UserId!.Value)))
            .Returns([
                (orgUser1.UserId!.Value, new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Enabled, [policyDetails1])),
                (orgUser2.UserId!.Value, new OrganizationDataOwnershipPolicyRequirement(OrganizationDataOwnershipState.Enabled, [policyDetails2]))
            ]);

        // Act
        var result = await sutProvider.Sut.RestoreUsersAsync(
            organization.Id,
            [orgUser1.Id, orgUser2.Id],
            owner.Id,
            userService,
            collectionName);

        // Assert - Collections should be created for both confirmed users
        await sutProvider.GetDependency<ICollectionRepository>()
            .Received(1)
            .CreateDefaultCollectionsAsync(
                organization.Id,
                Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == 2 && ids.Contains(orgUser1.Id) && ids.Contains(orgUser2.Id)),
                collectionName);
    }

    #endregion
}
