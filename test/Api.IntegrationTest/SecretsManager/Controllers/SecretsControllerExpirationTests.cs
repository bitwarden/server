using System.Net;
using System.Text.Json;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.SecretsManager.Helpers;
using Bit.Api.Models.Response;
using Bit.Api.SecretsManager.Models.Request;
using Bit.Api.SecretsManager.Models.Response;
using Bit.Core;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Repositories;
using Bitwarden.Server.Sdk.Features;
using NSubstitute;
using Xunit;

namespace Bit.Api.IntegrationTest.SecretsManager.Controllers;

/// <summary>
/// Secret expiration with the feature flag turned on. What happens with the flag turned off is
/// covered in <see cref="SecretsControllerTests"/>, which runs without the flag.
/// </summary>
public class SecretsControllerExpirationTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private readonly string _mockEncryptedString =
        "2.3Uk+WNBIoU5xzmVFNcoWzz==|1MsPIYuRfdOHfu/0uY6H2Q==|/98sp4wb6pHP1VTZ9JcNCYgQjEUMFPlqJgCwRk1YXKg=";

    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly ISecretRepository _secretRepository;
    private readonly IProjectRepository _projectRepository;
    private readonly IAccessPolicyRepository _accessPolicyRepository;
    private readonly LoginHelper _loginHelper;

    private string _email = null!;
    private SecretsManagerOrganizationHelper _organizationHelper = null!;

    public SecretsControllerExpirationTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        // The flag has to be set before CreateClient builds the test server.
        _factory.SubstituteService<IFeatureService>(featureService =>
        {
            featureService
                .IsEnabled(FeatureFlagKeys.SecretExpiration)
                .Returns(true);
        });
        _client = _factory.CreateClient();
        _secretRepository = _factory.GetService<ISecretRepository>();
        _projectRepository = _factory.GetService<IProjectRepository>();
        _accessPolicyRepository = _factory.GetService<IAccessPolicyRepository>();
        _loginHelper = new LoginHelper(_factory, _client);
    }

    public async Task InitializeAsync()
    {
        _email = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(_email);
        _organizationHelper = new SecretsManagerOrganizationHelper(_factory, _email);
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Create_WithoutExpiresAt_ReturnsNoDateAndNoStatus()
    {
        var org = await InitializeAndLoginAsAdminAsync();

        var response = await _client.PostAsJsonAsync($"/organizations/{org.Id}/secrets", BuildCreateRequest(null));
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<SecretResponseModel>();

        Assert.Null(result!.ExpiresAt);
        Assert.Null(result.ExpirationStatus);
        Assert.Null((await _secretRepository.GetByIdAsync(result.Id)).ExpiresAt);
    }

    [Fact]
    public async Task Create_WithFutureExpiresAt_SavesAndReturnsIt()
    {
        var org = await InitializeAndLoginAsAdminAsync();
        var expiresAt = DaysFromNow(90);

        var response = await _client.PostAsJsonAsync($"/organizations/{org.Id}/secrets",
            BuildCreateRequest(expiresAt));
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<SecretResponseModel>();

        Assert.Equal(expiresAt, result!.ExpiresAt);
        Assert.Equal(SecretExpirationStatus.Active, result.ExpirationStatus);
        Assert.Equal(expiresAt, (await _secretRepository.GetByIdAsync(result.Id)).ExpiresAt);

        var getResult = await _client.GetFromJsonAsync<SecretResponseModel>($"/secrets/{result.Id}");
        Assert.Equal(expiresAt, getResult!.ExpiresAt);
        Assert.Equal(SecretExpirationStatus.Active, getResult.ExpirationStatus);
    }

    [Fact]
    public async Task Create_WithPastExpiresAt_BadRequest()
    {
        var org = await InitializeAndLoginAsAdminAsync();

        var response = await _client.PostAsJsonAsync($"/organizations/{org.Id}/secrets",
            BuildCreateRequest(DaysFromNow(-1)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Expiration date must be in the future.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Get_SerializesExpirationWithExpectedPropertyNames()
    {
        var org = await InitializeAndLoginAsAdminAsync();
        var secret = await CreateSecretAsync(org.Id, DaysFromNow(5));

        var json = await _client.GetStringAsync($"/secrets/{secret.Id}");
        using var document = JsonDocument.Parse(json);

        Assert.Equal(secret.ExpiresAt, document.RootElement.GetProperty("expiresAt").GetDateTime());
        Assert.Equal((int)SecretExpirationStatus.ExpiringSoon,
            document.RootElement.GetProperty("expirationStatus").GetInt32());
    }

    [Fact]
    public async Task Update_ExpiresAtChangedMissing_KeepsSavedDate()
    {
        var org = await InitializeAndLoginAsAdminAsync();
        var expiresAt = DaysFromNow(90);
        var secret = await CreateSecretAsync(org.Id, expiresAt);

        // This is what an older client sends: no expiration fields at all.
        var response = await _client.PutAsJsonAsync($"/secrets/{secret.Id}", new
        {
            Key = _mockEncryptedString,
            Value = _mockEncryptedString,
            Note = _mockEncryptedString,
        });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<SecretResponseModel>();

        Assert.Equal(expiresAt, result!.ExpiresAt);
        Assert.Equal(expiresAt, (await _secretRepository.GetByIdAsync(secret.Id)).ExpiresAt);
    }

    [Fact]
    public async Task Update_ExpiresAtChangedFalse_IgnoresSentDateEvenIfInThePast()
    {
        var org = await InitializeAndLoginAsAdminAsync();
        var expiresAt = DaysFromNow(90);
        var secret = await CreateSecretAsync(org.Id, expiresAt);

        var request = BuildUpdateRequest(DaysFromNow(-10), expiresAtChanged: false);
        var response = await _client.PutAsJsonAsync($"/secrets/{secret.Id}", request);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<SecretResponseModel>();

        Assert.Equal(expiresAt, result!.ExpiresAt);
        Assert.Equal(expiresAt, (await _secretRepository.GetByIdAsync(secret.Id)).ExpiresAt);
    }

    [Fact]
    public async Task Update_SetChangeAndClearExpiresAt_Success()
    {
        var org = await InitializeAndLoginAsAdminAsync();
        var secret = await CreateSecretAsync(org.Id, null);

        // Set
        var firstDate = DaysFromNow(10);
        var setResult = await PutAndReadAsync(secret.Id, BuildUpdateRequest(firstDate, expiresAtChanged: true));
        Assert.Equal(firstDate, setResult.ExpiresAt);
        Assert.Equal(SecretExpirationStatus.ExpiringSoon, setResult.ExpirationStatus);
        Assert.Equal(firstDate, (await _secretRepository.GetByIdAsync(secret.Id)).ExpiresAt);

        // Change
        var secondDate = DaysFromNow(200);
        var changeResult = await PutAndReadAsync(secret.Id, BuildUpdateRequest(secondDate, expiresAtChanged: true));
        Assert.Equal(secondDate, changeResult.ExpiresAt);
        Assert.Equal(SecretExpirationStatus.Active, changeResult.ExpirationStatus);
        Assert.Equal(secondDate, (await _secretRepository.GetByIdAsync(secret.Id)).ExpiresAt);

        // Clear
        var clearResult = await PutAndReadAsync(secret.Id, BuildUpdateRequest(null, expiresAtChanged: true));
        Assert.Null(clearResult.ExpiresAt);
        Assert.Null(clearResult.ExpirationStatus);
        Assert.Null((await _secretRepository.GetByIdAsync(secret.Id)).ExpiresAt);
    }

    [Fact]
    public async Task Update_PastExpiresAtWithExpiresAtChanged_BadRequest()
    {
        var org = await InitializeAndLoginAsAdminAsync();
        var expiresAt = DaysFromNow(90);
        var secret = await CreateSecretAsync(org.Id, expiresAt);

        var response = await _client.PutAsJsonAsync($"/secrets/{secret.Id}",
            BuildUpdateRequest(DaysFromNow(-1), expiresAtChanged: true));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Expiration date must be in the future.", await response.Content.ReadAsStringAsync());
        Assert.Equal(expiresAt, (await _secretRepository.GetByIdAsync(secret.Id)).ExpiresAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Update_ExpiredSecret_CanStillBeEdited(bool resendSameDateAsChanged)
    {
        var org = await InitializeAndLoginAsAdminAsync();
        var expiredOn = DaysFromNow(-20);
        var secret = await CreateSecretAsync(org.Id, expiredOn);

        // Some clients may send the date they loaded back with the "changed" marker set.
        // That is not a new date, so it must not be turned away for being in the past.
        var request = resendSameDateAsChanged
            ? BuildUpdateRequest(expiredOn, expiresAtChanged: true)
            : BuildUpdateRequest(null, expiresAtChanged: false);
        request.Value =
            "2.3Uk+WNBIoU5xzmVFNcoWzz==|1MsPIYuRfdOHfu/0uY6H2Q==|/98xy4wb6pHP1VTZ9JcNCYgQjEUMFPlqJgCwRk1YXKg=";

        var result = await PutAndReadAsync(secret.Id, request);

        Assert.Equal(request.Value, result.Value);
        Assert.Equal(expiredOn, result.ExpiresAt);
        Assert.Equal(SecretExpirationStatus.Expired, result.ExpirationStatus);

        var saved = await _secretRepository.GetByIdAsync(secret.Id);
        Assert.Equal(request.Value, saved.Value);
        Assert.Equal(expiredOn, saved.ExpiresAt);
    }

    [Fact]
    public async Task ListByOrganization_ReturnsDateAndStatusForEachSecret()
    {
        var org = await InitializeAndLoginAsAdminAsync();
        var expected = await CreateSecretsForEachStatusAsync(org.Id);

        var result = await _client.GetFromJsonAsync<SecretWithProjectsListResponseModel>(
            $"/organizations/{org.Id}/secrets");

        AssertListMatches(expected, result!);
    }

    [Fact]
    public async Task GetSecretsByProject_ReturnsDateAndStatusForEachSecret()
    {
        var org = await InitializeAndLoginAsAdminAsync();
        var project = await _projectRepository.CreateAsync(new Project
        {
            Id = Guid.NewGuid(),
            OrganizationId = org.Id,
            Name = _mockEncryptedString
        });
        var expected = await CreateSecretsForEachStatusAsync(org.Id, project);

        var result = await _client.GetFromJsonAsync<SecretWithProjectsListResponseModel>(
            $"/projects/{project.Id}/secrets");

        AssertListMatches(expected, result!);
    }

    [Fact]
    public async Task TrashList_ReturnsDateAndStatusForEachSecret()
    {
        var org = await InitializeAndLoginAsAdminAsync();
        var expected = await CreateSecretsForEachStatusAsync(org.Id, deleted: true);

        var result = await _client.GetFromJsonAsync<SecretWithProjectsListResponseModel>(
            $"/secrets/{org.Id}/trash");

        AssertListMatches(expected, result!);
    }

    [Fact]
    public async Task GetSecretsByIds_ReturnsDateAndStatus()
    {
        var org = await InitializeAndLoginAsAdminAsync();
        var expected = await CreateSecretsForEachStatusAsync(org.Id);

        var response = await _client.PostAsJsonAsync("/secrets/get-by-ids",
            new GetSecretsRequestModel { Ids = expected.Keys });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ListResponseModel<BaseSecretResponseModel>>();

        Assert.Equal(expected.Count, result!.Data.Count());
        Assert.All(result.Data, item =>
        {
            Assert.Equal(expected[item.Id].ExpiresAt, item.ExpiresAt);
            Assert.Equal(expected[item.Id].Status, item.ExpirationStatus);
        });
    }

    [Fact]
    public async Task GetSecretsSync_ReturnsDateAndStatus()
    {
        var (org, _) = await _organizationHelper.Initialize(true, true, true);
        var apiKeyDetails = await _organizationHelper.CreateNewServiceAccountApiKeyAsync();
        await _loginHelper.LoginWithApiKeyAsync(apiKeyDetails);

        var project = await _projectRepository.CreateAsync(new Project
        {
            Id = Guid.NewGuid(),
            OrganizationId = org.Id,
            Name = _mockEncryptedString
        });
        await _accessPolicyRepository.CreateManyAsync(new List<BaseAccessPolicy>
        {
            new ServiceAccountProjectAccessPolicy
            {
                GrantedProjectId = project.Id,
                ServiceAccountId = apiKeyDetails.ApiKey.ServiceAccountId!.Value,
                Read = true,
                Write = true
            }
        });
        var expected = await CreateSecretsForEachStatusAsync(org.Id, project);

        var result = await _client.GetFromJsonAsync<SecretsSyncResponseModel>(
            $"/organizations/{org.Id}/secrets/sync");

        Assert.True(result!.HasChanges);
        Assert.Equal(expected.Count, result.Secrets!.Data.Count());
        Assert.All(result.Secrets.Data, item =>
        {
            Assert.Equal(expected[item.Id].ExpiresAt, item.ExpiresAt);
            Assert.Equal(expected[item.Id].Status, item.ExpirationStatus);
        });
    }

    private async Task<Bit.Core.AdminConsole.Entities.Organization> InitializeAndLoginAsAdminAsync()
    {
        var (org, _) = await _organizationHelper.Initialize(true, true, true);
        await _loginHelper.LoginAsync(_email);
        return org;
    }

    // Whole seconds only, so the value reads back exactly the same from every database.
    private static DateTime DaysFromNow(int days)
    {
        var now = DateTime.UtcNow.AddDays(days);
        return new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, DateTimeKind.Utc);
    }

    private SecretCreateRequestModel BuildCreateRequest(DateTime? expiresAt) => new()
    {
        Key = _mockEncryptedString,
        Value = _mockEncryptedString,
        Note = _mockEncryptedString,
        ExpiresAt = expiresAt
    };

    private SecretUpdateRequestModel BuildUpdateRequest(DateTime? expiresAt, bool expiresAtChanged) => new()
    {
        Key = _mockEncryptedString,
        Value = _mockEncryptedString,
        Note = _mockEncryptedString,
        ExpiresAt = expiresAt,
        ExpiresAtChanged = expiresAtChanged
    };

    private async Task<SecretResponseModel> PutAndReadAsync(Guid secretId, SecretUpdateRequestModel request)
    {
        var response = await _client.PutAsJsonAsync($"/secrets/{secretId}", request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SecretResponseModel>())!;
    }

    private Task<Secret> CreateSecretAsync(Guid organizationId, DateTime? expiresAt, Project? project = null,
        bool deleted = false) =>
        _secretRepository.CreateWithInitialVersionAsync(new Secret
        {
            OrganizationId = organizationId,
            Key = _mockEncryptedString,
            Value = _mockEncryptedString,
            Note = _mockEncryptedString,
            ExpiresAt = expiresAt,
            DeletedDate = deleted ? DateTime.UtcNow : null,
            Projects = project != null ? new List<Project> { project } : null
        });

    /// <summary>
    /// Creates four secrets: no date, far in the future, inside the "expiring soon" window and
    /// already expired. Returns what each one should come back with, by secret id.
    /// </summary>
    private async Task<Dictionary<Guid, (DateTime? ExpiresAt, SecretExpirationStatus? Status)>>
        CreateSecretsForEachStatusAsync(Guid organizationId, Project? project = null, bool deleted = false)
    {
        var cases = new (DateTime? ExpiresAt, SecretExpirationStatus? Status)[]
        {
            (null, null),
            (DaysFromNow(90), SecretExpirationStatus.Active),
            (DaysFromNow(5), SecretExpirationStatus.ExpiringSoon),
            (DaysFromNow(-5), SecretExpirationStatus.Expired),
        };

        var expected = new Dictionary<Guid, (DateTime? ExpiresAt, SecretExpirationStatus? Status)>();
        foreach (var item in cases)
        {
            var secret = await CreateSecretAsync(organizationId, item.ExpiresAt, project, deleted);
            expected[secret.Id] = item;
        }

        return expected;
    }

    private static void AssertListMatches(
        Dictionary<Guid, (DateTime? ExpiresAt, SecretExpirationStatus? Status)> expected,
        SecretWithProjectsListResponseModel result)
    {
        Assert.Equal(expected.Count, result.Secrets.Count());
        Assert.All(result.Secrets, item =>
        {
            Assert.Equal(expected[item.Id].ExpiresAt, item.ExpiresAt);
            Assert.Equal(expected[item.Id].Status, item.ExpirationStatus);
        });
    }
}
