using System.Net;
using Bit.SeederApi.IntegrationTest.ApplicationFactories;
using Bit.SeederApi.Models.Request;
using Duende.IdentityModel.Client;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Utilities;

public class AuthenticatingWithNoConfiguredAccountsTests
    : IClassFixture<NoAccountSeederApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;

    public AuthenticatingWithNoConfiguredAccountsTests(NoAccountSeederApiApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ProtectedEndpoint_WithNoAccountsConfigured_Returns401()
    {
        _client.SetBasicAuthentication("someone", "somepass");
        var response = await _client.PostAsJsonAsync("/query", new QueryRequestModel
        {
            Template = "EmergencyAccessInviteQuery",
            Arguments = System.Text.Json.JsonSerializer.SerializeToElement(new { email = "any@example.com" })
        });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AnonymousEndpoint_WithNoAccountsConfigured_ReturnsOk()
    {
        var response = await _client.GetAsync("/alive");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
