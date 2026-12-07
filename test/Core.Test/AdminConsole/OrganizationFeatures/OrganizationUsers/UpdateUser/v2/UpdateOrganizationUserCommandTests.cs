using Bit.Core.AdminConsole.Models.Data;
using Bit.Core.AdminConsole.Models.Mail.Mailer.MemberEmailChanged;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationDomains;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUser.v2;
using Bit.Core.AdminConsole.Utilities.v2.Validation;
using Bit.Core.Auth.UserFeatures.UserEmail;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Organizations;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models;
using Bit.Core.Models.Data;
using Bit.Core.OrganizationFeatures.OrganizationSubscriptions.Interface;
using Bit.Core.Platform.Mail.Mailer;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Test.AutoFixture.OrganizationUserFixtures;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bitwarden.Server.Sdk.Features;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;
using Organization = Bit.Core.AdminConsole.Entities.Organization;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUser.v2;

[SutProviderCustomize]
public class UpdateOrganizationUserCommandTests
{
    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenEmailChanging_LoadsUserAndCallsChangeEmail(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = Guid.NewGuid();
        var userToUpdate = new User { Id = organizationUser.UserId!.Value, Email = "old@claimed.example.com" };
        var request = Setup(sutProvider, organization, organizationUser, newEmail: "new@claimed.example.com");

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(organizationUser.UserId!.Value)
            .Returns(userToUpdate);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IUserRepository>()
            .Received(1)
            .GetByIdAsync(organizationUser.UserId!.Value);
        await sutProvider.GetDependency<IChangeEmailCommand>()
            .Received(1)
            .ChangeEmailAsync(userToUpdate, "new@claimed.example.com");
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncSettings && n.TargetId == userToUpdate.Id));
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .ReplaceAsync(organizationUser, Arg.Any<IEnumerable<CollectionAccessSelection>>());
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_AdminChangedEmail);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_Updated);
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenGrantingPam_PersistsAccessPam(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = false;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessPam: true);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .ReplaceAsync(Arg.Is<OrganizationUser>(ou => ou.AccessPam),
                Arg.Any<IEnumerable<CollectionAccessSelection>>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenRevokingPam_PersistsAccessPamAsFalse(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = true;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessPam: false);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .ReplaceAsync(Arg.Is<OrganizationUser>(ou => !ou.AccessPam),
                Arg.Any<IEnumerable<CollectionAccessSelection>>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenGrantingPamOnSelfHostWithoutSeats_ReturnsCannotAutoscaleAndDoesNotPersist(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = false;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessPam: true);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new CannotAutoscalePrivilegedControlsSeatsOnSelfHostError()));

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsError);
        Assert.IsType<CannotAutoscalePrivilegedControlsSeatsOnSelfHostError>(result.AsError);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(Arg.Any<OrganizationUser>(), Arg.Any<IEnumerable<CollectionAccessSelection>>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenGrantingPamWithoutSeats_ReturnsNotEnoughSeatsAndDoesNotPersist(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = false;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessPam: true);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new NotEnoughPrivilegedControlsSeatsError()));

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsError);
        var error = Assert.IsType<NotEnoughPrivilegedControlsSeatsError>(result.AsError);
        Assert.Equal(
            "Your organization has no Privileged Controls seats available. Contact sales for more seats.",
            error.Message);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(Arg.Any<OrganizationUser>(), Arg.Any<IEnumerable<CollectionAccessSelection>>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenGrantingPamOnSelfHostWithSeatsAvailable_PersistsAccessPam(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = false;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessPam: true);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult());

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .ReplaceAsync(Arg.Is<OrganizationUser>(ou => ou.AccessPam),
                Arg.Any<IEnumerable<CollectionAccessSelection>>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_EnablingPrivilegedControls_ConfirmedMember_ReservesOneSeat(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = false;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessPam: true);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .Received(1)
            .RunAsync(organization, 1);
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_EnablingPrivilegedControls_AtLimit_ReturnsSeatLimitReachedAndDoesNotSave(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = false;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessPam: true);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(new PrivilegedControlsSeatLimitReachedError()));

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsError);
        Assert.IsType<PrivilegedControlsSeatLimitReachedError>(result.AsError);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(Arg.Any<OrganizationUser>(), Arg.Any<IEnumerable<CollectionAccessSelection>>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_EnablingPrivilegedControls_ReservationFails_ReturnsTheReservationErrorAndDoesNotSave(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = false;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessPam: true);
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, 1)
            .Returns(new PrivilegedControlsSeatReservationResult(
                new PrivilegedControlsSeatExpansionFailedError("No subscription found."),
                new BadRequestException("No subscription found.")));

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsError);
        var error = Assert.IsType<PrivilegedControlsSeatExpansionFailedError>(result.AsError);
        Assert.Equal("No subscription found.", error.Message);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(Arg.Any<OrganizationUser>(), Arg.Any<IEnumerable<CollectionAccessSelection>>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_EnablingPrivilegedControls_RevokedMember_DoesNotReserve(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Revoked, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = false;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessPam: true);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_EnablingPrivilegedControls_StagedMember_DoesNotReserve(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Staged, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = false;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessPam: true);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_EnablingSecretsManagerAndPrivilegedControls_ValidationRejects_ReturnsItsErrorWithoutBuyingSecretsManagerSeat(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = false;
        organizationUser.AccessSecretsManager = false;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessSecretsManager: true, targetAccessPam: true);
        sutProvider.GetDependency<ICountNewSmSeatsRequiredQuery>()
            .CountNewSmSeatsRequiredAsync(organization.Id, 1)
            .Returns(1);
        sutProvider.GetDependency<IUpdateOrganizationUserValidator>()
            .ValidateAsync(Arg.Any<UpdateOrganizationUserRequest>())
            .Returns(ci => ValidationResultHelpers.Invalid(ci.Arg<UpdateOrganizationUserRequest>(),
                new PrivilegedControlsSeatLimitReachedError()));

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsError);
        Assert.IsType<PrivilegedControlsSeatLimitReachedError>(result.AsError);
        await sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>()
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(default!);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(Arg.Any<OrganizationUser>(), Arg.Any<IEnumerable<CollectionAccessSelection>>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_AlreadyHasPrivilegedControls_DoesNotReserve(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = true;
        var request = Setup(sutProvider, organization, organizationUser, targetAccessPam: true);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenEmailChanged_NotifiesMemberAtPreviousEmail(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = Guid.NewGuid();
        var userToUpdate = new User { Id = organizationUser.UserId!.Value, Email = "old@claimed.example.com" };
        var request = Setup(sutProvider, organization, organizationUser, newEmail: "new@claimed.example.com");

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(organizationUser.UserId!.Value)
            .Returns(userToUpdate);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IMailer>()
            .Received(1)
            .SendEmail(Arg.Is<MemberEmailChangedNotificationMail>(mail =>
                mail.ToEmails.Contains("old@claimed.example.com")
                && mail.View.NewEmail == "new@claimed.example.com"));
    }

    [Theory]
    [BitAutoData(true, "es-ES")]
    [BitAutoData(false, null)]
    public async Task UpdateUserAsync_WhenEmailChanged_SetsMailCultureOnlyWhenLocalizedMailFlagEnabled(
        bool flagEnabled,
        string? expectedCulture,
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = Guid.NewGuid();
        var userToUpdate = new User
        {
            Id = organizationUser.UserId!.Value,
            Email = "old@claimed.example.com",
            Culture = "es-ES"
        };
        var request = Setup(sutProvider, organization, organizationUser, newEmail: "new@claimed.example.com");

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(organizationUser.UserId!.Value)
            .Returns(userToUpdate);
        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.LocalizedMailerEmails)
            .Returns(flagEnabled);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IMailer>()
            .Received(1)
            .SendEmail(Arg.Is<MemberEmailChangedNotificationMail>(mail => mail.Culture == expectedCulture));
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenNoEmailRequested_DoesNotLoadUserOrChangeEmail(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        var request = Setup(sutProvider, organization, organizationUser, newEmail: null);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .GetByIdAsync(Arg.Any<Guid>());
        await sutProvider.GetDependency<IChangeEmailCommand>()
            .DidNotReceiveWithAnyArgs()
            .ChangeEmailAsync(Arg.Any<User>(), Arg.Any<string>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenNotEmailChanging_LogsUpdatedEvent(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        var request = Setup(sutProvider, organization, organizationUser, newEmail: null);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_Updated);
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceive()
            .LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_AdminChangedEmail);
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenEmailUnchanged_DoesNotCallChangeEmail(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = Guid.NewGuid();
        var userToUpdate = new User { Id = organizationUser.UserId!.Value, Email = "member@claimed.example.com" };
        var request = Setup(sutProvider, organization, organizationUser, newEmail: "MEMBER@claimed.example.com");

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(organizationUser.UserId!.Value)
            .Returns(userToUpdate);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IChangeEmailCommand>()
            .DidNotReceiveWithAnyArgs()
            .ChangeEmailAsync(Arg.Any<User>(), Arg.Any<string>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
        await sutProvider.GetDependency<IMailer>()
            .DidNotReceiveWithAnyArgs()
            .SendEmail<MemberEmailChangedNotificationView>(default);
    }

    [Theory]
    [BitAutoData(ChangeEmailCommand.EmailAlreadyInUseError, typeof(EmailAlreadyInUseError), "email_already_in_use")]
    [BitAutoData("Something unexpected went wrong.", typeof(EmailChangeFailedError), "email_change_failed")]
    public async Task UpdateUserAsync_WhenChangeEmailThrowsBadRequest_MapsToTypedErrorAndDoesNotPersist(
        string thrownMessage,
        Type expectedError,
        string expectedType,
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = Guid.NewGuid();
        var userToUpdate = new User { Id = organizationUser.UserId!.Value, Email = "old@claimed.example.com" };
        var request = Setup(sutProvider, organization, organizationUser, newEmail: "new@claimed.example.com");

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(organizationUser.UserId!.Value)
            .Returns(userToUpdate);
        sutProvider.GetDependency<IChangeEmailCommand>()
            .ChangeEmailAsync(userToUpdate, "new@claimed.example.com")
            .ThrowsAsync(new BadRequestException(thrownMessage));

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsError);
        Assert.IsType(expectedError, result.AsError);
        var validationError = Assert.IsAssignableFrom<IValidationError>(result.AsError);
        Assert.Equal(expectedType, validationError.Type);

        // The email change fails before any role/collection changes are persisted.
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(Arg.Any<OrganizationUser>(), Arg.Any<IEnumerable<CollectionAccessSelection>>());
        await sutProvider.GetDependency<IEventService>()
            .DidNotReceiveWithAnyArgs()
            .LogOrganizationUserEventAsync(Arg.Any<OrganizationUser>(), Arg.Any<EventType>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
        await sutProvider.GetDependency<IMailer>()
            .DidNotReceiveWithAnyArgs()
            .SendEmail<MemberEmailChangedNotificationView>(default);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserAsync_WhenChangeEmailThrowsEmailClaimedByOrganization_MapsToEmailClaimedByAnotherOrganizationError(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = Guid.NewGuid();
        var userToUpdate = new User { Id = organizationUser.UserId!.Value, Email = "old@claimed.example.com" };
        var request = Setup(sutProvider, organization, organizationUser, newEmail: "new@claimed.example.com");

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(organizationUser.UserId!.Value)
            .Returns(userToUpdate);
        sutProvider.GetDependency<IChangeEmailCommand>()
            .ChangeEmailAsync(userToUpdate, "new@claimed.example.com")
            .ThrowsAsync(new BadRequestException(new EmailClaimedByOrganizationError().Message));

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsError);
        Assert.IsType<EmailClaimedByAnotherOrganizationError>(result.AsError);
        Assert.Equal("email_claimed_by_another_organization", Assert.IsAssignableFrom<IValidationError>(result.AsError).Type);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserAsync_WhenChangeEmailThrowsEmailNotOnVerifiedDomain_MapsToNewEmailDomainNotClaimedError(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = Guid.NewGuid();
        var userToUpdate = new User { Id = organizationUser.UserId!.Value, Email = "old@claimed.example.com" };
        var request = Setup(sutProvider, organization, organizationUser, newEmail: "new@claimed.example.com");

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(organizationUser.UserId!.Value)
            .Returns(userToUpdate);
        sutProvider.GetDependency<IChangeEmailCommand>()
            .ChangeEmailAsync(userToUpdate, "new@claimed.example.com")
            .ThrowsAsync(new BadRequestException(new EmailNotOnVerifiedDomainError().Message));

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsError);
        Assert.IsType<NewEmailDomainNotClaimedError>(result.AsError);
        Assert.Equal("new_email_domain_not_claimed", Assert.IsAssignableFrom<IValidationError>(result.AsError).Type);
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenNameChanging_LoadsUserPersistsNameAndPushesSync(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = Guid.NewGuid();
        var userToUpdate = new User { Id = organizationUser.UserId!.Value, Email = "member@claimed.example.com", Name = "Old Name" };
        var request = Setup(sutProvider, organization, organizationUser, newName: "New Name");

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(organizationUser.UserId!.Value)
            .Returns(userToUpdate);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        Assert.Equal("New Name", userToUpdate.Name);
        await sutProvider.GetDependency<IUserRepository>()
            .Received(1)
            .ReplaceAsync(userToUpdate);
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncSettings && n.TargetId == userToUpdate.Id));
        // A name-only change never touches the email command.
        await sutProvider.GetDependency<IChangeEmailCommand>()
            .DidNotReceiveWithAnyArgs()
            .ChangeEmailAsync(Arg.Any<User>(), Arg.Any<string>());
        await sutProvider.GetDependency<IMailer>()
            .DidNotReceiveWithAnyArgs()
            .SendEmail<MemberEmailChangedNotificationView>(default);
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenNameBlank_ClearsNameToNull(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = Guid.NewGuid();
        var userToUpdate = new User { Id = organizationUser.UserId!.Value, Email = "member@claimed.example.com", Name = "Old Name" };
        var request = Setup(sutProvider, organization, organizationUser, newName: "   ");

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(organizationUser.UserId!.Value)
            .Returns(userToUpdate);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        Assert.Null(userToUpdate.Name);
        await sutProvider.GetDependency<IUserRepository>()
            .Received(1)
            .ReplaceAsync(userToUpdate);
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenNameUnchanged_DoesNotPersistUserOrPushSync(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = Guid.NewGuid();
        var userToUpdate = new User { Id = organizationUser.UserId!.Value, Email = "member@claimed.example.com", Name = "Same Name" };
        var request = Setup(sutProvider, organization, organizationUser, newName: "Same Name");

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(organizationUser.UserId!.Value)
            .Returns(userToUpdate);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(Arg.Any<User>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenNameNull_DoesNotLoadUserOrPersistName(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        var request = Setup(sutProvider, organization, organizationUser, newName: null);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .GetByIdAsync(Arg.Any<Guid>());
        await sutProvider.GetDependency<IUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(Arg.Any<User>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenNameAndEmailChanging_WritesAccountOnceViaChangeEmailAndPushesOnce(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Confirmed, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = Guid.NewGuid();
        var userToUpdate = new User { Id = organizationUser.UserId!.Value, Email = "old@claimed.example.com", Name = "Old Name" };
        var request = Setup(sutProvider, organization, organizationUser,
            newEmail: "new@claimed.example.com", newName: "New Name");

        sutProvider.GetDependency<IUserRepository>()
            .GetByIdAsync(organizationUser.UserId!.Value)
            .Returns(userToUpdate);

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        Assert.Equal("New Name", userToUpdate.Name);
        // The email command persists the account (name included); we must not also call ReplaceAsync directly.
        await sutProvider.GetDependency<IChangeEmailCommand>()
            .Received(1)
            .ChangeEmailAsync(userToUpdate, "new@claimed.example.com");
        await sutProvider.GetDependency<IUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(Arg.Any<User>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(n => n.Type == PushType.SyncSettings && n.TargetId == userToUpdate.Id));
        await sutProvider.GetDependency<IMailer>()
            .Received(1)
            .SendEmail(Arg.Is<MemberEmailChangedNotificationMail>(mail =>
                mail.ToEmails.Contains("old@claimed.example.com")
                && mail.View.NewEmail == "new@claimed.example.com"));
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateUserAsync_WhenNameRequestedButMemberHasNoAccount_SkipsNameChange(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        [OrganizationUser(OrganizationUserStatusType.Invited, OrganizationUserType.User)] OrganizationUser organizationUser)
    {
        organizationUser.UserId = null;
        var request = Setup(sutProvider, organization, organizationUser, newName: "New Name");

        var result = await sutProvider.Sut.UpdateUserAsync(request);

        Assert.True(result.IsSuccess);
        await sutProvider.GetDependency<IUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .GetByIdAsync(Arg.Any<Guid>());
        await sutProvider.GetDependency<IUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(Arg.Any<User>());
        await sutProvider.GetDependency<IPushNotificationService>()
            .DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    private static UpdateOrganizationUserRequest Setup(
        SutProvider<UpdateOrganizationUserCommand> sutProvider,
        Organization organization,
        OrganizationUser organizationUser,
        OrganizationUserType type = OrganizationUserType.User,
        List<CollectionAccessSelection> collections = null,
        IEnumerable<Guid> groups = null,
        bool valid = true,
        bool targetAccessSecretsManager = false,
        string defaultUserCollectionName = null,
        string newEmail = null,
        string newName = null,
        bool targetAccessPam = false)
    {
        organization.PlanType = PlanType.EnterpriseAnnually;
        organizationUser.OrganizationId = organization.Id;

        sutProvider.GetDependency<IUpdateOrganizationUserValidator>()
            .ValidateAsync(Arg.Any<UpdateOrganizationUserRequest>())
            .Returns(ci => valid
                ? ValidationResultHelpers.Valid(ci.Arg<UpdateOrganizationUserRequest>())
                : ValidationResultHelpers.Invalid(ci.Arg<UpdateOrganizationUserRequest>(), new MustHaveConfirmedOwner()));

        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(Arg.Any<Organization>(), Arg.Any<int>())
            .Returns(new PrivilegedControlsSeatReservationResult());

        return new UpdateOrganizationUserRequest(
            organizationUser,
            organization,
            type,
            null,
            targetAccessSecretsManager,
            targetAccessPam,
            collections,
            groups,
            newEmail,
            newName,
            defaultUserCollectionName,
            new StandardUser(organizationUser.UserId ?? Guid.NewGuid(), true));
    }
}
