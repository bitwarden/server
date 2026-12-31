using Bit.Api.Dirt.Public.Controllers;
using Bit.Api.Dirt.Public.Models;
using Bit.Api.Models.Public.Response;
using Bit.Core.Context;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.Dirt.Public.Controllers;

[ControllerCustomize(typeof(EventsController))]
[SutProviderCustomize]
public class EventsControllerTests
{
    [Theory, BitAutoData]
    public async Task List_ServiceAccountIdFilter_ReturnsEventsForMachineAccountInCallersOrganization(
        SutProvider<EventsController> sutProvider, Guid organizationId, Guid serviceAccountId, Guid actingUserId,
        string continuationToken)
    {
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        var events = new List<IEvent>
        {
            // An event the machine account performed.
            new EventMessage
            {
                Type = EventType.Secret_Retrieved,
                OrganizationId = organizationId,
                ServiceAccountId = serviceAccountId,
                Date = DateTime.UtcNow,
            },
            // An event that describes the machine account.
            new EventMessage
            {
                Type = EventType.ServiceAccount_Created,
                OrganizationId = organizationId,
                ActingUserId = actingUserId,
                GrantedServiceAccountId = serviceAccountId,
                Date = DateTime.UtcNow,
            },
        };
        sutProvider.GetDependency<IEventRepository>()
            .GetManyByOrganizationServiceAccountAsync(organizationId, serviceAccountId, Arg.Any<DateTime>(),
                Arg.Any<DateTime>(), Arg.Is<PageOptions>(o => o.ContinuationToken == continuationToken))
            .Returns(new PagedResult<IEvent> { Data = events });

        var result = await sutProvider.Sut.List(new EventFilterRequestModel
        {
            ServiceAccountId = serviceAccountId,
            ContinuationToken = continuationToken,
        });

        var response = GetResponse(result);
        var data = response.Data.ToList();
        Assert.Equal(2, data.Count);
        Assert.Equal(serviceAccountId, data[0].ServiceAccountId);
        Assert.Null(data[0].GrantedServiceAccountId);
        Assert.Null(data[1].ServiceAccountId);
        Assert.Equal(serviceAccountId, data[1].GrantedServiceAccountId);
        Assert.Equal(actingUserId, data[1].ActingUserId);
        await sutProvider.GetDependency<IEventRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByOrganizationAsync(default, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task List_NoFilter_ReturnsOrganizationEvents(
        SutProvider<EventsController> sutProvider, Guid organizationId)
    {
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<IEventRepository>()
            .GetManyByOrganizationAsync(organizationId, Arg.Any<DateTime>(), Arg.Any<DateTime>(),
                Arg.Any<PageOptions>())
            .Returns(new PagedResult<IEvent>());

        var result = await sutProvider.Sut.List(new EventFilterRequestModel());

        Assert.Empty(GetResponse(result).Data);
        await sutProvider.GetDependency<IEventRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByOrganizationServiceAccountAsync(default, default, default, default, default);
    }

    [Theory, BitAutoData]
    public void EventResponseModel_ServiceAccountUserAdded_ExposesMemberAndAffectedMachineAccount(
        Guid organizationUserId, Guid actingUserId, Guid serviceAccountId)
    {
        var model = new EventResponseModel(new EventMessage
        {
            Type = EventType.ServiceAccount_UserAdded,
            OrganizationUserId = organizationUserId,
            ActingUserId = actingUserId,
            GrantedServiceAccountId = serviceAccountId,
        });

        Assert.Equal(organizationUserId, model.MemberId);
        Assert.Equal(actingUserId, model.ActingUserId);
        Assert.Equal(serviceAccountId, model.GrantedServiceAccountId);
        Assert.Null(model.ServiceAccountId);
    }

    private static PagedListResponseModel<EventResponseModel> GetResponse(IActionResult result)
    {
        var jsonResult = Assert.IsType<JsonResult>(result);
        return Assert.IsType<PagedListResponseModel<EventResponseModel>>(jsonResult.Value);
    }
}
