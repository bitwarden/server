using System.Net;
using System.Text.Json;
using Bit.Core.Billing.Services;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.ApplicationFactories;
using Bit.SeederApi.Models.Request;
using Bit.Test.Common.Helpers;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

/// <summary>
/// Reproduces cloud QA/dev, where no licensing certificate is configured and constructing
/// <see cref="ILicensingService"/> throws.
/// </summary>
public class SingleUserSceneLicensingTests : IClassFixture<ThrowingLicensingSeederApiApplicationFactory>, IAsyncLifetime
{
    private readonly ThrowingLicensingSeederApiApplicationFactory _factory;
    private readonly HttpClient _client;

    public SingleUserSceneLicensingTests(ThrowingLicensingSeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateAuthenticatedClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _client.DeleteAsync("/seed");
        _client.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeedEndpoint_CloudSingleUser_DoesNotConstructLicensingService(bool premium)
    {
        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = nameof(SingleUserScene),
            Arguments = JsonSerializer.SerializeToElement(new SingleUserScene.Request
            {
                Email = $"cloud-user-{Guid.NewGuid()}@bitwarden.com",
                Password = "asdfasdfasdf",
                Premium = premium
            })
        }, Guid.NewGuid().ToString());

        await Assert.SuccessResponseAsync(response);
    }

    [Fact]
    public async Task SeedEndpoint_CloudHost_SelfHostedPremium_ReturnsBadRequestWithoutCreatingUser()
    {
        var email = $"cloud-selfhost-{Guid.NewGuid()}@bitwarden.com";

        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = nameof(SingleUserScene),
            Arguments = JsonSerializer.SerializeToElement(new SingleUserScene.Request
            {
                Email = email,
                Password = "asdfasdfasdf",
                Premium = true,
                SelfHosted = true
            })
        }, Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("cloud mode", await response.Content.ReadAsStringAsync());

        // The mangler prefixes the local part, so match on the suffix.
        Assert.False(_factory.UserExistsWithEmailEndingWith(email));
    }
}
