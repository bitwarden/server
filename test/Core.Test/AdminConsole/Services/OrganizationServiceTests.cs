using System.Text.Json;
using Bit.Core.AdminConsole.Entities.Provider;
using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Core.AdminConsole.Models.Business.Tokenables;
using Bit.Core.AdminConsole.OrganizationFeatures.Organizations.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers.Models;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Billing.Commands;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Organizations;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Billing.Organizations.Queries;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Schedules;
using Bit.Core.Context;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Business;
using Bit.Core.Models.Data;
using Bit.Core.Models.Data.Organizations.OrganizationUsers;
using Bit.Core.OrganizationFeatures.OrganizationSubscriptions.Interface;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Test.AutoFixture.OrganizationFixtures;
using Bit.Core.Test.AutoFixture.OrganizationUserFixtures;
using Bit.Core.Test.Billing.Mocks;
using Bit.Core.Tokens;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NSubstitute.ReturnsExtensions;
using Stripe;
using Xunit;
using Organization = Bit.Core.AdminConsole.Entities.Organization;
using OrganizationUser = Bit.Core.Entities.OrganizationUser;
using OrganizationUserInvite = Bit.Core.Models.Business.OrganizationUserInvite;

namespace Bit.Core.Test.Services;

[SutProviderCustomize]
public class OrganizationServiceTests
{
    private readonly IDataProtectorTokenFactory<OrgUserInviteTokenable> _orgUserInviteTokenDataFactory = new FakeDataProtectorTokenFactory<OrgUserInviteTokenable>();

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
         InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_NoEmails_Throws(Organization organization, OrganizationUser invitor,
        OrganizationUserInvite invite, SutProvider<OrganizationService> sutProvider)
    {
        invite.Emails = null;
        sutProvider.GetDependency<ICurrentContext>().OrganizationOwner(organization.Id).Returns(true);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) }));
    }

    [Theory]
    [OrganizationInviteCustomize, OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_DuplicateEmails_PassesWithoutDuplicates(Organization organization, OrganizationUser invitor,
                [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        OrganizationUserInvite invite, SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 100;

        // Setup FakeDataProtectorTokenFactory for creating new tokens - this must come first in order to avoid resetting mocks
        sutProvider.SetDependency(_orgUserInviteTokenDataFactory, "orgUserInviteTokenDataFactory");
        sutProvider.Create();

        invite.Emails = invite.Emails.Append(invite.Emails.First());
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICurrentContext>().OrganizationOwner(organization.Id).Returns(true);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        organizationUserRepository.GetManyByOrganizationAsync(organization.Id, OrganizationUserType.Owner)
            .Returns(new[] { owner });

        // Must set guids in order for dictionary of guids to not throw aggregate exceptions
        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);

        await sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) });

        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>().Received(1)
            .SendInvitesAsync(Arg.Is<SendInvitesRequest>(request =>
                request.Users.DistinctBy(x => x.Email).Count() == invite.Emails.Distinct().Count() &&
                request.Organization == organization));

    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.Admin,
        InvitorUserType = OrganizationUserType.Owner
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_NoOwner_Throws(Organization organization, OrganizationUser invitor,
        OrganizationUserInvite invite, SutProvider<OrganizationService> sutProvider)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICurrentContext>().OrganizationOwner(organization.Id).Returns(true);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) }));
        Assert.Contains("Organization must have at least one confirmed owner.", exception.Message);
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.Owner,
        InvitorUserType = OrganizationUserType.Admin
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_NonOwnerConfiguringOwner_Throws(Organization organization, OrganizationUserInvite invite,
        OrganizationUser invitor, SutProvider<OrganizationService> sutProvider)
    {
        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var currentContext = sutProvider.GetDependency<ICurrentContext>();

        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        currentContext.OrganizationAdmin(organization.Id).Returns(true);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) }));
        Assert.Contains("only an owner", exception.Message.ToLowerInvariant());
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.Custom,
        InvitorUserType = OrganizationUserType.User
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_NonAdminConfiguringAdmin_Throws(Organization organization, OrganizationUserInvite invite,
        OrganizationUser invitor, SutProvider<OrganizationService> sutProvider)
    {
        organization.UseCustomPermissions = true;

        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var currentContext = sutProvider.GetDependency<ICurrentContext>();

        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        currentContext.OrganizationUser(organization.Id).Returns(true);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) }));
        Assert.Contains("your account does not have permission to manage users", exception.Message.ToLowerInvariant());
    }

    /// <summary>
    /// Design approved the seat-count wording for the invite flow only, so the substitution happens here rather
    /// than in <see cref="OrganizationService.CanScaleAsync"/>. An inviter who can manage billing is told to raise
    /// the limit themselves; see
    /// <see cref="InviteUsers_AtSeatCap_WhenInviterCannotManageBilling_TellsThemToContactTheOwner"/> for the other
    /// branch. The seat cap and Seats differ so the assertion pins which number is reported.
    /// </summary>
    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_AtSeatCap_WhenInviterCanManageBilling_TellsThemToIncreaseTheSeatLimit(
        Organization organization, OrganizationUserInvite invite, OrganizationUser invitor,
        SutProvider<OrganizationService> sutProvider)
    {
        SetupSeatCapInvite(organization, invite, invitor, sutProvider, canManageBilling: true);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) }));

        Assert.Equal("Seat limit of 120 has been reached. Increase your seat limit to invite more members.",
            exception.Message);
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Admin
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_AtSeatCap_WhenInviterCannotManageBilling_TellsThemToContactTheOwner(
        Organization organization, OrganizationUserInvite invite, OrganizationUser invitor,
        SutProvider<OrganizationService> sutProvider)
    {
        SetupSeatCapInvite(organization, invite, invitor, sutProvider, canManageBilling: false);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) }));

        Assert.Equal("Seat limit of 120 has been reached. Contact your organization owner to increase the seat limit.",
            exception.Message);
    }

    /// <summary>
    /// Fills every seat and invites enough members to overshoot the autoscale cap, so the invite trips the seat
    /// limit guard in <see cref="OrganizationService.CanScaleAsync"/>.
    /// </summary>
    private static void SetupSeatCapInvite(Organization organization, OrganizationUserInvite invite,
        OrganizationUser invitor, SutProvider<OrganizationService> sutProvider, bool canManageBilling)
    {
        organization.Seats = 100;
        organization.MaxAutoscaleSeats = 120;
        invite.Emails = Enumerable.Range(0, 25).Select(i => $"invitee{i}@example.com").ToArray();

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Sponsored = 0, Users = 100 });
        sutProvider.GetDependency<IProviderRepository>().GetByOrganizationIdAsync(organization.Id).ReturnsNull();

        var currentContext = sutProvider.GetDependency<ICurrentContext>();
        currentContext.ManageUsers(organization.Id).Returns(true);
        currentContext.OrganizationOwner(organization.Id).Returns(true);
        currentContext.UserId.Returns(invitor.UserId);
        currentContext.EditSubscription(organization.Id).Returns(canManageBilling);
    }

    [Theory]
    [OrganizationInviteCustomize(
         InviteeUserType = OrganizationUserType.Custom,
         InvitorUserType = OrganizationUserType.Admin
     ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_WithCustomType_WhenUseCustomPermissionsIsFalse_Throws(Organization organization, OrganizationUserInvite invite,
        OrganizationUser invitor, SutProvider<OrganizationService> sutProvider)
    {
        organization.UseCustomPermissions = false;

        invite.Permissions = null;
        invitor.Status = OrganizationUserStatusType.Confirmed;
        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var currentContext = sutProvider.GetDependency<ICurrentContext>();

        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        organizationUserRepository.GetManyByOrganizationAsync(organization.Id, OrganizationUserType.Owner)
            .Returns(new[] { invitor });
        currentContext.OrganizationOwner(organization.Id).Returns(true);
        currentContext.ManageUsers(organization.Id).Returns(true);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) }));
        Assert.Contains("to enable custom permissions", exception.Message.ToLowerInvariant());
    }

    [Theory]
    [OrganizationInviteCustomize(
         InviteeUserType = OrganizationUserType.Custom,
         InvitorUserType = OrganizationUserType.Admin
     ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_WithCustomType_WhenUseCustomPermissionsIsTrue_Passes(Organization organization, OrganizationUserInvite invite,
        OrganizationUser invitor, SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 10;
        organization.UseCustomPermissions = true;

        invite.Permissions = null;
        invitor.Status = OrganizationUserStatusType.Confirmed;
        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var currentContext = sutProvider.GetDependency<ICurrentContext>();

        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IHasConfirmedOwnersExceptQuery>()
            .HasConfirmedOwnersExceptAsync(organization.Id, Arg.Any<IEnumerable<Guid>>())
            .Returns(true);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });

        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);

        currentContext.OrganizationOwner(organization.Id).Returns(true);
        currentContext.ManageUsers(organization.Id).Returns(true);

        await sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) });
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Admin)]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.User)]
    public async Task InviteUsers_WithNonCustomType_WhenUseCustomPermissionsIsFalse_Passes(OrganizationUserType inviteUserType, Organization organization, OrganizationUserInvite invite,
        OrganizationUser invitor, SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 10;
        organization.UseCustomPermissions = false;

        invite.Type = inviteUserType;
        invite.Permissions = null;
        invitor.Status = OrganizationUserStatusType.Confirmed;
        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var currentContext = sutProvider.GetDependency<ICurrentContext>();

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });

        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IHasConfirmedOwnersExceptQuery>()
            .HasConfirmedOwnersExceptAsync(organization.Id, Arg.Any<IEnumerable<Guid>>())
            .Returns(true);

        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);

        currentContext.OrganizationOwner(organization.Id).Returns(true);
        currentContext.ManageUsers(organization.Id).Returns(true);

        await sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) });
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Custom
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_CustomUserWithoutManageUsersConfiguringUser_Throws(Organization organization, OrganizationUserInvite invite,
        OrganizationUser invitor, SutProvider<OrganizationService> sutProvider)
    {
        invitor.Permissions = JsonSerializer.Serialize(new Permissions() { ManageUsers = false },
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            });

        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var currentContext = sutProvider.GetDependency<ICurrentContext>();

        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);
        currentContext.OrganizationCustom(organization.Id).Returns(true);
        currentContext.ManageUsers(organization.Id).Returns(false);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) }));
        Assert.Contains("account does not have permission", exception.Message.ToLowerInvariant());
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.Admin,
        InvitorUserType = OrganizationUserType.Custom
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_CustomUserConfiguringAdmin_Throws(Organization organization, OrganizationUserInvite invite,
        OrganizationUser invitor, SutProvider<OrganizationService> sutProvider)
    {
        invitor.Permissions = JsonSerializer.Serialize(new Permissions() { ManageUsers = true },
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            });

        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var currentContext = sutProvider.GetDependency<ICurrentContext>();
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        currentContext.OrganizationCustom(organization.Id).Returns(true);
        currentContext.ManageUsers(organization.Id).Returns(true);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) }));
        Assert.Contains("can not manage admins", exception.Message.ToLowerInvariant());
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_NoPermissionsObject_Passes(Organization organization, OrganizationUserInvite invite,
        OrganizationUser invitor, SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 100;

        invite.Permissions = null;
        invitor.Status = OrganizationUserStatusType.Confirmed;
        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var currentContext = sutProvider.GetDependency<ICurrentContext>();

        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IHasConfirmedOwnersExceptQuery>()
            .HasConfirmedOwnersExceptAsync(organization.Id, Arg.Any<IEnumerable<Guid>>())
            .Returns(true);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);

        currentContext.OrganizationOwner(organization.Id).Returns(true);
        currentContext.ManageUsers(organization.Id).Returns(true);

        await sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, new (OrganizationUserInvite, string)[] { (invite, null) });
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Custom
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_Passes(Organization organization, OrganizationUserInvite invite, string externalId,
        OrganizationUser invitor,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 100;

        // This method is only used to invite 1 user at a time
        invite.Emails = new[] { invite.Emails.First() };

        // Setup FakeDataProtectorTokenFactory for creating new tokens - this must come first in order to avoid resetting mocks
        sutProvider.SetDependency(_orgUserInviteTokenDataFactory, "orgUserInviteTokenDataFactory");
        sutProvider.Create();

        InviteUser_ArrangeCurrentContextPermissions(organization, sutProvider);

        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();

        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);

        // Mock tokenable factory to return a token that expires in 5 days
        // sutProvider.GetDependency<IOrgUserInviteTokenableFactory>()
        //     .CreateToken(Arg.Any<OrganizationUser>())
        //     .Returns(
        //         info => new OrgUserInviteTokenable(info.Arg<OrganizationUser>())
        //         {
        //             ExpirationDate = DateTime.UtcNow.Add(TimeSpan.FromDays(5))
        //         }
        //     );

        sutProvider.GetDependency<IHasConfirmedOwnersExceptQuery>()
            .HasConfirmedOwnersExceptAsync(organization.Id, Arg.Any<IEnumerable<Guid>>())
            .Returns(true);

        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);
        SetupOrgUserRepositoryCreateAsyncMock(organizationUserRepository);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        await sutProvider.Sut.InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId);

        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>().Received(1)
            .SendInvitesAsync(Arg.Is<SendInvitesRequest>(request =>
                request.Users.Length == 1 &&
                request.Organization == organization));

        await sutProvider.GetDependency<IEventService>().Received(1).LogOrganizationUserEventsAsync(Arg.Any<IEnumerable<(OrganizationUser, EventType, DateTime?)>>());
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Custom
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_InvitingMoreThanOneUser_Throws(Organization organization, OrganizationUserInvite invite, string externalId,
        OrganizationUser invitor,
        SutProvider<OrganizationService> sutProvider)
    {
        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));
        Assert.Contains("This method can only be used to invite a single user.", exception.Message);

        await sutProvider.GetDependency<IMailService>().DidNotReceiveWithAnyArgs()
            .SendOrganizationInviteEmailsAsync(default);
        await sutProvider.GetDependency<IEventService>().DidNotReceive()
            .LogOrganizationUserEventsAsync(Arg.Any<IEnumerable<(OrganizationUser, EventType, EventSystemUser, DateTime?)>>());
        await sutProvider.GetDependency<IEventService>().DidNotReceive()
            .LogOrganizationUserEventsAsync(Arg.Any<IEnumerable<(OrganizationUser, EventType, DateTime?)>>());
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Custom
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_UserAlreadyInvited_Throws(Organization organization, OrganizationUserInvite invite, string externalId,
        OrganizationUser invitor,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 100;

        // This method is only used to invite 1 user at a time
        invite.Emails = new[] { invite.Emails.First() };

        // The user has already been invited
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .SelectKnownEmailsAsync(organization.Id, Arg.Any<IEnumerable<string>>(), false)
            .Returns(new List<string> { invite.Emails.First() });

        // Setup FakeDataProtectorTokenFactory for creating new tokens - this must come first in order to avoid resetting mocks
        sutProvider.SetDependency(_orgUserInviteTokenDataFactory, "orgUserInviteTokenDataFactory");
        sutProvider.Create();

        InviteUser_ArrangeCurrentContextPermissions(organization, sutProvider);

        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();

        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);

        sutProvider.GetDependency<IHasConfirmedOwnersExceptQuery>()
            .HasConfirmedOwnersExceptAsync(organization.Id, Arg.Any<IEnumerable<Guid>>())
            .Returns(true);

        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);
        SetupOrgUserRepositoryCreateAsyncMock(organizationUserRepository);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));
        Assert.Contains("This user has already been invited", exception.Message);

        // SendOrganizationInvitesCommand and EventService are still called, but with no OrgUsers
        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>().Received(1)
            .SendInvitesAsync(Arg.Is<SendInvitesRequest>(info =>
                info.Organization == organization &&
                info.Users.Length == 0));
        await sutProvider.GetDependency<IEventService>().Received(1)
            .LogOrganizationUserEventsAsync(Arg.Is<IEnumerable<(OrganizationUser, EventType, DateTime?)>>(events => !events.Any()));
    }

    private void InviteUser_ArrangeCurrentContextPermissions(Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        var currentContext = sutProvider.GetDependency<ICurrentContext>();
        currentContext.ManageUsers(organization.Id).Returns(true);
        currentContext.AccessReports(organization.Id).Returns(true);
        currentContext.ManageGroups(organization.Id).Returns(true);
        currentContext.ManagePolicies(organization.Id).Returns(true);
        currentContext.ManageScim(organization.Id).Returns(true);
        currentContext.ManageSso(organization.Id).Returns(true);
        currentContext.AccessEventLogs(organization.Id).Returns(true);
        currentContext.AccessImportExport(organization.Id).Returns(true);
        currentContext.EditAnyCollection(organization.Id).Returns(true);
        currentContext.ManageResetPassword(organization.Id).Returns(true);
        currentContext.GetOrganization(organization.Id)
            .Returns(new CurrentContextOrganization()
            {
                Permissions = new Permissions
                {
                    CreateNewCollections = true,
                    DeleteAnyCollection = true
                }
            });
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Custom
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_Passes(Organization organization, IEnumerable<(OrganizationUserInvite invite, string externalId)> invites,
        OrganizationUser invitor,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 100;

        // Setup FakeDataProtectorTokenFactory for creating new tokens - this must come first in order to avoid resetting mocks
        sutProvider.SetDependency(_orgUserInviteTokenDataFactory, "orgUserInviteTokenDataFactory");
        sutProvider.Create();

        InviteUser_ArrangeCurrentContextPermissions(organization, sutProvider);

        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();

        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        sutProvider.GetDependency<IHasConfirmedOwnersExceptQuery>()
            .HasConfirmedOwnersExceptAsync(organization.Id, Arg.Any<IEnumerable<Guid>>())
            .Returns(true);

        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);
        SetupOrgUserRepositoryCreateAsyncMock(organizationUserRepository);

        await sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, invites);

        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>().Received(1)
            .SendInvitesAsync(Arg.Is<SendInvitesRequest>(info =>
                info.Organization == organization &&
                info.Users.Length == invites.SelectMany(x => x.invite.Emails).Distinct().Count()));

        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>().Received(1)
            .SendInvitesAsync(Arg.Is<SendInvitesRequest>(info =>
                info.Users.All(u =>
                    u.OrganizationId == organization.Id &&
                    u.Status == OrganizationUserStatusType.Invited &&
                    u.Email == u.Email!.ToLowerInvariant() &&
                    u.UserId == null &&
                    u.Key == null)));

        await sutProvider.GetDependency<IEventService>().Received(1).LogOrganizationUserEventsAsync(Arg.Any<IEnumerable<(OrganizationUser, EventType, DateTime?)>>());
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Custom
    ), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_WithEventSystemUser_Passes(Organization organization, EventSystemUser eventSystemUser, IEnumerable<(OrganizationUserInvite invite, string externalId)> invites,
        OrganizationUser invitor,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 100;

        // Setup FakeDataProtectorTokenFactory for creating new tokens - this must come first in order to avoid resetting mocks
        sutProvider.SetDependency(_orgUserInviteTokenDataFactory, "orgUserInviteTokenDataFactory");
        sutProvider.Create();

        invitor.Permissions = JsonSerializer.Serialize(new Permissions() { ManageUsers = true },
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            });
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        var currentContext = sutProvider.GetDependency<ICurrentContext>();

        organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IHasConfirmedOwnersExceptQuery>()
            .HasConfirmedOwnersExceptAsync(organization.Id, Arg.Any<IEnumerable<Guid>>())
            .Returns(true);

        SetupOrgUserRepositoryCreateAsyncMock(organizationUserRepository);
        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);

        currentContext.ManageUsers(organization.Id).Returns(true);

        await sutProvider.Sut.InviteUsersAsync(organization.Id, invitingUserId: null, eventSystemUser, invites);

        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>().Received(1)
            .SendInvitesAsync(Arg.Is<SendInvitesRequest>(info =>
                info.Users.Length == invites.SelectMany(i => i.invite.Emails).Count() &&
                info.Organization == organization));

        await sutProvider.GetDependency<IEventService>().Received(1).LogOrganizationUserEventsAsync(Arg.Any<IEnumerable<(OrganizationUser, EventType, EventSystemUser, DateTime?)>>());
    }

    [Theory, BitAutoData, OrganizationCustomize, OrganizationInviteCustomize]
    public async Task InviteUsers_WithSecretsManager_Passes(Organization organization,
        IEnumerable<(OrganizationUserInvite invite, string externalId)> invites,
        OrganizationUser savingUser, SutProvider<OrganizationService> sutProvider)
    {
        organization.PlanType = PlanType.EnterpriseAnnually;
        InviteUserHelper_ArrangeValidPermissions(organization, savingUser, sutProvider);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });

        // Set up some invites to grant access to SM
        invites.First().invite.AccessSecretsManager = true;
        var invitedSmUsers = invites.First().invite.Emails.Count();
        foreach (var (invite, externalId) in invites.Skip(1))
        {
            invite.AccessSecretsManager = false;
        }

        // Assume we need to add seats for all invited SM users
        sutProvider.GetDependency<ICountNewSmSeatsRequiredQuery>()
            .CountNewSmSeatsRequiredAsync(organization.Id, invitedSmUsers).Returns(invitedSmUsers);

        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);
        SetupOrgUserRepositoryCreateAsyncMock(organizationUserRepository);

        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType).Returns(MockPlans.Get(organization.PlanType));

        await sutProvider.Sut.InviteUsersAsync(organization.Id, savingUser.Id, systemUser: null, invites);

        await sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>().Received(1)
            .UpdateSubscriptionAsync(Arg.Is<SecretsManagerSubscriptionUpdate>(update =>
                update.SmSeats == organization.SmSeats + invitedSmUsers &&
                !update.SmServiceAccountsChanged &&
                !update.MaxAutoscaleSmSeatsChanged &&
                !update.MaxAutoscaleSmSeatsChanged));
    }

    [Theory, BitAutoData, OrganizationCustomize, OrganizationInviteCustomize]
    public async Task InviteUsers_WithSecretsManager_WhenErrorIsThrown_RevertsAutoscaling(Organization organization,
        IEnumerable<(OrganizationUserInvite invite, string externalId)> invites,
        OrganizationUser savingUser, SutProvider<OrganizationService> sutProvider)
    {
        var initialSmSeats = organization.SmSeats;
        InviteUserHelper_ArrangeValidPermissions(organization, savingUser, sutProvider);

        // Set up some invites to grant access to SM
        invites.First().invite.AccessSecretsManager = true;
        var invitedSmUsers = invites.First().invite.Emails.Count();
        foreach (var (invite, externalId) in invites.Skip(1))
        {
            invite.AccessSecretsManager = false;
        }

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });

        // Assume we need to add seats for all invited SM users
        sutProvider.GetDependency<ICountNewSmSeatsRequiredQuery>()
            .CountNewSmSeatsRequiredAsync(organization.Id, invitedSmUsers).Returns(invitedSmUsers);

        // Mock SecretsManagerSubscriptionUpdateCommand to actually change the organization's subscription in memory
        sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>()
            .UpdateSubscriptionAsync(Arg.Any<SecretsManagerSubscriptionUpdate>())
            .ReturnsForAnyArgs(Task.FromResult(0)).AndDoes(x => organization.SmSeats += invitedSmUsers);

        sutProvider.GetDependency<ISendOrganizationInvitesCommand>()
            .SendInvitesAsync(Arg.Any<SendInvitesRequest>()).ThrowsAsync<Exception>();

        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));

        await Assert.ThrowsAsync<AggregateException>(async () =>
            await sutProvider.Sut.InviteUsersAsync(organization.Id, savingUser.Id, systemUser: null, invites));

        // OrgUser is reverted
        // Note: we don't know what their guids are so comparing length is the best we can do
        var invitedEmails = invites.SelectMany(i => i.invite.Emails);
        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1).DeleteManyAsync(
            Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == invitedEmails.Count()));

        Received.InOrder(() =>
        {
            // Initial autoscaling
            sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>()
                .UpdateSubscriptionAsync(Arg.Is<SecretsManagerSubscriptionUpdate>(update =>
                    update.SmSeats == initialSmSeats + invitedSmUsers &&
                    !update.SmServiceAccountsChanged &&
                    !update.MaxAutoscaleSmSeatsChanged &&
                    !update.MaxAutoscaleSmSeatsChanged));

            // Revert autoscaling
            sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>()
                .UpdateSubscriptionAsync(Arg.Is<SecretsManagerSubscriptionUpdate>(update =>
                    update.SmSeats == initialSmSeats &&
                    !update.SmServiceAccountsChanged &&
                    !update.MaxAutoscaleSmSeatsChanged &&
                    !update.MaxAutoscaleSmSeatsChanged));
        });
    }

    private void InviteUserHelper_ArrangeValidPermissions(Organization organization, OrganizationUser savingUser,
    SutProvider<OrganizationService> sutProvider)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICurrentContext>().OrganizationOwner(organization.Id).Returns(true);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);
    }

    [Theory]
    [PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually)]
    [BitAutoData("Cannot set max seat autoscaling below seat count", 1, 0, 2, 2)]
    [BitAutoData("Cannot set max seat autoscaling below seat count", 4, -1, 6, 6)]
    public async Task Enterprise_UpdateMaxSeatAutoscaling_BadInputThrows(string expectedMessage,
        int? maxAutoscaleSeats, int seatAdjustment, int? currentSeats, int? currentMaxAutoscaleSeats,
        Organization organization, SutProvider<OrganizationService> sutProvider)
        => await UpdateSubscription_BadInputThrows(expectedMessage, maxAutoscaleSeats, seatAdjustment, currentSeats,
            currentMaxAutoscaleSeats, organization, sutProvider);
    [Theory]
    [FreeOrganizationCustomize]
    [BitAutoData("Your plan does not allow seat autoscaling", 10, 0, null, null)]
    public async Task Free_UpdateMaxSeatAutoscaling_BadInputThrows(string expectedMessage,
        int? maxAutoscaleSeats, int seatAdjustment, int? currentSeats, int? currentMaxAutoscaleSeats,
        Organization organization, SutProvider<OrganizationService> sutProvider)
        => await UpdateSubscription_BadInputThrows(expectedMessage, maxAutoscaleSeats, seatAdjustment, currentSeats,
            currentMaxAutoscaleSeats, organization, sutProvider);

    private async Task UpdateSubscription_BadInputThrows(string expectedMessage,
        int? maxAutoscaleSeats, int seatAdjustment, int? currentSeats, int? currentMaxAutoscaleSeats,
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = currentSeats;
        organization.MaxAutoscaleSeats = currentMaxAutoscaleSeats;
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);

        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.UpdateSubscription(organization.Id,
            seatAdjustment, maxAutoscaleSeats));

        Assert.Contains(expectedMessage, exception.Message);
    }

    [Theory, BitAutoData]
    public async Task UpdateSubscription_NoOrganization_Throws(Guid organizationId, SutProvider<OrganizationService> sutProvider)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organizationId).Returns((Organization)null);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.UpdateSubscription(organizationId, 0, null));
    }

    [Theory, SecretsManagerOrganizationCustomize]
    [BitAutoData("You cannot have more Secrets Manager seats than Password Manager seats.", -1)]
    public async Task UpdateSubscription_PmSeatAdjustmentLessThanSmSeats_Throws(string expectedMessage,
        int seatAdjustment, Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 100;
        organization.SmSeats = 100;

        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id).Returns(new OrganizationSeatCounts
            {
                Sponsored = 0,
                Users = 1
            });
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);

        var actual = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.UpdateSubscription(organization.Id, seatAdjustment, null));
        Assert.Contains(expectedMessage, actual.Message);
    }

    [Theory, PaidOrganizationCustomize]
    [BitAutoData(0, 100, null, true, "")]
    [BitAutoData(0, 100, 100, true, "")]
    [BitAutoData(0, null, 100, true, "")]
    [BitAutoData(1, 100, null, true, "")]
    [BitAutoData(1, 100, 100, false, "Seat limit has been reached.")]
    [BitAutoData(25, 100, 120, false, "Seat limit has been reached.")]
    public async Task CanScaleAsync(int seatsToAdd, int? currentSeats, int? maxAutoscaleSeats,
        bool expectedResult, string expectedFailureMessage, Organization organization,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = currentSeats;
        organization.MaxAutoscaleSeats = maxAutoscaleSeats;
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);
        sutProvider.GetDependency<IProviderRepository>().GetByOrganizationIdAsync(organization.Id).ReturnsNull();

        var (result, failureMessage) = await sutProvider.Sut.CanScaleAsync(organization, seatsToAdd);

        if (expectedFailureMessage == string.Empty)
        {
            Assert.Empty(failureMessage);
        }
        else
        {
            Assert.Contains(expectedFailureMessage, failureMessage);
        }
        Assert.Equal(expectedResult, result);
    }

    /// <summary>
    /// The seat-count wording was approved for the invite flow only. <see cref="OrganizationService.CanScaleAsync"/>
    /// also backs member restore, Families sponsorship and SSO just-in-time provisioning, so it must stay neutral
    /// and must not consult billing permissions.
    /// </summary>
    [Theory, PaidOrganizationCustomize, BitAutoData]
    public async Task CanScaleAsync_AtSeatCap_ReturnsTheFlowNeutralMessageWithoutConsultingBillingPermissions(
        Guid callingUserId,
        Organization organization,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 100;
        organization.MaxAutoscaleSeats = 120;
        sutProvider.GetDependency<IProviderRepository>().GetByOrganizationIdAsync(organization.Id).ReturnsNull();
        sutProvider.GetDependency<ICurrentContext>().UserId.Returns(callingUserId);
        sutProvider.GetDependency<ICurrentContext>().EditSubscription(organization.Id).Returns(true);

        var (result, failureMessage) = await sutProvider.Sut.CanScaleAsync(organization, 25);

        Assert.False(result);
        Assert.Equal(OrganizationService.SeatLimitHasBeenReachedMessage, failureMessage);
        Assert.DoesNotContain("invite more members", failureMessage);
        await sutProvider.GetDependency<ICurrentContext>().DidNotReceive().EditSubscription(Arg.Any<Guid>());
    }

    [Theory, PaidOrganizationCustomize, BitAutoData]
    public async Task CanScaleAsync_FailsOnSelfHosted(Organization organization,
        SutProvider<OrganizationService> sutProvider)
    {
        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(true);
        var (result, failureMessage) = await sutProvider.Sut.CanScaleAsync(organization, 10);

        Assert.False(result);
        Assert.Contains("Cannot autoscale on self-hosted instance", failureMessage);
    }

    [Theory, PaidOrganizationCustomize, BitAutoData]
    public async Task CanScaleAsync_FailsOnResellerManagedOrganization(
        Organization organization,
        SutProvider<OrganizationService> sutProvider)
    {
        var provider = new Provider
        {
            Enabled = true,
            Type = ProviderType.Reseller
        };

        sutProvider.GetDependency<IProviderRepository>().GetByOrganizationIdAsync(organization.Id).Returns(provider);

        var (result, failureMessage) = await sutProvider.Sut.CanScaleAsync(organization, 10);

        Assert.False(result);
        Assert.Contains("Seat limit has been reached. Contact your provider to purchase additional seats.", failureMessage);
    }


    [Theory]
    [BitAutoData(PlanType.TeamsAnnually)]
    [BitAutoData(PlanType.TeamsMonthly)]
    [BitAutoData(PlanType.TeamsStarter)]
    [BitAutoData(PlanType.EnterpriseAnnually)]
    [BitAutoData(PlanType.EnterpriseMonthly)]
    public void ValidateSecretsManagerPlan_ThrowsException_WhenNoSecretsManagerSeats(PlanType planType, SutProvider<OrganizationService> sutProvider)
    {
        var plan = MockPlans.Get(planType);
        var signup = new OrganizationUpgrade
        {
            UseSecretsManager = true,
            AdditionalSmSeats = 0,
            AdditionalServiceAccounts = 5,
            AdditionalSeats = 2
        };

        var exception = Assert.Throws<BadRequestException>(() => sutProvider.Sut.ValidateSecretsManagerPlan(plan, signup));
        Assert.Contains("You do not have any Secrets Manager seats!", exception.Message);
    }

    [Theory]
    [BitAutoData(PlanType.Free)]
    public void ValidateSecretsManagerPlan_ThrowsException_WhenSubtractingSeats(PlanType planType, SutProvider<OrganizationService> sutProvider)
    {
        var plan = MockPlans.Get(planType);
        var signup = new OrganizationUpgrade
        {
            UseSecretsManager = true,
            AdditionalSmSeats = -1,
            AdditionalServiceAccounts = 5
        };
        var exception = Assert.Throws<BadRequestException>(() => sutProvider.Sut.ValidateSecretsManagerPlan(plan, signup));
        Assert.Contains("You can't subtract Secrets Manager seats!", exception.Message);
    }

    [Theory]
    [BitAutoData(PlanType.Free)]
    public void ValidateSecretsManagerPlan_ThrowsException_WhenPlanDoesNotAllowAdditionalServiceAccounts(
        PlanType planType,
        SutProvider<OrganizationService> sutProvider)
    {
        var plan = MockPlans.Get(planType);
        var signup = new OrganizationUpgrade
        {
            UseSecretsManager = true,
            AdditionalSmSeats = 2,
            AdditionalServiceAccounts = 5,
            AdditionalSeats = 3
        };
        var exception = Assert.Throws<BadRequestException>(() => sutProvider.Sut.ValidateSecretsManagerPlan(plan, signup));
        Assert.Contains("Plan does not allow additional Machine Accounts.", exception.Message);
    }

    [Theory]
    [BitAutoData(PlanType.TeamsAnnually)]
    [BitAutoData(PlanType.TeamsMonthly)]
    [BitAutoData(PlanType.EnterpriseAnnually)]
    [BitAutoData(PlanType.EnterpriseMonthly)]
    public void ValidateSecretsManagerPlan_ThrowsException_WhenMoreSeatsThanPasswordManagerSeats(PlanType planType, SutProvider<OrganizationService> sutProvider)
    {
        var plan = MockPlans.Get(planType);
        var signup = new OrganizationUpgrade
        {
            UseSecretsManager = true,
            AdditionalSmSeats = 4,
            AdditionalServiceAccounts = 5,
            AdditionalSeats = 3
        };
        var exception = Assert.Throws<BadRequestException>(() => sutProvider.Sut.ValidateSecretsManagerPlan(plan, signup));
        Assert.Contains("You cannot have more Secrets Manager seats than Password Manager seats.", exception.Message);
    }

    [Theory]
    [BitAutoData(PlanType.TeamsAnnually)]
    [BitAutoData(PlanType.TeamsMonthly)]
    [BitAutoData(PlanType.TeamsStarter)]
    [BitAutoData(PlanType.EnterpriseAnnually)]
    [BitAutoData(PlanType.EnterpriseMonthly)]
    public void ValidateSecretsManagerPlan_ThrowsException_WhenSubtractingServiceAccounts(
        PlanType planType,
        SutProvider<OrganizationService> sutProvider)
    {
        var plan = MockPlans.Get(planType);
        var signup = new OrganizationUpgrade
        {
            UseSecretsManager = true,
            AdditionalSmSeats = 4,
            AdditionalServiceAccounts = -5,
            AdditionalSeats = 5
        };
        var exception = Assert.Throws<BadRequestException>(() => sutProvider.Sut.ValidateSecretsManagerPlan(plan, signup));
        Assert.Contains("You can't subtract Machine Accounts!", exception.Message);
    }

    [Theory]
    [BitAutoData(PlanType.Free)]
    public void ValidateSecretsManagerPlan_ThrowsException_WhenPlanDoesNotAllowAdditionalUsers(
        PlanType planType,
        SutProvider<OrganizationService> sutProvider)
    {
        var plan = MockPlans.Get(planType);
        var signup = new OrganizationUpgrade
        {
            UseSecretsManager = true,
            AdditionalSmSeats = 2,
            AdditionalServiceAccounts = 0,
            AdditionalSeats = 5
        };
        var exception = Assert.Throws<BadRequestException>(() => sutProvider.Sut.ValidateSecretsManagerPlan(plan, signup));
        Assert.Contains("Plan does not allow additional users.", exception.Message);
    }

    [Theory]
    [BitAutoData(PlanType.TeamsAnnually)]
    [BitAutoData(PlanType.TeamsMonthly)]
    [BitAutoData(PlanType.TeamsStarter)]
    [BitAutoData(PlanType.EnterpriseAnnually)]
    [BitAutoData(PlanType.EnterpriseMonthly)]
    public void ValidateSecretsManagerPlan_ValidPlan_NoExceptionThrown(
        PlanType planType,
        SutProvider<OrganizationService> sutProvider)
    {
        var plan = MockPlans.Get(planType);
        var signup = new OrganizationUpgrade
        {
            UseSecretsManager = true,
            AdditionalSmSeats = 2,
            AdditionalServiceAccounts = 0,
            AdditionalSeats = 4
        };

        sutProvider.Sut.ValidateSecretsManagerPlan(plan, signup);
    }

    [Theory]
    [OrganizationInviteCustomize(
         InviteeUserType = OrganizationUserType.Custom,
         InvitorUserType = OrganizationUserType.Custom
     ), BitAutoData]
    public async Task ValidateOrganizationUserUpdatePermissions_WithCustomPermission_WhenSavingUserHasCustomPermission_Passes(
        CurrentContextOrganization organization,
        OrganizationUserInvite organizationUserInvite,
        SutProvider<OrganizationService> sutProvider)
    {
        var invitePermissions = new Permissions { AccessReports = true };
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);
        sutProvider.GetDependency<ICurrentContext>().AccessReports(organization.Id).Returns(true);

        await sutProvider.Sut.ValidateOrganizationUserUpdatePermissions(organization.Id, organizationUserInvite.Type.Value, null, invitePermissions);
    }

    [Theory]
    [OrganizationInviteCustomize(
         InviteeUserType = OrganizationUserType.Owner,
         InvitorUserType = OrganizationUserType.Admin
     ), BitAutoData]
    public async Task ValidateOrganizationUserUpdatePermissions_WithAdminAddingOwner_Throws(
        Guid organizationId,
        OrganizationUserInvite organizationUserInvite,
        SutProvider<OrganizationService> sutProvider)
    {
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateOrganizationUserUpdatePermissions(organizationId, organizationUserInvite.Type.Value, null, organizationUserInvite.Permissions));

        Assert.Contains("only an owner can configure another owner's account.", exception.Message.ToLowerInvariant());
    }

    [Theory]
    [OrganizationInviteCustomize(
        InviteeUserType = OrganizationUserType.Admin,
        InvitorUserType = OrganizationUserType.Owner
    ), BitAutoData]
    public async Task ValidateOrganizationUserUpdatePermissions_WithoutManageUsersPermission_Throws(
        Guid organizationId,
        OrganizationUserInvite organizationUserInvite,
        SutProvider<OrganizationService> sutProvider)
    {
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateOrganizationUserUpdatePermissions(organizationId, organizationUserInvite.Type.Value, null, organizationUserInvite.Permissions));

        Assert.Contains("your account does not have permission to manage users.", exception.Message.ToLowerInvariant());
    }

    [Theory]
    [OrganizationInviteCustomize(
         InviteeUserType = OrganizationUserType.Admin,
         InvitorUserType = OrganizationUserType.Custom
     ), BitAutoData]
    public async Task ValidateOrganizationUserUpdatePermissions_WithCustomAddingAdmin_Throws(
        Guid organizationId,
        OrganizationUserInvite organizationUserInvite,
        SutProvider<OrganizationService> sutProvider)
    {
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organizationId).Returns(true);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateOrganizationUserUpdatePermissions(organizationId, organizationUserInvite.Type.Value, null, organizationUserInvite.Permissions));

        Assert.Contains("custom users can not manage admins or owners.", exception.Message.ToLowerInvariant());
    }

    [Theory, BitAutoData]
    public async Task ValidateOrganizationUserUpdatePermissions_WithManageAccessRules_WhenSavingUserHasManageAccessRules_Passes(
        CurrentContextOrganization organization,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.Permissions = new Permissions { ManageAccessRules = true };
        var invitePermissions = new Permissions { ManageAccessRules = true };
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);

        await sutProvider.Sut.ValidateOrganizationUserUpdatePermissions(organization.Id, OrganizationUserType.Custom, null, invitePermissions);
    }

    [Theory, BitAutoData]
    public async Task ValidateOrganizationUserUpdatePermissions_WithManageAccessRules_WhenSavingUserLacksManageAccessRules_Throws(
        CurrentContextOrganization organization,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.Permissions = new Permissions { ManageAccessRules = false };
        var invitePermissions = new Permissions { ManageAccessRules = true };
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateOrganizationUserUpdatePermissions(organization.Id, OrganizationUserType.Custom, null, invitePermissions));

        Assert.Contains("custom users can only grant the same custom permissions that they have.", exception.Message.ToLowerInvariant());
    }

    [Theory, BitAutoData]
    public async Task ValidateOrganizationUserUpdatePermissions_WithManageRotation_WhenSavingUserHasManageRotation_Passes(
        CurrentContextOrganization organization,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.Permissions = new Permissions { ManageRotation = true };
        var invitePermissions = new Permissions { ManageRotation = true };
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);

        await sutProvider.Sut.ValidateOrganizationUserUpdatePermissions(organization.Id, OrganizationUserType.Custom, null, invitePermissions);
    }

    [Theory, BitAutoData]
    public async Task ValidateOrganizationUserUpdatePermissions_WithManageRotation_WhenSavingUserLacksManageRotation_Throws(
        CurrentContextOrganization organization,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.Permissions = new Permissions { ManageRotation = false };
        var invitePermissions = new Permissions { ManageRotation = true };
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateOrganizationUserUpdatePermissions(organization.Id, OrganizationUserType.Custom, null, invitePermissions));

        Assert.Contains("custom users can only grant the same custom permissions that they have.", exception.Message.ToLowerInvariant());
    }

    [Theory]
    [OrganizationInviteCustomize(
         InviteeUserType = OrganizationUserType.Custom,
         InvitorUserType = OrganizationUserType.Custom
     ), BitAutoData]
    public async Task ValidateOrganizationUserUpdatePermissions_WithCustomAddingUser_WithoutPermissions_Throws(
        Guid organizationId,
        OrganizationUserInvite organizationUserInvite,
        SutProvider<OrganizationService> sutProvider)
    {
        var invitePermissions = new Permissions { AccessReports = true };
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organizationId).Returns(true);
        sutProvider.GetDependency<ICurrentContext>().AccessReports(organizationId).Returns(false);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateOrganizationUserUpdatePermissions(organizationId, organizationUserInvite.Type.Value, null, invitePermissions));

        Assert.Contains("custom users can only grant the same custom permissions that they have.", exception.Message.ToLowerInvariant());
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    [BitAutoData(OrganizationUserType.User)]
    public async Task ValidateOrganizationCustomPermissionsEnabledAsync_WithNotCustomType_IsValid(
        OrganizationUserType newType,
        Guid organizationId,
        SutProvider<OrganizationService> sutProvider)
    {
        await sutProvider.Sut.ValidateOrganizationCustomPermissionsEnabledAsync(organizationId, newType);
    }

    [Theory, BitAutoData]
    public async Task ValidateOrganizationCustomPermissionsEnabledAsync_NotExistingOrg_ThrowsNotFound(
        Guid organizationId,
        SutProvider<OrganizationService> sutProvider)
    {
        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.ValidateOrganizationCustomPermissionsEnabledAsync(organizationId, OrganizationUserType.Custom));
    }

    [Theory, BitAutoData]
    public async Task ValidateOrganizationCustomPermissionsEnabledAsync_WithUseCustomPermissionsDisabled_ThrowsBadRequest(
        Organization organization,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.UseCustomPermissions = false;

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(organization.Id)
            .Returns(organization);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateOrganizationCustomPermissionsEnabledAsync(organization.Id, OrganizationUserType.Custom));

        Assert.Contains("to enable custom permissions", exception.Message.ToLowerInvariant());
    }

    [Theory, BitAutoData]
    public async Task ValidateOrganizationCustomPermissionsEnabledAsync_WithUseCustomPermissionsEnabled_IsValid(
        Organization organization,
        SutProvider<OrganizationService> sutProvider)
    {
        organization.UseCustomPermissions = true;

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(organization.Id)
            .Returns(organization);

        await sutProvider.Sut.ValidateOrganizationCustomPermissionsEnabledAsync(organization.Id, OrganizationUserType.Custom);
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_WhenValidOrganization_AndUpdateBillingIsTrue_UpdateStripeCustomerAndOrganization(Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        // Arrange
        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var replaceOrganizationAndUpdateCacheCommand = sutProvider.GetDependency<IReplaceOrganizationAndUpdateCacheCommand>();
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        var requestOptionsReturned = new CustomerUpdateOptions
        {
            Email = organization.BillingEmail,
            Description = organization.DisplayBusinessName(),
            InvoiceSettings = new CustomerInvoiceSettingsOptions
            {
                // This overwrites the existing custom fields for this organization
                CustomFields =
                [
                    new CustomerInvoiceSettingsCustomFieldOptions
                    {
                        Name = organization.SubscriberType(),
                        Value = organization.DisplayName()[..30]
                    }
                ]
            },
        };
        organizationRepository
            .GetByIdentifierAsync(organization.Identifier!)
            .Returns(organization);

        // Act
        await sutProvider.Sut.UpdateAsync(organization, updateBilling: true);

        // Assert
        await organizationRepository
            .Received(1)
            .GetByIdentifierAsync(Arg.Is<string>(id => id == organization.Identifier));
        await stripeAdapter
            .Received(1)
            .UpdateCustomerAsync(
                Arg.Is<string>(id => id == organization.GatewayCustomerId),
                Arg.Is<CustomerUpdateOptions>(options => options.Email == requestOptionsReturned.Email
                                                         && options.Description == requestOptionsReturned.Description
                                                         && options.InvoiceSettings.CustomFields.First().Name == requestOptionsReturned.InvoiceSettings.CustomFields.First().Name
                                                         && options.InvoiceSettings.CustomFields.First().Value == requestOptionsReturned.InvoiceSettings.CustomFields.First().Value)); ;
        await replaceOrganizationAndUpdateCacheCommand
            .Received(1)
            .RunAsync(organization, EventType.Organization_Updated);
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_WhenValidOrganization_AndUpdateBillingIsFalse_UpdateOrganization(Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        // Arrange
        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var replaceOrganizationAndUpdateCacheCommand = sutProvider.GetDependency<IReplaceOrganizationAndUpdateCacheCommand>();
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        organizationRepository
            .GetByIdentifierAsync(organization.Identifier!)
            .Returns(organization);

        // Act
        await sutProvider.Sut.UpdateAsync(organization, updateBilling: false);

        // Assert
        await organizationRepository
            .Received(1)
            .GetByIdentifierAsync(Arg.Is<string>(id => id == organization.Identifier));
        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>());
        await replaceOrganizationAndUpdateCacheCommand
            .Received(1)
            .RunAsync(organization, EventType.Organization_Updated);
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_WhenOrganizationHasNoId_ThrowsApplicationException(Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        // Arrange
        organization.Id = Guid.Empty;

        // Act/Assert
        var exception = await Assert.ThrowsAnyAsync<ApplicationException>(() => sutProvider.Sut.UpdateAsync(organization));
        Assert.Equal("Cannot create org this way. Call SignUpAsync.", exception.Message);

    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_WhenIdentifierAlreadyExistsForADifferentOrganization_ThrowsBadRequestException(Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        // Arrange
        var organizationRepository = sutProvider.GetDependency<IOrganizationRepository>();
        var differentOrganization = new Organization { Id = Guid.NewGuid() };

        organizationRepository
            .GetByIdentifierAsync(organization.Identifier!)
            .Returns(differentOrganization);

        // Act/Assert
        var exception = await Assert.ThrowsAnyAsync<BadRequestException>(() => sutProvider.Sut.UpdateAsync(organization));
        Assert.Equal("Identifier already in use by another organization.", exception.Message);

        await organizationRepository
            .Received(1)
            .GetByIdentifierAsync(Arg.Is<string>(id => id == organization.Identifier));
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustSeatsAsync_CommandReturnsBadRequest_ThrowsBadRequestException(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 20;
        organization.GatewayCustomerId = "cus_123";
        organization.GatewaySubscriptionId = "sub_123";
        organization.UseSecretsManager = false;

        var plan = MockPlans.Get(organization.PlanType);

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType).Returns(plan);
        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(true);

        BillingCommandResult<Subscription> badRequestResult = new BadRequest("blocked");
        sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>()
            .Run(organization, Arg.Any<OrganizationSubscriptionChangeSet>())
            .Returns(badRequestResult);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.AdjustSeatsAsync(organization.Id, 2));

        Assert.Equal("blocked", exception.Message);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustSeatsAsync_WithFeatureFlag_UsesUpdateOrganizationSubscriptionCommand(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 20;
        organization.GatewayCustomerId = "cus_123";
        organization.GatewaySubscriptionId = "sub_123";
        organization.UseSecretsManager = false;

        var plan = MockPlans.Get(organization.PlanType);

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType).Returns(plan);
        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(true);

        BillingCommandResult<Subscription> successResult = new Subscription();
        sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>()
            .Run(organization, Arg.Any<OrganizationSubscriptionChangeSet>())
            .Returns(successResult);

        await sutProvider.Sut.AdjustSeatsAsync(organization.Id, 2);

        await sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>().Received(1)
            .Run(organization, Arg.Any<OrganizationSubscriptionChangeSet>());
        await sutProvider.GetDependency<IStripePaymentService>().DidNotReceiveWithAnyArgs()
            .AdjustSeatsAsync(default, default, default);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustSeatsAsync_WithoutFeatureFlag_UsesPaymentService(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 20;
        organization.GatewayCustomerId = "cus_123";
        organization.GatewaySubscriptionId = "sub_123";
        organization.UseSecretsManager = false;

        var plan = MockPlans.Get(organization.PlanType);

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType).Returns(plan);
        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(false);

        await sutProvider.Sut.AdjustSeatsAsync(organization.Id, 2);

        await sutProvider.GetDependency<IStripePaymentService>().Received(1)
            .AdjustSeatsAsync(organization, plan, Arg.Any<int>());
        await sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>().DidNotReceiveWithAnyArgs()
            .Run(default, default);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustSeatsAsync_DecreaseBelowPamSeats_Throws(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.AdjustSeatsAsync(organization.Id, -11));

        Assert.Equal("You cannot have more Privileged Controls seats than Password Manager seats.", exception.Message);
        await sutProvider.GetDependency<IStripePaymentService>().DidNotReceiveWithAnyArgs()
            .AdjustSeatsAsync(default, default, default);
        await sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>().DidNotReceiveWithAnyArgs()
            .Run(default, default);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustSeatsAsync_Decrease_ToExactlyPamSeats_Succeeds(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider);

        await sutProvider.Sut.AdjustSeatsAsync(organization.Id, -10);

        Assert.Equal((short)20, organization.Seats);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustSeatsAsync_Increase_PamSeatsAbovePmSeats_Succeeds(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider);
        organization.Seats = 10;

        await sutProvider.Sut.AdjustSeatsAsync(organization.Id, 5);

        Assert.Equal((short)15, organization.Seats);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustSeatsAsync_UsePamOff_DecreaseBelowPamSeats_Succeeds(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider);
        organization.UsePam = false;

        await sutProvider.Sut.AdjustSeatsAsync(organization.Id, -11);

        Assert.Equal((short)19, organization.Seats);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustSeatsAsync_FlagOff_DecreaseBelowPamSeats_Succeeds(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider, pamBillingSupport: false);

        await sutProvider.Sut.AdjustSeatsAsync(organization.Id, -11);

        Assert.Equal((short)19, organization.Seats);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task UpdateSubscription_PmLimitBelowPamLimit_Throws(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider);
        organization.MaxAutoscalePamSeats = 40;

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.UpdateSubscription(organization.Id, 0, 35));

        Assert.Equal(
            "You cannot set a Password Manager autoscale limit lower than the Privileged Controls autoscale limit.",
            exception.Message);
        Assert.Null(organization.MaxAutoscaleSeats);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task UpdateSubscription_SeatIncreaseWithPmLimitBelowPamLimit_ThrowsBeforeStripe(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider);
        organization.MaxAutoscalePamSeats = 40;

        await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.UpdateSubscription(organization.Id, 2, 35));

        await sutProvider.GetDependency<IStripePaymentService>().DidNotReceiveWithAnyArgs()
            .AdjustSeatsAsync(default, default, default);
        await sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>().DidNotReceiveWithAnyArgs()
            .Run(default, default);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task UpdateSubscription_PmLimitSetWithNoPamLimit_Succeeds(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider);

        await sutProvider.Sut.UpdateSubscription(organization.Id, 0, 35);

        Assert.Equal(35, organization.MaxAutoscaleSeats);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task UpdateSubscription_PmLimitEqualsPamLimit_Succeeds(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider);
        organization.MaxAutoscalePamSeats = 40;

        await sutProvider.Sut.UpdateSubscription(organization.Id, 0, 40);

        Assert.Equal(40, organization.MaxAutoscaleSeats);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task UpdateSubscription_UsePamOff_PmLimitBelowPamLimit_Succeeds(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider);
        organization.UsePam = false;
        organization.MaxAutoscalePamSeats = 40;

        await sutProvider.Sut.UpdateSubscription(organization.Id, 0, 35);

        Assert.Equal(35, organization.MaxAutoscaleSeats);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task UpdateSubscription_FlagOff_PmLimitBelowPamLimit_Succeeds(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider, pamBillingSupport: false);
        organization.MaxAutoscalePamSeats = 40;

        await sutProvider.Sut.UpdateSubscription(organization.Id, 0, 35);

        Assert.Equal(35, organization.MaxAutoscaleSeats);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task UpdateSubscription_LimitOnly_Blocked_ThrowsAndDoesNotSave(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider);
        sutProvider.GetDependency<ISubscriptionChangesBlockedQuery>().Run(organization).Returns(true);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.UpdateSubscription(organization.Id, 0, 35));

        Assert.Equal(SubscriptionChangesBlockedErrors.Message, exception.Message);
        await sutProvider.GetDependency<IReplaceOrganizationAndUpdateCacheCommand>().DidNotReceiveWithAnyArgs()
            .RunAsync(default!);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task UpdateSubscription_LimitUnchanged_DoesNotCallQuery(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        SetUpPrivilegedControlsOrganization(organization, sutProvider);

        await sutProvider.Sut.UpdateSubscription(organization.Id, 0, organization.MaxAutoscaleSeats);

        await sutProvider.GetDependency<ISubscriptionChangesBlockedQuery>().DidNotReceiveWithAnyArgs()
            .Run(default!);
    }

    private static void SetUpPrivilegedControlsOrganization(
        Organization organization,
        SutProvider<OrganizationService> sutProvider,
        bool pamBillingSupport = true)
    {
        organization.Seats = 30;
        organization.MaxAutoscaleSeats = null;
        organization.UsePam = true;
        organization.PamSeats = 20;
        organization.MaxAutoscalePamSeats = null;
        organization.UseSecretsManager = false;
        organization.GatewayCustomerId = "cus_123";
        organization.GatewaySubscriptionId = "sub_123";

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationRepository>().GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Users = 1, Sponsored = 0 });
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));
        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM39883_Pam_Billing_Support)
            .Returns(pamBillingSupport);
    }

    [Theory, BitAutoData]
    public async Task AdjustStorageAsync_OrganizationNotFound_ThrowsNotFoundException(
        Guid organizationId, SutProvider<OrganizationService> sutProvider)
    {
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organizationId).Returns((Organization)null);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.AdjustStorageAsync(organizationId, 1));
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.Free), BitAutoData]
    public async Task AdjustStorageAsync_PlanDoesNotAllowStorage_ThrowsBadRequestException(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        var plan = MockPlans.Get(organization.PlanType);

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType).Returns(plan);

        await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.AdjustStorageAsync(organization.Id, 1));
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustStorageAsync_WithFeatureFlag_CommandReturnsBadRequest_ThrowsBadRequestException(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        organization.GatewayCustomerId = "cus_123";
        organization.GatewaySubscriptionId = "sub_123";
        organization.MaxStorageGb = 1;
        organization.Storage = 0;

        var plan = MockPlans.Get(organization.PlanType);

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType).Returns(plan);
        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(true);

        BillingCommandResult<Subscription> badRequest = new BadRequest("blocked");
        sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>()
            .Run(organization, Arg.Any<OrganizationSubscriptionChangeSet>())
            .Returns(badRequest);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.AdjustStorageAsync(organization.Id, 1));

        Assert.Equal("blocked", exception.Message);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustStorageAsync_WithFeatureFlag_AtBaseStorage_AddsItem(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        organization.GatewayCustomerId = "cus_123";
        organization.GatewaySubscriptionId = "sub_123";
        organization.MaxStorageGb = 1;
        organization.Storage = 0;

        var plan = MockPlans.Get(organization.PlanType);

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType).Returns(plan);
        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(true);

        BillingCommandResult<Subscription> successResult = new Subscription();
        sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>()
            .Run(organization, Arg.Any<OrganizationSubscriptionChangeSet>())
            .Returns(successResult);

        await sutProvider.Sut.AdjustStorageAsync(organization.Id, 1);

        await sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>().Received(1)
            .Run(organization, Arg.Is<OrganizationSubscriptionChangeSet>(cs =>
                cs.Changes.Count == 1 && !cs.ChargeImmediately));
        await sutProvider.GetDependency<IStripePaymentService>().DidNotReceiveWithAnyArgs()
            .AdjustStorageAsync(default, default, default);
        Assert.Equal((short)2, organization.MaxStorageGb);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustStorageAsync_WithFeatureFlag_AboveBaseStorage_UpdatesItemQuantity(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        organization.GatewayCustomerId = "cus_123";
        organization.GatewaySubscriptionId = "sub_123";
        organization.MaxStorageGb = 2;
        organization.Storage = 0;

        var plan = MockPlans.Get(organization.PlanType);

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType).Returns(plan);
        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(true);

        BillingCommandResult<Subscription> successResult = new Subscription();
        sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>()
            .Run(organization, Arg.Any<OrganizationSubscriptionChangeSet>())
            .Returns(successResult);

        await sutProvider.Sut.AdjustStorageAsync(organization.Id, 1);

        await sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>().Received(1)
            .Run(organization, Arg.Is<OrganizationSubscriptionChangeSet>(cs =>
                cs.Changes.Count == 1 && !cs.ChargeImmediately));
        await sutProvider.GetDependency<IStripePaymentService>().DidNotReceiveWithAnyArgs()
            .AdjustStorageAsync(default, default, default);
        Assert.Equal((short)3, organization.MaxStorageGb);
    }

    [Theory, PaidOrganizationCustomize(CheckedPlanType = PlanType.EnterpriseAnnually), BitAutoData]
    public async Task AdjustStorageAsync_WithoutFeatureFlag_UsesPaymentService(
        Organization organization, SutProvider<OrganizationService> sutProvider)
    {
        organization.GatewayCustomerId = "cus_123";
        organization.GatewaySubscriptionId = "sub_123";
        organization.MaxStorageGb = 1;
        organization.Storage = 0;

        var plan = MockPlans.Get(organization.PlanType);

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType).Returns(plan);
        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(false);

        await sutProvider.Sut.AdjustStorageAsync(organization.Id, 1);

        await sutProvider.GetDependency<IStripePaymentService>().Received(1)
            .AdjustStorageAsync(organization, Arg.Any<int>(), plan.PasswordManager.StripeStoragePlanId);
        await sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>().DidNotReceiveWithAnyArgs()
            .Run(default, default);
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_WhenSeatCountIncreasesAndOwnersNotNotified_SendsAutoscaledEmailOnce(
        Organization organization,
        OrganizationUser invitor,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.Owner)] OrganizationUser owner,
        OrganizationUserInvite invite,
        SutProvider<OrganizationService> sutProvider)
    {
        // Arrange
        sutProvider.SetDependency(_orgUserInviteTokenDataFactory, "orgUserInviteTokenDataFactory");
        sutProvider.Create();

        organization.Seats = 1;
        organization.SmSeats = 0;
        organization.OwnersNotifiedOfAutoscaling = null;
        organization.GatewayCustomerId = "customer_id";
        organization.GatewaySubscriptionId = "subscription_id";
        invite.Emails = invite.Emails.Take(1);
        invite.AccessSecretsManager = false;

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationRepository>().GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Sponsored = 0, Users = 1 });
        sutProvider.GetDependency<IOrganizationUserRepository>().GetManyByMinimumRoleAsync(organization.Id, OrganizationUserType.Owner)
            .ReturnsForAnyArgs([new OrganizationUserUserDetails { Id = owner.Id, Email = owner.Email }]);
        sutProvider.GetDependency<IOrganizationUserRepository>().SelectKnownEmailsAsync(organization.Id, Arg.Any<IEnumerable<string>>(), false)
            .Returns(Array.Empty<string>());
        sutProvider.GetDependency<ICurrentContext>().OrganizationOwner(organization.Id).Returns(true);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);
        sutProvider.GetDependency<IHasConfirmedOwnersExceptQuery>()
            .HasConfirmedOwnersExceptAsync(organization.Id, Arg.Any<IEnumerable<Guid>>(), Arg.Any<bool>()).Returns(true);
        sutProvider.GetDependency<ICountNewSmSeatsRequiredQuery>()
            .CountNewSmSeatsRequiredAsync(organization.Id, Arg.Any<int>()).Returns(0);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType).Returns(StaticStore.GetPlan(organization.PlanType));
        sutProvider.GetDependency<IPaymentService>().AdjustSeatsAsync(Arg.Any<Organization>(), Arg.Any<Bit.Core.Models.StaticStore.Plan>(), Arg.Any<int>())
            .Returns(Task.FromResult<string>(null));
        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(false);
        SetupOrgUserRepositoryCreateManyAsyncMock(sutProvider.GetDependency<IOrganizationUserRepository>());

        // Act
        await sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, invites: [(invite, null)]);

        // Assert
        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendOrganizationAutoscaledEmailAsync(
                Arg.Is<Organization>(o => o.Id == organization.Id),
                initialSeatCount: 1,
                Arg.Is<IEnumerable<string>>(emails => emails.Contains(owner.Email)));
        await sutProvider.GetDependency<IOrganizationRepository>()
            .Received(1)
            .UpsertAsync(
                Arg.Is<Organization>(o => o.Id == organization.Id && o.OwnersNotifiedOfAutoscaling.HasValue));
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_WhenOwnersAlreadyNotified_DoesNotSendAutoscaleEmail(
        Organization organization,
        OrganizationUser invitor,
        OrganizationUserInvite invite,
        SutProvider<OrganizationService> sutProvider)
    {
        // Arrange
        sutProvider.SetDependency(_orgUserInviteTokenDataFactory, "orgUserInviteTokenDataFactory");
        sutProvider.Create();

        organization.Seats = 1;
        organization.SmSeats = 0;
        organization.OwnersNotifiedOfAutoscaling = DateTime.UtcNow.AddDays(-1);
        organization.GatewayCustomerId = "customer_id";
        organization.GatewaySubscriptionId = "subscription_id";
        invite.Emails = invite.Emails.Take(1);
        invite.AccessSecretsManager = false;

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationRepository>().GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Sponsored = 0, Users = 1 });
        sutProvider.GetDependency<IOrganizationUserRepository>().SelectKnownEmailsAsync(organization.Id, Arg.Any<IEnumerable<string>>(), false)
            .Returns(Array.Empty<string>());
        sutProvider.GetDependency<ICurrentContext>().OrganizationOwner(organization.Id).Returns(true);
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organization.Id).Returns(true);
        sutProvider.GetDependency<IHasConfirmedOwnersExceptQuery>()
            .HasConfirmedOwnersExceptAsync(organization.Id, Arg.Any<IEnumerable<Guid>>(), Arg.Any<bool>()).Returns(true);
        sutProvider.GetDependency<ICountNewSmSeatsRequiredQuery>()
            .CountNewSmSeatsRequiredAsync(organization.Id, Arg.Any<int>()).Returns(0);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType).Returns(StaticStore.GetPlan(organization.PlanType));
        sutProvider.GetDependency<IPaymentService>().AdjustSeatsAsync(Arg.Any<Organization>(), Arg.Any<Bit.Core.Models.StaticStore.Plan>(), Arg.Any<int>())
            .Returns(Task.FromResult<string>(null));
        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(false);
        SetupOrgUserRepositoryCreateManyAsyncMock(sutProvider.GetDependency<IOrganizationUserRepository>());

        // Act
        await sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, invites: [(invite, null)]);

        // Assert
        await sutProvider.GetDependency<IMailService>().DidNotReceive().SendOrganizationAutoscaledEmailAsync(
            Arg.Any<Organization>(), Arg.Any<int>(), Arg.Any<IEnumerable<string>>());
    }

    // Must set real guids in order for dictionary of guids to not throw aggregate exceptions
    private void SetupOrgUserRepositoryCreateManyAsyncMock(IOrganizationUserRepository organizationUserRepository)
    {
        organizationUserRepository.CreateManyAsync(Arg.Any<IEnumerable<OrganizationUser>>()).Returns(
            info =>
            {
                var orgUsers = info.Arg<IEnumerable<OrganizationUser>>();
                foreach (var orgUser in orgUsers)
                {
                    orgUser.Id = Guid.NewGuid();
                }

                return Task.FromResult<ICollection<Guid>>(orgUsers.Select(u => u.Id).ToList());
            }
        );

        organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>(), Arg.Any<IEnumerable<CollectionAccessSelection>>()).Returns(
            info =>
            {
                var orgUser = info.Arg<OrganizationUser>();
                orgUser.Id = Guid.NewGuid();
                return Task.FromResult<Guid>(orgUser.Id);
            }
        );
    }

    // Must set real guids in order for dictionary of guids to not throw aggregate exceptions
    private void SetupOrgUserRepositoryCreateAsyncMock(IOrganizationUserRepository organizationUserRepository)
    {
        organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>(),
            Arg.Any<IEnumerable<CollectionAccessSelection>>()).Returns(
            info =>
            {
                var orgUser = info.Arg<OrganizationUser>();
                orgUser.Id = Guid.NewGuid();
                return Task.FromResult<Guid>(orgUser.Id);
            }
        );
    }

    /// <summary>
    /// Arranges a single-email invite where that email already belongs to <paramref name="existingOrgUser"/>,
    /// so the invite flow has to decide between skipping it and promoting it.
    /// </summary>
    private void InviteUser_ArrangeExistingOrgUser(Organization organization, OrganizationUserInvite invite,
        OrganizationUser existingOrgUser, SutProvider<OrganizationService> sutProvider) =>
        InviteUser_ArrangeExistingOrgUsers(organization, invite, [existingOrgUser], sutProvider);

    private void InviteUser_ArrangeExistingOrgUsers(Organization organization, OrganizationUserInvite invite,
        List<OrganizationUser> existingOrgUsers, SutProvider<OrganizationService> sutProvider)
    {
        organization.Seats = 100;

        invite.Emails = existingOrgUsers
            .Select((_, index) => $"existing-{index}-{Guid.NewGuid()}@example.com")
            .ToList();

        foreach (var (existingOrgUser, email) in existingOrgUsers.Zip(invite.Emails))
        {
            existingOrgUser.OrganizationId = organization.Id;
            existingOrgUser.Email = email;
        }

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .SelectKnownEmailsAsync(organization.Id, Arg.Any<IEnumerable<string>>(), false)
            .Returns(invite.Emails.ToList());

        sutProvider.SetDependency(_orgUserInviteTokenDataFactory, "orgUserInviteTokenDataFactory");
        sutProvider.Create();

        InviteUser_ArrangeCurrentContextPermissions(organization, sutProvider);

        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyByOrganizationEmailsAsync(organization.Id, Arg.Any<IEnumerable<string>>())
            .Returns(existingOrgUsers);
        sutProvider.GetDependency<IHasConfirmedOwnersExceptQuery>()
            .HasConfirmedOwnersExceptAsync(organization.Id, Arg.Any<IEnumerable<Guid>>(), Arg.Any<bool>())
            .Returns(true);
        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);
        SetupOrgUserRepositoryCreateAsyncMock(organizationUserRepository);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Sponsored = 0, Users = 1 });
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_EmailBelongsToStagedUser_PromotesRowInPlace(Organization organization,
        OrganizationUserInvite invite, string externalId, OrganizationUser invitor, OrganizationUser stagedUser,
        SutProvider<OrganizationService> sutProvider)
    {
        stagedUser.Status = OrganizationUserStatusType.Staged;
        stagedUser.ExternalId = "directory-connector-id";
        var originalId = stagedUser.Id;
        InviteUser_ArrangeExistingOrgUser(organization, invite, stagedUser, sutProvider);

        await sutProvider.Sut.InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId);

        Assert.Equal(OrganizationUserStatusType.Invited, stagedUser.Status);
        // Id and ExternalId are the provisioning keys; promotion must not disturb them.
        Assert.Equal(originalId, stagedUser.Id);
        Assert.Equal("directory-connector-id", stagedUser.ExternalId);

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .ReplaceAsync(stagedUser, Arg.Any<IEnumerable<CollectionAccessSelection>>());
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .CreateAsync(default, default(IEnumerable<CollectionAccessSelection>));
        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>()
            .Received(1)
            .SendInvitesAsync(Arg.Is<SendInvitesRequest>(r => r.Users.Single().Id == stagedUser.Id));
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_EmailBelongsToStagedUser_StampsRevisionDateFromTimeProvider(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        var now = new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
        // The injected SutProvider already registered a TimeProvider under the constructor's parameter name.
        sutProvider.SetDependency<TimeProvider>(new FakeTimeProvider(now), "timeProvider");
        stagedUser.Status = OrganizationUserStatusType.Staged;
        stagedUser.RevisionDate = now.UtcDateTime.AddDays(-1);
        InviteUser_ArrangeExistingOrgUser(organization, invite, stagedUser, sutProvider);

        await sutProvider.Sut.InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId);

        Assert.Equal(OrganizationUserStatusType.Invited, stagedUser.Status);
        Assert.Equal(now.UtcDateTime, stagedUser.RevisionDate);
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_NewMembers_StampsDatesFromTimeProvider(Organization organization,
        IEnumerable<(OrganizationUserInvite invite, string externalId)> invites, OrganizationUser invitor,
        SutProvider<OrganizationService> sutProvider)
    {
        var now = new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
        organization.Seats = 100;
        // The injected SutProvider already registered a TimeProvider under the constructor's parameter name.
        sutProvider.SetDependency<TimeProvider>(new FakeTimeProvider(now), "timeProvider");
        sutProvider.SetDependency(_orgUserInviteTokenDataFactory, "orgUserInviteTokenDataFactory");
        sutProvider.Create();

        InviteUser_ArrangeCurrentContextPermissions(organization, sutProvider);
        var organizationUserRepository = sutProvider.GetDependency<IOrganizationUserRepository>();
        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Sponsored = 0, Users = 1 });
        sutProvider.GetDependency<IHasConfirmedOwnersExceptQuery>()
            .HasConfirmedOwnersExceptAsync(organization.Id, Arg.Any<IEnumerable<Guid>>())
            .Returns(true);
        SetupOrgUserRepositoryCreateManyAsyncMock(organizationUserRepository);
        SetupOrgUserRepositoryCreateAsyncMock(organizationUserRepository);

        await sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, invites);

        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>().Received(1)
            .SendInvitesAsync(Arg.Is<SendInvitesRequest>(info =>
                info.Users.Length > 0 &&
                info.Users.All(u => u.CreationDate == now.UtcDateTime && u.RevisionDate == now.UtcDateTime)));
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_EmailBelongsToStagedUser_SavesThePromotedRowWithTheReminderSequence(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        stagedUser.Status = OrganizationUserStatusType.Staged;
        InviteUser_ArrangeExistingOrgUser(organization, invite, stagedUser, sutProvider);
        const int intervalHours = 7;
        sutProvider.GetDependency<IGlobalSettings>().OrganizationInviteReminderIntervalHours.Returns(intervalHours);

        var before = DateTime.UtcNow;
        await sutProvider.Sut.InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId);
        var after = DateTime.UtcNow;

        // The promotion is saved after the invites are sent, so it must carry the sequence the send started.
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .ReplaceAsync(
                Arg.Is<OrganizationUser>(ou =>
                    ou.Id == stagedUser.Id &&
                    ou.InviteRemindersSentCount == 0 &&
                    ou.InviteReminderDueDate >= before.AddHours(intervalHours) &&
                    ou.InviteReminderDueDate <= after.AddHours(intervalHours)),
                Arg.Any<IEnumerable<CollectionAccessSelection>>());
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_EmailBelongsToStagedUser_AndInviteFails_NeverWritesTheRow(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        stagedUser.Status = OrganizationUserStatusType.Staged;
        stagedUser.Type = OrganizationUserType.User;
        InviteUser_ArrangeExistingOrgUser(organization, invite, stagedUser, sutProvider);

        sutProvider.GetDependency<ISendOrganizationInvitesCommand>()
            .SendInvitesAsync(Arg.Any<SendInvitesRequest>())
            .ThrowsAsync(new InvalidOperationException("SMTP is down."));

        await Assert.ThrowsAsync<AggregateException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));

        // The promotion is persisted only once the invitations are out, so a failure leaves the row as its
        // provisioning tool created it. There is nothing to put back.
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(default, default(IEnumerable<CollectionAccessSelection>));
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .UpdateGroupsAsync(default, default, default);

        // The row predates this call, so it must not be swept up in the delete either.
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .DeleteManyAsync(Arg.Is<IEnumerable<Guid>>(ids => !ids.Any()));
    }

    [Theory]
    [BitAutoData(OrganizationUserStatusType.Invited)]
    [BitAutoData(OrganizationUserStatusType.Accepted)]
    [BitAutoData(OrganizationUserStatusType.Confirmed)]
    [BitAutoData(OrganizationUserStatusType.Revoked)]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize]
    public async Task InviteUser_EmailBelongsToNonStagedUser_IsStillSkipped(OrganizationUserStatusType status,
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser existingOrgUser, SutProvider<OrganizationService> sutProvider)
    {
        existingOrgUser.Status = status;
        InviteUser_ArrangeExistingOrgUser(organization, invite, existingOrgUser, sutProvider);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));

        Assert.Contains("This user has already been invited", exception.Message);
        Assert.Equal(status, existingOrgUser.Status);

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(default, default(IEnumerable<CollectionAccessSelection>));
        // SendInvitesAsync is always reached; it is a no-op when nothing was invited.
        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>()
            .Received(1)
            .SendInvitesAsync(Arg.Is<SendInvitesRequest>(r => r.Users.Length == 0));
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_SameStagedEmailAcrossInvites_PromotesRowOnce(Organization organization,
        OrganizationUserInvite invite, OrganizationUser invitor, OrganizationUser stagedUser,
        SutProvider<OrganizationService> sutProvider)
    {
        stagedUser.Status = OrganizationUserStatusType.Staged;
        InviteUser_ArrangeExistingOrgUser(organization, invite, stagedUser, sutProvider);

        // Emails are only deduplicated within a single invite, so the same address can arrive twice.
        var email = invite.Emails.First();
        var duplicateInvite = new OrganizationUserInvite
        {
            Emails = [email],
            Type = invite.Type,
            Collections = invite.Collections,
            Groups = invite.Groups,
            Permissions = invite.Permissions,
            AccessSecretsManager = invite.AccessSecretsManager
        };

        await sutProvider.Sut.InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null,
            [(invite, null), (duplicateInvite, null)]);

        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .ReplaceAsync(stagedUser, Arg.Any<IEnumerable<CollectionAccessSelection>>());
        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>()
            .Received(1)
            .SendInvitesAsync(Arg.Is<SendInvitesRequest>(r => r.Users.Length == 1));
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_EmailBelongsToStagedUser_AndPromotionFailsAfterTheRowIsWritten_DemotesTheRow(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        // Provisioned state deliberately differs from what the invite would write, so the revert is visible.
        stagedUser.Status = OrganizationUserStatusType.Staged;
        stagedUser.Type = OrganizationUserType.Custom;
        stagedUser.Permissions = "{\"accessReports\":true}";
        stagedUser.AccessSecretsManager = false;
        var provisionedRevisionDate = stagedUser.RevisionDate;

        InviteUser_ArrangeExistingOrgUser(organization, invite, stagedUser, sutProvider);

        // Groups are updated after the row itself is written, so failing here leaves a promoted row behind.
        invite.Collections = [];
        invite.Groups = [Guid.NewGuid()];
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .UpdateGroupsAsync(stagedUser.Id, Arg.Any<IEnumerable<Guid>>(), Arg.Any<DateTime>())
            .ThrowsAsync(new InvalidOperationException("group membership write failed"));

        await Assert.ThrowsAsync<AggregateException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));

        // An Invited row occupies a seat, so it has to be put back before the seat count is reverted.
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .ReplaceManyAsync(Arg.Is<IEnumerable<OrganizationUser>>(users => users.Single().Id == stagedUser.Id));

        Assert.Equal(OrganizationUserStatusType.Staged, stagedUser.Status);
        Assert.Equal(OrganizationUserType.Custom, stagedUser.Type);
        Assert.Equal("{\"accessReports\":true}", stagedUser.Permissions);
        Assert.False(stagedUser.AccessSecretsManager);
        Assert.Equal(provisionedRevisionDate, stagedUser.RevisionDate);
        Assert.Null(stagedUser.InviteReminderDueDate);
        Assert.Null(stagedUser.InviteRemindersSentCount);

        // The row predates this call, so demoting it is the revert; it must never be deleted.
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .DeleteManyAsync(Arg.Is<IEnumerable<Guid>>(ids => !ids.Any()));
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUsers_WhenAStagedPromotionFailsMidBatch_DemotesTheMembersAlreadyPromoted(
        Organization organization, OrganizationUserInvite invite, OrganizationUser invitor,
        OrganizationUser firstStagedUser, OrganizationUser secondStagedUser,
        SutProvider<OrganizationService> sutProvider)
    {
        List<OrganizationUser> stagedUsers = [firstStagedUser, secondStagedUser];

        // Provisioned state deliberately differs from what the invite would write, so the revert is visible.
        foreach (var stagedUser in stagedUsers)
        {
            stagedUser.Status = OrganizationUserStatusType.Staged;
            stagedUser.Type = OrganizationUserType.Custom;
            stagedUser.AccessSecretsManager = false;
        }

        InviteUser_ArrangeExistingOrgUsers(organization, invite, stagedUsers, sutProvider);

        invite.Collections = [];
        invite.Groups = [Guid.NewGuid()];

        // The group update is the last write in the batch, so failing the second one leaves the first member
        // fully promoted - row and groups both committed - which is what the revert has to undo.
        var groupUpdates = 0;
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .UpdateGroupsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<DateTime>())
            .Returns(_ => ++groupUpdates == 2
                ? Task.FromException(new InvalidOperationException("group membership write failed"))
                : Task.CompletedTask);

        await Assert.ThrowsAsync<AggregateException>(() => sutProvider.Sut
            .InviteUsersAsync(organization.Id, invitor.UserId, systemUser: null, [(invite, null)]));

        Assert.Equal(2, groupUpdates);

        // Every promoted row occupies a seat, so all of them go back before the seat count is reverted -
        // including the member whose own writes all succeeded.
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .ReplaceManyAsync(Arg.Is<IEnumerable<OrganizationUser>>(users =>
                users.Count() == 2 && users.All(user => stagedUsers.Contains(user))));

        Assert.All(stagedUsers, stagedUser =>
        {
            Assert.Equal(OrganizationUserStatusType.Staged, stagedUser.Status);
            Assert.Equal(OrganizationUserType.Custom, stagedUser.Type);
            Assert.False(stagedUser.AccessSecretsManager);
        });

        // The rows predate this call, so demoting them is the revert; they must never be deleted.
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .DeleteManyAsync(Arg.Is<IEnumerable<Guid>>(ids => !ids.Any()));
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_ReservesASeatBeforeSendingInvites(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        var reserveCommand = sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>();
        reserveCommand.RunAsync(organization, 1).Returns(new PrivilegedControlsSeatReservationResult());

        await sutProvider.Sut.InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId);

        Assert.True(stagedUser.AccessPam);
        Received.InOrder(() =>
        {
            reserveCommand.RunAsync(organization, 1);
            sutProvider.GetDependency<ISendOrganizationInvitesCommand>().SendInvitesAsync(Arg.Any<SendInvitesRequest>());
        });
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_ReservesAfterSecretsManagerSeatsAreAdded(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        invite.AccessSecretsManager = true;
        sutProvider.GetDependency<ICountNewSmSeatsRequiredQuery>()
            .CountNewSmSeatsRequiredAsync(organization.Id, 1).Returns(1);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));
        var reserveCommand = sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>();
        reserveCommand.RunAsync(organization, 1).Returns(new PrivilegedControlsSeatReservationResult());

        await sutProvider.Sut.InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId);

        Received.InOrder(() =>
        {
            sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>()
                .UpdateSubscriptionAsync(Arg.Any<SecretsManagerSubscriptionUpdate>());
            reserveCommand.RunAsync(organization, 1);
        });
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithoutPrivilegedControls_DoesNotReserve(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        stagedUser.AccessPam = false;

        await sutProvider.Sut.InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId);

        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_OrganizationWithoutPrivilegedControls_DoesNotReserve(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        organization.UsePam = false;

        await sutProvider.Sut.InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId);

        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_AtLimit_ThrowsSeatLimitMessageWithoutInviting(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatLimitReachedError()));

        var exception = await Assert.ThrowsAsync<AggregateException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));

        Assert.Contains(exception.InnerExceptions,
            e => e is BadRequestException && e.Message == new PrivilegedControlsSeatLimitReachedError().Message);
        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>()
            .DidNotReceiveWithAnyArgs()
            .SendInvitesAsync(default!);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(default, default(IEnumerable<CollectionAccessSelection>));
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_SelfHostedShortfall_ThrowsSelfHostMessage(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new CannotAutoscalePrivilegedControlsSeatsOnSelfHostError()));

        var exception = await Assert.ThrowsAsync<AggregateException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));

        Assert.Contains(exception.InnerExceptions,
            e => e is BadRequestException && e.Message == new CannotAutoscalePrivilegedControlsSeatsOnSelfHostError().Message);
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_ReservationFails_ThrowsTheFailureMessageWithoutInviting(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(
                new PrivilegedControlsSeatExpansionFailedError("No subscription found."),
                new BadRequestException("No subscription found.")));

        var exception = await Assert.ThrowsAsync<AggregateException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));

        Assert.Contains(exception.InnerExceptions,
            e => e is BadRequestException && e.Message == "No subscription found.");
        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>()
            .DidNotReceiveWithAnyArgs()
            .SendInvitesAsync(default!);
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_ReservationFailsUnexpectedly_ThrowsWithTheOriginalFailure(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        var failure = new TimeoutException("Stripe is unreachable.");
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatReservationUnexpectedError(), failure));

        var exception = await Assert.ThrowsAsync<AggregateException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));

        Assert.Contains(exception.InnerExceptions,
            e => e is InvalidOperationException && ReferenceEquals(e.InnerException, failure));
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_InviteFailsAfterReserving_GivesTheSeatsBack(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        organization.PamSeats = 5;
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult())
            .AndDoes(_ => organization.PamSeats = 6);
        sutProvider.GetDependency<ISendOrganizationInvitesCommand>()
            .SendInvitesAsync(Arg.Any<SendInvitesRequest>())
            .ThrowsAsync(new InvalidOperationException("SMTP is down."));

        await Assert.ThrowsAsync<AggregateException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));

        await sutProvider.GetDependency<IRevertPrivilegedControlsSeatsCommand>()
            .Received(1)
            .RunAsync(organization, 5);
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_GivingTheSeatsBackFails_StillThrowsTheOriginalError(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        organization.PamSeats = 5;
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult())
            .AndDoes(_ => organization.PamSeats = 6);
        sutProvider.GetDependency<ISendOrganizationInvitesCommand>()
            .SendInvitesAsync(Arg.Any<SendInvitesRequest>())
            .ThrowsAsync(new InvalidOperationException("SMTP is down."));
        sutProvider.GetDependency<IRevertPrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 5)
            .ThrowsAsync(new GatewayException("Stripe is unavailable."));

        var exception = await Assert.ThrowsAsync<AggregateException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));

        Assert.Contains(exception.InnerExceptions, e => e.Message == "SMTP is down.");
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_ValidationRejects_ThrowsItsMessageWithoutSavingOrBuying(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        organization.Seats = 1;
        organization.MaxAutoscaleSeats = null;
        organization.UseSecretsManager = false;
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));
        var rejection = new PrivilegedControlsSeatLimitReachedError();
        sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .RunAsync(organization, 1, 1)
            .Returns(rejection);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));

        Assert.Equal(rejection.Message, exception.Message);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .CreateManyAsync(default(IEnumerable<OrganizationUser>)!);
        await sutProvider.GetDependency<IStripePaymentService>()
            .DidNotReceiveWithAnyArgs()
            .AdjustSeatsAsync(default!, default!, default);
        await sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>()
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(default!);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>()
            .DidNotReceiveWithAnyArgs()
            .SendInvitesAsync(default!);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(default, default(IEnumerable<CollectionAccessSelection>));
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_AtPasswordManagerSeatCap_ThrowsSeatLimitWithoutValidatingOrSaving(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        organization.Seats = 1;
        organization.MaxAutoscaleSeats = 1;
        organization.UseSecretsManager = false;

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut
            .InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId));

        Assert.Contains("Seat limit of 1 has been reached.", exception.Message);
        Assert.Equal(OrganizationUserStatusType.Staged, stagedUser.Status);
        await sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default, default);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .CreateManyAsync(default(IEnumerable<OrganizationUser>)!);
        await sutProvider.GetDependency<IStripePaymentService>()
            .DidNotReceiveWithAnyArgs()
            .AdjustSeatsAsync(default!, default!, default);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
        await sutProvider.GetDependency<ISendOrganizationInvitesCommand>()
            .DidNotReceiveWithAnyArgs()
            .SendInvitesAsync(default!);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(default, default(IEnumerable<CollectionAccessSelection>));
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_ValidatesWithThePasswordManagerSeatsAboutToBeBought(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        organization.Seats = 1;
        organization.MaxAutoscaleSeats = null;
        organization.UseSecretsManager = false;
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1).Returns(new PrivilegedControlsSeatReservationResult());

        await sutProvider.Sut.InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId);

        await sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .Received(1)
            .RunAsync(organization, 1, 1);
    }

    [Theory]
    [OrganizationInviteCustomize(InviteeUserType = OrganizationUserType.User,
        InvitorUserType = OrganizationUserType.Owner), OrganizationCustomize, BitAutoData]
    public async Task InviteUser_StagedUserWithPrivilegedControls_SpareSeats_ValidatesWithNoPasswordManagerSeatsAdded(
        Organization organization, OrganizationUserInvite invite, string externalId, OrganizationUser invitor,
        OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        InviteUser_ArrangeStagedUserWithPrivilegedControls(organization, invite, stagedUser, sutProvider);
        organization.Seats = 10;
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1).Returns(new PrivilegedControlsSeatReservationResult());

        await sutProvider.Sut.InviteUserAsync(organization.Id, invitor.UserId, systemUser: null, invite, externalId);

        await sutProvider.GetDependency<IValidatePrivilegedControlsSeatReservationQuery>()
            .Received(1)
            .RunAsync(organization, 1, 0);
    }

    /// <summary>
    /// Arranges a single-email invite that promotes a staged member who was already given Privileged Controls access,
    /// in an organization that uses Privileged Controls.
    /// </summary>
    private void InviteUser_ArrangeStagedUserWithPrivilegedControls(Organization organization,
        OrganizationUserInvite invite, OrganizationUser stagedUser, SutProvider<OrganizationService> sutProvider)
    {
        organization.UsePam = true;
        stagedUser.Status = OrganizationUserStatusType.Staged;
        stagedUser.AccessPam = true;
        invite.AccessSecretsManager = false;
        InviteUser_ArrangeExistingOrgUser(organization, invite, stagedUser, sutProvider);
    }
}
