using System.Net;
using System.Text.Json;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Repositories;
using Xunit;

namespace Bit.Api.IntegrationTest.Dirt.Controllers;

public class EventsControllerTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;

    private string _callerEmail = null!;
    private Guid _callerId;
    private string _otherEmail = null!;
    private Guid _otherId;

    public EventsControllerTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
    }

    public async Task InitializeAsync()
    {
        (_callerEmail, _callerId) = await CreateUserAsync();
        (_otherEmail, _otherId) = await CreateUserAsync();
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task GetUser_ReturnsOnlyTheCallersEvents()
    {
        await SeedEventAsync(EventType.User_ClientExportedVault, _callerId);
        await SeedEventAsync(EventType.User_ClientExportedVault, _otherId);
        await _loginHelper.LoginAsync(_callerEmail);

        var response = await _client.GetAsync("/events");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var events = await ReadEventsAsync(response);
        Assert.Single(events, e => e.Type == EventType.User_ClientExportedVault);
        Assert.All(events, e => Assert.Equal(_callerId, e.ActingUserId));
    }

    [Fact]
    public async Task GetCipher_PersonalItem_ReturnsEventsToTheOwnerOnly()
    {
        var cipher = await _factory.GetService<ICipherRepository>().CreateAsync(new Cipher
        {
            UserId = _callerId,
            Type = CipherType.Login,
            Data = "{}"
        });
        await SeedEventAsync(EventType.Cipher_ClientViewed, _callerId, cipher.Id);

        await _loginHelper.LoginAsync(_callerEmail);
        var ownerResponse = await _client.GetAsync($"/ciphers/{cipher.Id}/events");
        await _loginHelper.LoginAsync(_otherEmail);
        var otherResponse = await _client.GetAsync($"/ciphers/{cipher.Id}/events");

        Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);
        var ownerEvent = Assert.Single(await ReadEventsAsync(ownerResponse));
        Assert.Equal(EventType.Cipher_ClientViewed, ownerEvent.Type);
        Assert.Equal(HttpStatusCode.NotFound, otherResponse.StatusCode);
    }

    private async Task<(string Email, Guid Id)> CreateUserAsync()
    {
        var email = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(email);
        var user = await _factory.GetService<IUserRepository>().GetByEmailAsync(email);
        Assert.NotNull(user);
        return (email, user.Id);
    }

    private Task SeedEventAsync(EventType type, Guid userId, Guid? cipherId = null)
    {
        return _factory.GetService<IEventRepository>().CreateAsync(new Event
        {
            Date = DateTime.UtcNow,
            Type = type,
            UserId = userId,
            ActingUserId = userId,
            CipherId = cipherId
        });
    }

    private static async Task<List<(EventType Type, Guid ActingUserId)>> ReadEventsAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("data").EnumerateArray()
            .Select(e => ((EventType)e.GetProperty("type").GetInt32(), e.GetProperty("actingUserId").GetGuid()))
            .ToList();
    }
}
