using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUser.v2;
using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Pricing;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Business;
using Bit.Core.OrganizationFeatures.OrganizationSubscriptions.Interface;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Core.Test.Billing.Mocks;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;

[SutProviderCustomize]
public class BulkEnableSecretsManagerCommandTests
{
    [Theory]
    [BitAutoData]
    public async Task BulkEnableSecretsManagerAsync_ValidatesTheRequest(Organization organization, Guid missingId,
        SutProvider<BulkEnableSecretsManagerCommand> sutProvider)
    {
        var organizationUser = CreateOrganizationUser(organization);
        var request = CreateRequest(organization, [organizationUser], missingId);
        ArrangeValidation(sutProvider, InvalidResult(missingId, new OrganizationUserNotFound()),
            ValidResult(organizationUser));

        await sutProvider.Sut.BulkEnableSecretsManagerAsync(request);

        sutProvider.GetDependency<IBulkEnableSecretsManagerValidator>()
            .Received(1)
            .Validate(request);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnableSecretsManagerAsync_SeatsAvailable_GrantsValidMembersWithoutUpdatingTheSubscription(
        Organization organization, SutProvider<BulkEnableSecretsManagerCommand> sutProvider)
    {
        var organizationUsers = Enumerable.Range(0, 3).Select(_ => CreateOrganizationUser(organization)).ToList();
        ArrangeValidation(sutProvider, [.. organizationUsers.Select(ValidResult)]);
        ArrangeAdditionalSeatsRequired(sutProvider, organization, organizationUsers.Count, 0);

        var result = await sutProvider.Sut.BulkEnableSecretsManagerAsync(CreateRequest(organization, organizationUsers));

        Assert.True(result.IsSuccess);
        Assert.Equal(organizationUsers.Count, result.AsSuccess.Count);
        Assert.All(organizationUsers, organizationUser => AssertRowSuccess(result.AsSuccess, organizationUser.Id));
        await AssertGrantedAsync(sutProvider, [.. organizationUsers]);
        await sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>()
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(default!);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnableSecretsManagerAsync_InvalidResults_AreReturnedAndNotGranted(Organization organization,
        Guid missingId, SutProvider<BulkEnableSecretsManagerCommand> sutProvider)
    {
        var organizationUser = CreateOrganizationUser(organization);
        var invalidUser = CreateOrganizationUser(organization);
        ArrangeValidation(sutProvider,
            ValidResult(organizationUser),
            InvalidResult(invalidUser.Id, new AlreadyHasSecretsManagerAccess()),
            InvalidResult(missingId, new OrganizationUserNotFound()));

        var result = await sutProvider.Sut.BulkEnableSecretsManagerAsync(
            CreateRequest(organization, [organizationUser, invalidUser], missingId));

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.AsSuccess.Count);
        AssertRowSuccess(result.AsSuccess, organizationUser.Id);
        AssertRowError<AlreadyHasSecretsManagerAccess>(result.AsSuccess, invalidUser.Id);
        AssertRowError<OrganizationUserNotFound>(result.AsSuccess, missingId);
        Assert.False(invalidUser.AccessSecretsManager);
        await AssertGrantedAsync(sutProvider, organizationUser);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnableSecretsManagerAsync_CountsSeatsOnlyForValidMembers(Organization organization,
        SutProvider<BulkEnableSecretsManagerCommand> sutProvider)
    {
        var organizationUsers = Enumerable.Range(0, 2).Select(_ => CreateOrganizationUser(organization)).ToList();
        var revokedUser = CreateOrganizationUser(organization, OrganizationUserStatusType.Revoked);
        ArrangeValidation(sutProvider,
            [.. organizationUsers.Select(ValidResult), InvalidResult(revokedUser.Id, new CannotGrantSecretsManagerToRevokedUser())]);

        await sutProvider.Sut.BulkEnableSecretsManagerAsync(
            CreateRequest(organization, [.. organizationUsers, revokedUser]));

        await sutProvider.GetDependency<ICountNewSmSeatsRequiredQuery>()
            .Received(1)
            .CountNewSmSeatsRequiredAsync(organization.Id, organizationUsers.Count);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnableSecretsManagerAsync_NoValidResults_ReturnsThemWithoutCountingSeatsOrSaving(
        Organization organization, Guid missingId, SutProvider<BulkEnableSecretsManagerCommand> sutProvider)
    {
        var invalidUser = CreateOrganizationUser(organization);
        ArrangeValidation(sutProvider,
            InvalidResult(missingId, new OrganizationUserNotFound()),
            InvalidResult(invalidUser.Id, new CannotGrantSecretsManagerToRevokedUser()));

        var result = await sutProvider.Sut.BulkEnableSecretsManagerAsync(
            CreateRequest(organization, [invalidUser], missingId));

        Assert.True(result.IsSuccess);
        AssertRowError<OrganizationUserNotFound>(result.AsSuccess, missingId);
        AssertRowError<CannotGrantSecretsManagerToRevokedUser>(result.AsSuccess, invalidUser.Id);
        await sutProvider.GetDependency<ICountNewSmSeatsRequiredQuery>()
            .DidNotReceiveWithAnyArgs()
            .CountNewSmSeatsRequiredAsync(default, default);
        await sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>()
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(default!);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceManyAsync(default!);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnableSecretsManagerAsync_SeatsNeededInCloud_AddsThemInOneUpdateThenGrants(
        Organization organization, SutProvider<BulkEnableSecretsManagerCommand> sutProvider)
    {
        organization.PlanType = PlanType.EnterpriseAnnually;
        organization.SmSeats = 5;
        var organizationUsers = Enumerable.Range(0, 3).Select(_ => CreateOrganizationUser(organization)).ToList();
        ArrangeValidation(sutProvider, [.. organizationUsers.Select(ValidResult)]);
        ArrangeAdditionalSeatsRequired(sutProvider, organization, organizationUsers.Count, 2);
        ArrangePlan(sutProvider, organization);

        var result = await sutProvider.Sut.BulkEnableSecretsManagerAsync(CreateRequest(organization, organizationUsers));

        Assert.True(result.IsSuccess);
        Assert.All(organizationUsers, organizationUser => AssertRowSuccess(result.AsSuccess, organizationUser.Id));
        await sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>()
            .Received(1)
            .UpdateSubscriptionAsync(Arg.Is<SecretsManagerSubscriptionUpdate>(update =>
                update.Organization == organization
                && update.SmSeats == 7
                && update.Autoscaling));
        await AssertGrantedAsync(sutProvider, [.. organizationUsers]);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnableSecretsManagerAsync_SeatsNeededOnSelfHost_ReturnsCannotAutoscaleAndGrantsNobody(
        Organization organization, SutProvider<BulkEnableSecretsManagerCommand> sutProvider)
    {
        var organizationUsers = Enumerable.Range(0, 2).Select(_ => CreateOrganizationUser(organization)).ToList();
        ArrangeValidation(sutProvider, [.. organizationUsers.Select(ValidResult)]);
        ArrangeAdditionalSeatsRequired(sutProvider, organization, organizationUsers.Count, 1);
        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(true);

        var result = await sutProvider.Sut.BulkEnableSecretsManagerAsync(CreateRequest(organization, organizationUsers));

        Assert.True(result.IsError);
        Assert.IsType<CannotAutoscaleSecretsManagerSeatsOnSelfHost>(result.AsError);
        Assert.All(organizationUsers, organizationUser => Assert.False(organizationUser.AccessSecretsManager));
        await sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>()
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(default!);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceManyAsync(default!);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnableSecretsManagerAsync_SubscriptionUpdateFails_ThrowsAndGrantsNobody(
        Organization organization, SutProvider<BulkEnableSecretsManagerCommand> sutProvider)
    {
        organization.PlanType = PlanType.EnterpriseAnnually;
        var organizationUsers = Enumerable.Range(0, 2).Select(_ => CreateOrganizationUser(organization)).ToList();
        ArrangeValidation(sutProvider, [.. organizationUsers.Select(ValidResult)]);
        ArrangeAdditionalSeatsRequired(sutProvider, organization, organizationUsers.Count, 1);
        ArrangePlan(sutProvider, organization);
        sutProvider.GetDependency<IUpdateSecretsManagerSubscriptionCommand>()
            .UpdateSubscriptionAsync(Arg.Any<SecretsManagerSubscriptionUpdate>())
            .ThrowsAsync(new BadRequestException("Secrets Manager seat limit has been reached."));

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.BulkEnableSecretsManagerAsync(CreateRequest(organization, organizationUsers)));

        Assert.Equal("Secrets Manager seat limit has been reached.", exception.Message);
        Assert.All(organizationUsers, organizationUser => Assert.False(organizationUser.AccessSecretsManager));
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceManyAsync(default!);
    }

    private static OrganizationUser CreateOrganizationUser(Organization organization,
        OrganizationUserStatusType status = OrganizationUserStatusType.Confirmed) =>
        new() { Id = Guid.NewGuid(), OrganizationId = organization.Id, Status = status, AccessSecretsManager = false };

    private static BulkEnableSecretsManagerRequest CreateRequest(Organization organization,
        IEnumerable<OrganizationUser> organizationUsers, params Guid[] missingIds) =>
        new(organization, organizationUsers
            .Select(organizationUser => KeyValuePair.Create(organizationUser.Id, (OrganizationUser?)organizationUser))
            .Concat(missingIds.Select(id => KeyValuePair.Create(id, (OrganizationUser?)null)))
            .ToDictionary());

    private static BulkCommandResult<OrganizationUser> ValidResult(OrganizationUser organizationUser) =>
        new(organizationUser.Id, organizationUser);

    private static BulkCommandResult<OrganizationUser> InvalidResult(Guid id, Error error) => new(id, error);

    private static void ArrangeValidation(SutProvider<BulkEnableSecretsManagerCommand> sutProvider,
        params BulkCommandResult<OrganizationUser>[] validationResults) =>
        sutProvider.GetDependency<IBulkEnableSecretsManagerValidator>()
            .Validate(Arg.Any<BulkEnableSecretsManagerRequest>())
            .Returns(validationResults);

    private static void ArrangeAdditionalSeatsRequired(SutProvider<BulkEnableSecretsManagerCommand> sutProvider,
        Organization organization, int usersToAdd, int additionalSeatsRequired) =>
        sutProvider.GetDependency<ICountNewSmSeatsRequiredQuery>()
            .CountNewSmSeatsRequiredAsync(organization.Id, usersToAdd)
            .Returns(additionalSeatsRequired);

    private static void ArrangePlan(SutProvider<BulkEnableSecretsManagerCommand> sutProvider,
        Organization organization) =>
        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));

    private static void AssertRowSuccess(IEnumerable<BulkCommandResult> rows, Guid id) =>
        Assert.True(Assert.Single(rows, r => r.Id == id).Result.IsSuccess);

    private static void AssertRowError<TError>(IEnumerable<BulkCommandResult> rows, Guid id) where TError : Error
    {
        var row = Assert.Single(rows, r => r.Id == id);
        Assert.True(row.Result.IsError);
        Assert.IsType<TError>(row.Result.AsError);
    }

    private static async Task AssertGrantedAsync(SutProvider<BulkEnableSecretsManagerCommand> sutProvider,
        params OrganizationUser[] organizationUsers) =>
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .ReplaceManyAsync(Arg.Is<IEnumerable<OrganizationUser>>(users =>
                users.Select(u => u.Id).Order().SequenceEqual(organizationUsers.Select(u => u.Id).Order())
                && users.All(u => u.AccessSecretsManager)));
}
