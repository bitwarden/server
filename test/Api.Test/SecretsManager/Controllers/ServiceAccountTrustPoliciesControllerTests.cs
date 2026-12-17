using System.Security.Claims;
using Bit.Api.SecretsManager.Controllers;
using Bit.Api.SecretsManager.Models.Request;
using Bit.Core.Auth.Identity;
using Bit.Core.Context;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.SecretsManager.AuthorizationRequirements;
using Bit.Core.SecretsManager.Commands.TrustPolicies.Interfaces;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Queries.TrustPolicies.Interfaces;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.AspNetCore.Authorization;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.SecretsManager.Controllers;

[ControllerCustomize(typeof(ServiceAccountTrustPoliciesController))]
[SutProviderCustomize]
public class ServiceAccountTrustPoliciesControllerTests
{
    private static void Authorize(SutProvider<ServiceAccountTrustPoliciesController> sutProvider,
        ServiceAccount serviceAccount, bool succeeded)
    {
        sutProvider.GetDependency<IServiceAccountRepository>().GetByIdAsync(serviceAccount.Id).Returns(serviceAccount);
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(Guid.NewGuid());
        sutProvider.GetDependency<IAuthorizationService>()
            .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), serviceAccount,
                Arg.Is<IEnumerable<IAuthorizationRequirement>>(r => r.Contains(ServiceAccountOperations.Update)))
            .Returns(succeeded ? AuthorizationResult.Success() : AuthorizationResult.Failed());
    }

    private static ServiceAccountTrustPolicyCreateRequestModel Request() => new()
    {
        Name = "2.AAAA|BBBB|CCCC",
        IssuerUrl = "https://issuer.example.com",
        Template = "kubernetes",
        Namespace = "ns",
        ServiceAccount = "sa",
    };

    [Theory, BitAutoData]
    public async Task List_Authorized_ReturnsPolicies(
        SutProvider<ServiceAccountTrustPoliciesController> sutProvider, ServiceAccount serviceAccount,
        ServiceAccountTrustPolicy policy)
    {
        Authorize(sutProvider, serviceAccount, true);
        sutProvider.GetDependency<IGetServiceAccountTrustPoliciesQuery>()
            .GetByServiceAccountAsync(serviceAccount).Returns(new[] { policy });

        var result = await sutProvider.Sut.ListAsync(serviceAccount.Id);

        Assert.Single(result.Data);
    }

    [Theory, BitAutoData]
    public async Task List_OtherOrgServiceAccount_ThrowsNotFound(
        SutProvider<ServiceAccountTrustPoliciesController> sutProvider, ServiceAccount serviceAccount)
    {
        Authorize(sutProvider, serviceAccount, false);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.ListAsync(serviceAccount.Id));
        await sutProvider.GetDependency<IGetServiceAccountTrustPoliciesQuery>().DidNotReceiveWithAnyArgs()
            .GetByServiceAccountAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task List_ServiceAccountMissing_ThrowsNotFound(
        SutProvider<ServiceAccountTrustPoliciesController> sutProvider, Guid id)
    {
        sutProvider.GetDependency<IServiceAccountRepository>().GetByIdAsync(id).Returns((ServiceAccount?)null);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.ListAsync(id));
    }

    [Theory, BitAutoData]
    public async Task List_SelfHosted_ThrowsNotFound(
        SutProvider<ServiceAccountTrustPoliciesController> sutProvider, ServiceAccount serviceAccount)
    {
        Authorize(sutProvider, serviceAccount, true);
        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(true);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.ListAsync(serviceAccount.Id));
    }

    [Theory, BitAutoData]
    public async Task Create_Authorized_CallsCommandAndMapsNamespaceAndServiceAccount(
        SutProvider<ServiceAccountTrustPoliciesController> sutProvider, ServiceAccount serviceAccount)
    {
        Authorize(sutProvider, serviceAccount, true);
        var request = Request();
        sutProvider.GetDependency<ICreateServiceAccountTrustPolicyCommand>()
            .CreateAsync(serviceAccount, request.Name, request.IssuerUrl, "kubernetes", "ns", "sa")
            .Returns(ci => new ServiceAccountTrustPolicy
            {
                Id = Guid.NewGuid(),
                ServiceAccountId = serviceAccount.Id,
                OrganizationId = serviceAccount.OrganizationId,
                Name = request.Name,
                IssuerUrl = request.IssuerUrl,
                Template = "kubernetes",
                ConditionsJson = "{\"v\":1,\"conditions\":[{\"path\":[\"sub\"],\"op\":\"equals\",\"value\":\"system:serviceaccount:ns:sa\"}]}",
            });

        var result = await sutProvider.Sut.CreateAsync(serviceAccount.Id, request);

        Assert.Equal("ns", result.Namespace);
        Assert.Equal("sa", result.ServiceAccount);
        await sutProvider.GetDependency<IEventService>().Received(1).LogServiceAccountEventAsync(
            Arg.Any<Guid>(), Arg.Is<List<ServiceAccount>>(l => l.Count == 1 && l[0].Id == serviceAccount.Id),
            EventType.ServiceAccount_TrustPolicy_Created, Arg.Any<IdentityClientType>(), Arg.Any<DateTime?>());
    }

    [Theory, BitAutoData]
    public async Task Create_OtherOrgServiceAccount_ThrowsNotFound(
        SutProvider<ServiceAccountTrustPoliciesController> sutProvider, ServiceAccount serviceAccount)
    {
        Authorize(sutProvider, serviceAccount, false);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.CreateAsync(serviceAccount.Id, Request()));
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogServiceAccountEventAsync(
            default, default!, default, default);
        await sutProvider.GetDependency<ICreateServiceAccountTrustPolicyCommand>().DidNotReceiveWithAnyArgs()
            .CreateAsync(default!, default!, default!, default!, default, default);
    }

    [Theory, BitAutoData]
    public async Task Delete_Authorized_CallsCommand(
        SutProvider<ServiceAccountTrustPoliciesController> sutProvider, ServiceAccount serviceAccount, Guid policyId)
    {
        Authorize(sutProvider, serviceAccount, true);

        await sutProvider.Sut.DeleteAsync(serviceAccount.Id, policyId);

        await sutProvider.GetDependency<IDeleteServiceAccountTrustPolicyCommand>().Received(1)
            .DeleteAsync(serviceAccount, policyId);
        await sutProvider.GetDependency<IEventService>().Received(1).LogServiceAccountEventAsync(
            Arg.Any<Guid>(), Arg.Is<List<ServiceAccount>>(l => l.Count == 1 && l[0].Id == serviceAccount.Id),
            EventType.ServiceAccount_TrustPolicy_Deleted, Arg.Any<IdentityClientType>(), Arg.Any<DateTime?>());
    }

    [Theory, BitAutoData]
    public async Task Delete_NotAuthorized_ThrowsNotFound(
        SutProvider<ServiceAccountTrustPoliciesController> sutProvider, ServiceAccount serviceAccount, Guid policyId)
    {
        Authorize(sutProvider, serviceAccount, false);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteAsync(serviceAccount.Id, policyId));
        await sutProvider.GetDependency<IDeleteServiceAccountTrustPolicyCommand>().DidNotReceiveWithAnyArgs()
            .DeleteAsync(default!, default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogServiceAccountEventAsync(
            default, default!, default, default);
    }
}
