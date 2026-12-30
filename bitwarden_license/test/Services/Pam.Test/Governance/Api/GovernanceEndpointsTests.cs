using Bit.Core.Auth.Identity;
using Bit.Core.Models.Api;
using Bit.Services.Pam.AccessConnector.Api.Endpoints.Handlers;
using Bit.Services.Pam.AccessConnector.Rotation.Api.Endpoints.Handlers;
using Bit.Services.Pam.Api.Authorization;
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

    private static List<IAuthorizationRequirement> RequirementsFor(Endpoint endpoint) =>
    [
        .. endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>().SelectMany(policy => policy.Requirements),
        .. endpoint.Metadata.GetOrderedMetadata<IAuthorizationRequirementData>().SelectMany(data => data.GetRequirements())
    ];

    [Theory]
    [InlineData("Pam_Governance_GetSummary", "summary")]
    [InlineData("Pam_Governance_GetGatingGaps", "gating-gaps")]
    public void MapPamEndpoints_RegistersTheRoute_InTheInternalDoc(string name, string path)
    {
        var endpoint = Assert.Single(GovernanceEndpoints(),
            e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);

        Assert.Equal($"organizations/{{orgId:guid}}/governance-coverage/{path}", endpoint.RoutePattern.RawText?.Trim('/'));
        Assert.Equal(["GET"], endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
        Assert.Equal("internal", endpoint.Metadata.GetMetadata<IEndpointGroupNameMetadata>()?.EndpointGroupName);
    }

    [Fact]
    public void GovernanceRoutes_AreAuthorizedByViewGovernanceRequirement_AndNothingNarrower()
    {
        foreach (var endpoint in GovernanceEndpoints())
        {
            var requirements = RequirementsFor(endpoint);

            Assert.Contains(requirements, r => r is ViewGovernanceRequirement);
            Assert.DoesNotContain(requirements, r => r is ManageAccessRulesRequirement or AccessAuditTrailRequirement);
            Assert.Contains(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(),
                data => data.Policy == Policies.Application);
        }
    }

    [Fact]
    public void GovernanceRoutes_DocumentErrorResponseModel_For404()
    {
        Assert.All(GovernanceEndpoints(), endpoint => Assert.Contains(
            endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>(),
            p => p.StatusCode == StatusCodes.Status404NotFound && p.Type == typeof(ErrorResponseModel)));
    }

    [Fact]
    public void Handler_GetSummary_ReturnsTheSummaryResponseModel()
    {
        var method = typeof(GovernanceEndpointsHandler).GetMethod(nameof(GovernanceEndpointsHandler.GetSummary));

        Assert.NotNull(method);
        Assert.Equal(typeof(Task<GovernanceSummaryResponseModel>), method!.ReturnType);
    }
}
