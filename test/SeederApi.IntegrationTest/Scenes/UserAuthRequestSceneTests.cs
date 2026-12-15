using System.Net;
using Bit.Core.Auth.Enums;
using Bit.Infrastructure.EntityFramework.Auth.Models;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Bit.Test.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class UserAuthRequestSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;
    private readonly string _playId = Guid.NewGuid().ToString();

    public UserAuthRequestSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateAuthenticatedClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var deleteResponse = await _client.DeleteAsync($"/seed/{_playId}");
        await Assert.SuccessResponseAsync(deleteResponse);
        _client.Dispose();
    }

    [Fact]
    public async Task SeedAsync_AdminApprovalForNonMember_ReturnsBadRequestAndWritesNoRequest()
    {
        var organization = await _factory.SeedOrganizationAsync(_playId);
        var user = await _factory.SeedUserAsync(_playId);

        var response = await _factory.PostSceneRequestAsync(_playId, nameof(UserAuthRequestScene), new UserAuthRequestScene.Request
        {
            UserId = user.UserId,
            Type = AuthRequestType.AdminApproval,
            OrganizationId = organization.OrganizationId
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await AnyAuthRequestForUserAsync(user.UserId));
    }

    [Fact]
    public async Task SeedAsync_AuthenticateAndUnlock_StoresPendingRequest()
    {
        var user = await _factory.SeedUserAsync(_playId);

        var result = await _factory.PostSceneAsync(_playId, nameof(UserAuthRequestScene), new UserAuthRequestScene.Request
        {
            UserId = user.UserId,
            Type = AuthRequestType.AuthenticateAndUnlock
        });

        var authRequestId = result.GetProperty("authRequestId").GetGuid();
        var stored = await GetAuthRequestAsync(authRequestId);
        Assert.Equal(user.UserId, stored.UserId);
        Assert.Equal(AuthRequestType.AuthenticateAndUnlock, stored.Type);
        Assert.Null(stored.OrganizationId);
        AssertPending(stored);
    }

    [Fact]
    public async Task SeedAsync_AdminApprovalForConfirmedMember_StoresPendingRequest()
    {
        var organization = await _factory.SeedOrganizationAsync(_playId);
        var owner = organization.Owner;

        var result = await _factory.PostSceneAsync(_playId, nameof(UserAuthRequestScene), new UserAuthRequestScene.Request
        {
            UserId = owner.UserId,
            Type = AuthRequestType.AdminApproval,
            OrganizationId = organization.OrganizationId
        });

        var authRequestId = result.GetProperty("authRequestId").GetGuid();
        var stored = await GetAuthRequestAsync(authRequestId);
        Assert.Equal(owner.UserId, stored.UserId);
        Assert.Equal(AuthRequestType.AdminApproval, stored.Type);
        Assert.Equal(organization.OrganizationId, stored.OrganizationId);
        AssertPending(stored);
    }

    private static void AssertPending(AuthRequest stored)
    {
        Assert.Equal(25, stored.AccessCode.Length);
        Assert.False(string.IsNullOrEmpty(stored.PublicKey));
        Assert.Null(stored.Approved);
        Assert.Null(stored.ResponseDate);
    }

    private Task<bool> AnyAuthRequestForUserAsync(Guid userId) =>
        _factory.Data.ReadAsync(db => db.AuthRequests.AnyAsync(ar => ar.UserId == userId));

    private Task<AuthRequest> GetAuthRequestAsync(Guid authRequestId) =>
        _factory.Data.ReadAsync(db => db.AuthRequests.SingleAsync(ar => ar.Id == authRequestId));
}
