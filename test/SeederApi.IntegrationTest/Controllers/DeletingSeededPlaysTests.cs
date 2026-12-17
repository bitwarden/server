using System.Net;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Bit.Test.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Controllers;

public class DeletingSeededPlaysTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;

    public DeletingSeededPlaysTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateAuthenticatedClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task DeleteEndpoint_WithValidPlayId_DeletesTheSeededUser()
    {
        var playId = Guid.NewGuid().ToString();
        var user = await _factory.SeedUserAsync(playId);

        var deleteResponse = await _client.DeleteAsync($"/seed/{playId}");

        await Assert.SuccessResponseAsync(deleteResponse);
        Assert.False(await UserExistsAsync(user.UserId));
    }

    [Fact]
    public async Task DeleteBatchEndpoint_WithValidPlayIds_DeletesEverySeededUser()
    {
        var playIds = new List<string>();
        var userIds = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var playId = Guid.NewGuid().ToString();
            playIds.Add(playId);
            userIds.Add((await _factory.SeedUserAsync(playId)).UserId);
        }

        var deleteResponse = await DeleteBatchAsync(playIds);

        await Assert.SuccessResponseAsync(deleteResponse);
        var result = await deleteResponse.Content.ReadFromJsonAsync<BatchDeleteResponse>();
        Assert.NotNull(result);
        Assert.Equal("Batch delete completed successfully", result.Message);
        foreach (var userId in userIds)
        {
            Assert.False(await UserExistsAsync(userId));
        }
    }

    [Fact]
    public async Task DeleteBatchEndpoint_WithSomeInvalidIds_DeletesTheSeededUser()
    {
        var validPlayId = Guid.NewGuid().ToString();
        var user = await _factory.SeedUserAsync(validPlayId);

        var deleteResponse = await DeleteBatchAsync(
            [validPlayId, Guid.NewGuid().ToString(), Guid.NewGuid().ToString()]);

        await Assert.SuccessResponseAsync(deleteResponse);
        var result = await deleteResponse.Content.ReadFromJsonAsync<BatchDeleteResponse>();
        Assert.NotNull(result);
        Assert.Equal("Batch delete completed successfully", result.Message);
        Assert.False(await UserExistsAsync(user.UserId));
    }

    [Fact]
    public async Task DeleteAllEndpoint_OlderThanAfterTheSeed_DeletesTheSeededUsers()
    {
        var userIds = new List<Guid>();
        for (var i = 0; i < 2; i++)
        {
            userIds.Add((await _factory.SeedUserAsync(Guid.NewGuid().ToString())).UserId);
        }

        var deleteResponse = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/seed")
        {
            Content = JsonContent.Create(DateTime.UtcNow.AddMinutes(1))
        });

        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
        foreach (var userId in userIds)
        {
            Assert.False(await UserExistsAsync(userId));
        }
    }

    private Task<HttpResponseMessage> DeleteBatchAsync(List<string> playIds) =>
        _client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/seed/batch")
        {
            Content = JsonContent.Create(playIds)
        });

    private class BatchDeleteResponse
    {
        public string? Message { get; set; }
    }

    private Task<bool> UserExistsAsync(Guid userId) =>
        _factory.Data.ReadAsync(db => db.Users.AnyAsync(u => u.Id == userId));
}
