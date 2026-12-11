using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data.Organizations;
using Bit.Services.Pam.Governance.Api.Endpoints.Filters;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using Xunit;

namespace Bit.Services.Pam.Test.Governance.Api;

public class GovernanceEntitlementEndpointFilterTests
{
    private static readonly Guid _orgId = Guid.NewGuid();

    private readonly IOrganizationAbilityCacheService _cache = Substitute.For<IOrganizationAbilityCacheService>();
    private readonly GovernanceEntitlementEndpointFilter _sut;
    private bool _reachedHandler;

    public GovernanceEntitlementEndpointFilterTests()
    {
        _sut = new GovernanceEntitlementEndpointFilter(_cache);
    }

    private async Task<object?> InvokeAsync()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.RouteValues["orgId"] = _orgId.ToString();
        return await _sut.InvokeAsync(
            new DefaultEndpointFilterInvocationContext(httpContext),
            _ =>
            {
                _reachedHandler = true;
                return ValueTask.FromResult<object?>("ok");
            });
    }

    [Fact]
    public async Task InvokeAsync_EnabledOrganizationWithPam_ReachesTheHandler()
    {
        _cache.GetOrganizationAbilityAsync(_orgId).Returns(new OrganizationAbility { Enabled = true, UsePam = true });

        Assert.Equal("ok", await InvokeAsync());
        Assert.True(_reachedHandler);
    }

    [Fact]
    public async Task InvokeAsync_OrganizationWithoutPam_IsNotFound()
    {
        _cache.GetOrganizationAbilityAsync(_orgId).Returns(new OrganizationAbility { Enabled = true, UsePam = false });

        await Assert.ThrowsAsync<NotFoundException>(InvokeAsync);
        Assert.False(_reachedHandler);
    }

    [Fact]
    public async Task InvokeAsync_DisabledOrExpiredOrganization_IsNotFound()
    {
        _cache.GetOrganizationAbilityAsync(_orgId).Returns(new OrganizationAbility { Enabled = false, UsePam = true });

        await Assert.ThrowsAsync<NotFoundException>(InvokeAsync);
        Assert.False(_reachedHandler);
    }

    [Fact]
    public async Task InvokeAsync_UnknownOrganization_IsNotFound()
    {
        _cache.GetOrganizationAbilityAsync(_orgId).Returns((OrganizationAbility?)null);

        await Assert.ThrowsAsync<NotFoundException>(InvokeAsync);
        Assert.False(_reachedHandler);
    }
}
