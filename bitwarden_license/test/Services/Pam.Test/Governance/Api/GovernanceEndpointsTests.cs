using Bit.Core.Auth.Identity;
using Bit.Core.Models.Api;
using Bit.HttpExtensions;
using Bit.Services.Pam.AccessConnector.Api.Endpoints.Handlers;
using Bit.Services.Pam.AccessConnector.Rotation.Api.Endpoints.Handlers;
using Bit.Services.Pam.Api.Endpoints;
using Bit.Services.Pam.Api.Endpoints.Handlers;
using Bit.Services.Pam.Governance.Api.Authorization;
using Bit.Services.Pam.Governance.Api.Endpoints.Handlers;
using Bit.Services.Pam.Governance.Api.Models.Response;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Bit.Services.Pam.Test.Governance.Api;

/// <summary>Pins the governance endpoints' routes, names, methods, authorization and return types.</summary>
public class GovernanceEndpointsTests
{
    private static List<RouteEndpoint> MaterializeEndpoints()
    {
        var builder = WebApplication.CreateSlimBuilder();
        // Unregistered handlers would bind as a request body.
        builder.Services.AddScoped<LeaseEndpointsHandler>();
        builder.Services.AddScoped<AccessRequestEndpointsHandler>();
        builder.Services.AddScoped<AccessRuleEndpointsHandler>();
        builder.Services.AddScoped<CipherLeaseEndpointsHandler>();
        builder.Services.AddScoped<AuditEndpointsHandler>();
        builder.Services.AddScoped<GovernanceEndpointsHandler>();
        builder.Services.AddScoped<AccessConnectorEndpointsHandler>();
        builder.Services.AddScoped<TargetSystemEndpointsHandler>();
        builder.Services.AddScoped<RotationConfigEndpointsHandler>();
        builder.Services.AddScoped<RotationJobEndpointsHandler>();
        builder.Services.AddScoped<RotationAttemptEndpointsHandler>();

        var app = builder.Build();
        app.MapPamEndpoints();

        return ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(dataSource => dataSource.Endpoints)
            .OfType<RouteEndpoint>()
            .ToList();
    }

    private static List<RouteEndpoint> GovernanceEndpoints() =>
        MaterializeEndpoints()
            .Where(e => e.Metadata.GetMetadata<ITagsMetadata>()?.Tags.Contains("Governance") == true)
            .ToList();

    [Fact]
    public void MapPamEndpoints_RegistersTheFiveGovernanceRoutes_InTheInternalDoc()
    {
        var endpoints = GovernanceEndpoints();

        Assert.Equal(5, endpoints.Count);
        Assert.All(endpoints, endpoint =>
            Assert.Equal("internal", endpoint.Metadata.GetMetadata<IEndpointGroupNameMetadata>()?.EndpointGroupName));
    }

    [Theory]
    [InlineData("Pam_Governance_GetSummary", "organizations/{orgId:guid}/pam/governance/summary")]
    [InlineData("Pam_Governance_GetCollectionCoverage", "organizations/{orgId:guid}/pam/governance/coverage/collections")]
    [InlineData("Pam_Governance_GetGatingGaps", "organizations/{orgId:guid}/pam/governance/gating-gaps")]
    [InlineData("Pam_Governance_GetActivity", "organizations/{orgId:guid}/pam/governance/activity")]
    [InlineData("Pam_Governance_GetRuleChanges", "organizations/{orgId:guid}/pam/governance/rule-changes")]
    public void MapPamEndpoints_RegistersExpectedGetRoute(string name, string route)
    {
        var endpoint = Assert.Single(
            MaterializeEndpoints(),
            e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);

        Assert.Equal(route, endpoint.RoutePattern.RawText?.Trim('/'));
        Assert.Equal(["GET"], endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
    }

    private static List<IAuthorizationRequirement> RequirementsFor(Endpoint endpoint) =>
    [
        .. endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>().SelectMany(policy => policy.Requirements),
        .. endpoint.Metadata.GetOrderedMetadata<IAuthorizationRequirementData>().SelectMany(data => data.GetRequirements())
    ];

    [Fact]
    public void GovernanceRoutes_AreAuthorizedByViewGovernanceRequirement_AndNothingNarrower()
    {
        foreach (var endpoint in GovernanceEndpoints())
        {
            var requirements = RequirementsFor(endpoint);

            Assert.Contains(requirements, r => r is ViewGovernanceRequirement);
            Assert.DoesNotContain(requirements, r => r is Bit.Services.Pam.Api.Authorization.ManageAccessRulesRequirement
                or Bit.Services.Pam.Api.Authorization.AccessAuditTrailRequirement);
            Assert.Contains(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(),
                data => data.Policy == Policies.Application);
        }
    }

    [Fact]
    public void GovernanceGroup_DocumentsErrorResponseModel_For400And404()
    {
        var produces = GovernanceEndpoints().First().Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>();

        Assert.Contains(produces, p => p.StatusCode == StatusCodes.Status400BadRequest && p.Type == typeof(ErrorResponseModel));
        Assert.Contains(produces, p => p.StatusCode == StatusCodes.Status404NotFound && p.Type == typeof(ErrorResponseModel));
    }

    [Theory]
    [InlineData(nameof(GovernanceEndpointsHandler.GetSummary), typeof(Task<GovernanceSummaryResponseModel>))]
    [InlineData(nameof(GovernanceEndpointsHandler.GetCollectionCoverage), typeof(Task<GovernanceCoverageListResponseModel>))]
    [InlineData(nameof(GovernanceEndpointsHandler.GetGatingGaps), typeof(Task<GovernanceListResponseModel<GovernanceGatingGapResponseModel>>))]
    [InlineData(nameof(GovernanceEndpointsHandler.GetActivity), typeof(Task<GovernanceActivityResponseModel>))]
    [InlineData(nameof(GovernanceEndpointsHandler.GetRuleChanges), typeof(Task<GovernanceRuleChangeListResponseModel>))]
    public void Handler_HasExpectedReturnType(string methodName, Type expectedReturnType)
    {
        var method = typeof(GovernanceEndpointsHandler).GetMethod(methodName);

        Assert.NotNull(method);
        Assert.Equal(expectedReturnType, method!.ReturnType);
    }

    [Fact]
    public void GovernanceListResponse_IsAListWithATotal()
    {
        var model = new GovernanceListResponseModel<GovernanceGatingGapResponseModel>([], 0, null);

        Assert.IsAssignableFrom<ListResponseModel<GovernanceGatingGapResponseModel>>(model);
        Assert.Equal("list", model.Object);
    }
}
