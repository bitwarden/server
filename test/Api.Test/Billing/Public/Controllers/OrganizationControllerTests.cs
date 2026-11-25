using Bit.Api.Billing.Public.Controllers;
using Bit.Api.Billing.Public.Models;
using Bit.Api.Models.Public.Response;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Subscriptions.Schedules;
using Bit.Core.Context;
using Bit.Core.Exceptions;
using Bit.Core.OrganizationFeatures.OrganizationSubscriptions.Interface;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Bit.Api.Test.Billing.Public.Controllers;

public class OrganizationControllerTests
{
    private readonly IOrganizationService _organizationService = Substitute.For<IOrganizationService>();
    private readonly ICurrentContext _currentContext = Substitute.For<ICurrentContext>();
    private readonly IOrganizationRepository _organizationRepository = Substitute.For<IOrganizationRepository>();
    private readonly OrganizationController _sut;

    public OrganizationControllerTests()
    {
        _sut = new OrganizationController(
            _organizationService,
            _currentContext,
            _organizationRepository,
            Substitute.For<IUpdateSecretsManagerSubscriptionCommand>(),
            Substitute.For<ILogger<OrganizationController>>(),
            Substitute.For<IPricingClient>());
    }

    [Fact]
    public async Task PostSubscriptionAsync_Blocked_Returns400WithMessage()
    {
        var organization = new Organization { Id = Guid.NewGuid(), Seats = 5 };
        _currentContext.OrganizationId.Returns(organization.Id);
        _organizationRepository.GetByIdAsync(organization.Id).Returns(organization);
        _organizationService.UpdateSubscription(organization.Id, Arg.Any<int>(), Arg.Any<int?>())
            .ThrowsAsync(new BadRequestException(SelfServeBlockedQuery.ErrorMessage));
        var model = new OrganizationSubscriptionUpdateRequestModel
        {
            PasswordManager = new PasswordManagerSubscriptionUpdateModel { Seats = 10 }
        };

        var result = await _sut.PostSubscriptionAsync(model);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        var error = Assert.IsType<ErrorResponseModel>(badRequest.Value);
        Assert.Equal(SelfServeBlockedQuery.ErrorMessage, error.Message);
    }
}
