using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;
using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Billing.Organizations;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;

[SutProviderCustomize]
public class BulkEnablePamCommandTests
{
    [Theory]
    [BitAutoData]
    public async Task BulkEnablePamAsync_ValidatesTheRequest(Organization organization, Guid missingId,
        SutProvider<BulkEnablePamCommand> sutProvider)
    {
        var organizationUser = CreateOrganizationUser(organization);
        var request = CreateRequest(organization, [organizationUser], missingId);
        ArrangeValidation(sutProvider, InvalidResult(missingId, new OrganizationUserNotFound()),
            ValidResult(organizationUser));
        ArrangeReservation(sutProvider, organization, new PrivilegedControlsSeatReservationResult());

        await sutProvider.Sut.BulkEnablePamAsync(request);

        sutProvider.GetDependency<IBulkEnablePamValidator>()
            .Received(1)
            .Validate(request);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnablePamAsync_GrantsValidMembersAndReturnsASuccessRowForEach(Organization organization,
        SutProvider<BulkEnablePamCommand> sutProvider)
    {
        var organizationUsers = Enumerable.Range(0, 3).Select(_ => CreateOrganizationUser(organization)).ToList();
        ArrangeValidation(sutProvider, [.. organizationUsers.Select(ValidResult)]);
        ArrangeReservation(sutProvider, organization, new PrivilegedControlsSeatReservationResult());

        var result = await sutProvider.Sut.BulkEnablePamAsync(CreateRequest(organization, organizationUsers));

        Assert.True(result.IsSuccess);
        Assert.Equal(organizationUsers.Count, result.AsSuccess.Count);
        Assert.All(organizationUsers, organizationUser => AssertRowSuccess(result.AsSuccess, organizationUser.Id));
        await AssertGrantedAsync(sutProvider, [.. organizationUsers]);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnablePamAsync_InvalidResults_AreReturnedAndNotGranted(Organization organization,
        Guid missingId, SutProvider<BulkEnablePamCommand> sutProvider)
    {
        var organizationUser = CreateOrganizationUser(organization);
        var invalidUser = CreateOrganizationUser(organization);
        ArrangeValidation(sutProvider,
            ValidResult(organizationUser),
            InvalidResult(invalidUser.Id, new AlreadyHasPamAccess()),
            InvalidResult(missingId, new OrganizationUserNotFound()));
        ArrangeReservation(sutProvider, organization, new PrivilegedControlsSeatReservationResult());

        var result = await sutProvider.Sut.BulkEnablePamAsync(
            CreateRequest(organization, [organizationUser, invalidUser], missingId));

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.AsSuccess.Count);
        AssertRowSuccess(result.AsSuccess, organizationUser.Id);
        AssertRowError<AlreadyHasPamAccess>(result.AsSuccess, invalidUser.Id);
        AssertRowError<OrganizationUserNotFound>(result.AsSuccess, missingId);
        Assert.False(invalidUser.AccessPam);
        await AssertGrantedAsync(sutProvider, organizationUser);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnablePamAsync_NoValidResults_ReturnsThemWithoutReservingOrSaving(Organization organization,
        Guid missingId, SutProvider<BulkEnablePamCommand> sutProvider)
    {
        var invalidUser = CreateOrganizationUser(organization);
        ArrangeValidation(sutProvider,
            InvalidResult(missingId, new OrganizationUserNotFound()),
            InvalidResult(invalidUser.Id, new CannotGrantPamToRevokedUser()));

        var result = await sutProvider.Sut.BulkEnablePamAsync(CreateRequest(organization, [invalidUser], missingId));

        Assert.True(result.IsSuccess);
        AssertRowError<OrganizationUserNotFound>(result.AsSuccess, missingId);
        AssertRowError<CannotGrantPamToRevokedUser>(result.AsSuccess, invalidUser.Id);
        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default!, default);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceManyAsync(default!);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnablePamAsync_ReservationFails_ReturnsTheReservationErrorAndGrantsNobody(
        Organization organization, SutProvider<BulkEnablePamCommand> sutProvider)
    {
        var organizationUsers = Enumerable.Range(0, 2).Select(_ => CreateOrganizationUser(organization)).ToList();
        var invalidUser = CreateOrganizationUser(organization);
        ArrangeValidation(sutProvider,
            [.. organizationUsers.Select(ValidResult), InvalidResult(invalidUser.Id, new AlreadyHasPamAccess())]);
        ArrangeReservation(sutProvider, organization,
            new PrivilegedControlsSeatReservationResult(new CannotAutoscalePrivilegedControlsSeatsOnSelfHostError()));

        var result = await sutProvider.Sut.BulkEnablePamAsync(
            CreateRequest(organization, [.. organizationUsers, invalidUser]));

        Assert.True(result.IsError);
        Assert.IsType<CannotAutoscalePrivilegedControlsSeatsOnSelfHostError>(result.AsError);
        Assert.All(organizationUsers, organizationUser => Assert.False(organizationUser.AccessPam));
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceManyAsync(default!);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnablePamAsync_ReservesSeatsOnlyForMembersThatOccupyOne(Organization organization,
        SutProvider<BulkEnablePamCommand> sutProvider)
    {
        var organizationUsers = new[]
        {
            OrganizationUserStatusType.Invited, OrganizationUserStatusType.Accepted,
            OrganizationUserStatusType.Confirmed, OrganizationUserStatusType.Staged
        }.Select(status => CreateOrganizationUser(organization, status)).ToList();
        ArrangeValidation(sutProvider, [.. organizationUsers.Select(ValidResult)]);
        ArrangeReservation(sutProvider, organization, new PrivilegedControlsSeatReservationResult());

        await sutProvider.Sut.BulkEnablePamAsync(CreateRequest(organization, organizationUsers));

        await sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .Received(1)
            .RunAsync(organization, 3);
        await AssertGrantedAsync(sutProvider, [.. organizationUsers]);
    }

    private static OrganizationUser CreateOrganizationUser(Organization organization,
        OrganizationUserStatusType status = OrganizationUserStatusType.Confirmed) =>
        new() { Id = Guid.NewGuid(), OrganizationId = organization.Id, Status = status, AccessPam = false };

    private static BulkEnablePamRequest CreateRequest(Organization organization,
        IEnumerable<OrganizationUser> organizationUsers, params Guid[] missingIds) =>
        new(organization, organizationUsers
            .Select(organizationUser => KeyValuePair.Create(organizationUser.Id, (OrganizationUser?)organizationUser))
            .Concat(missingIds.Select(id => KeyValuePair.Create(id, (OrganizationUser?)null)))
            .ToDictionary());

    private static BulkCommandResult<OrganizationUser> ValidResult(OrganizationUser organizationUser) =>
        new(organizationUser.Id, organizationUser);

    private static BulkCommandResult<OrganizationUser> InvalidResult(Guid id, Error error) => new(id, error);

    private static void ArrangeValidation(SutProvider<BulkEnablePamCommand> sutProvider,
        params BulkCommandResult<OrganizationUser>[] validationResults) =>
        sutProvider.GetDependency<IBulkEnablePamValidator>()
            .Validate(Arg.Any<BulkEnablePamRequest>())
            .Returns(validationResults);

    private static void ArrangeReservation(SutProvider<BulkEnablePamCommand> sutProvider, Organization organization,
        PrivilegedControlsSeatReservationResult reservation) =>
        sutProvider.GetDependency<IReservePrivilegedControlsSeatsCommand>()
            .RunAsync(organization, Arg.Any<int>())
            .Returns(reservation);

    private static void AssertRowSuccess(IEnumerable<BulkCommandResult> rows, Guid id) =>
        Assert.True(Assert.Single(rows, r => r.Id == id).Result.IsSuccess);

    private static void AssertRowError<TError>(IEnumerable<BulkCommandResult> rows, Guid id) where TError : Error
    {
        var row = Assert.Single(rows, r => r.Id == id);
        Assert.True(row.Result.IsError);
        Assert.IsType<TError>(row.Result.AsError);
    }

    private static async Task AssertGrantedAsync(SutProvider<BulkEnablePamCommand> sutProvider,
        params OrganizationUser[] organizationUsers) =>
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .ReplaceManyAsync(Arg.Is<IEnumerable<OrganizationUser>>(users =>
                users.Select(u => u.Id).Order().SequenceEqual(organizationUsers.Select(u => u.Id).Order())
                && users.All(u => u.AccessPam)));
}
