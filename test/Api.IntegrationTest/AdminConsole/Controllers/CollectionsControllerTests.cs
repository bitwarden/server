using System.Net;
using System.Text.Json;
using Bit.Api.AdminConsole.Models.Public.Request;
using Bit.Api.AdminConsole.Models.Public.Response;
using Bit.Api.AdminConsole.Public.Models.Request;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Api.Models.Public.Response;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bitwarden.Server.Sdk.Features;
using Xunit;

namespace Bit.Api.IntegrationTest.AdminConsole.Controllers;

public class CollectionsControllerTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{

    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;

    private string _ownerEmail = null!;
    private Organization _organization = null!;
    private OrganizationUser _organizationOwner = null!;

    public CollectionsControllerTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _factory.SubstituteService<IPushNotificationService>(_ => { });
        _factory.SubstituteService<IFeatureService>(_ => { });
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
    }

    public async Task InitializeAsync()
    {
        _ownerEmail = $"integration-test{Guid.NewGuid()}@example.com";
        await _factory.LoginWithNewAccount(_ownerEmail);

        (_organization, _organizationOwner) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually,
            ownerEmail: _ownerEmail,
            passwordManagerSeats: 10,
            paymentMethod: PaymentMethodType.Card);

        await _loginHelper.LoginWithOrganizationApiKeyAsync(_organization.Id);
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task CreateCollectionWithMultipleUsersAndVariedPermissions_Success()
    {
        // Arrange
        _organization.AllowAdminAccessToAllCollectionItems = true;
        await _factory.GetService<IOrganizationRepository>().UpsertAsync(_organization);

        var groupRepository = _factory.GetService<IGroupRepository>();
        var group = await groupRepository.CreateAsync(new Group
        {
            OrganizationId = _organization.Id,
            Name = "CollectionControllerTests.CreateCollectionWithMultipleUsersAndVariedPermissions_Success",
            ExternalId = $"CollectionControllerTests.CreateCollectionWithMultipleUsersAndVariedPermissions_Success{Guid.NewGuid()}",
        });

        var (_, user) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(
            _factory,
            _organization.Id,
            OrganizationUserType.User);

        var collection = await OrganizationTestHelpers.CreateCollectionAsync(
            _factory,
            _organization.Id,
            "Shared Collection with a group",
            externalId: "shared-collection-with-group",
            groups:
            [
                new CollectionAccessSelection { Id = group.Id, ReadOnly = false, HidePasswords = false, Manage = true }
            ],
            users:
            [
                new CollectionAccessSelection { Id = user.Id, ReadOnly = false, HidePasswords = false, Manage = true }
            ]);

        var getCollectionsResponse = await _client.GetFromJsonAsync<ListResponseModel<CollectionResponseModel>>("public/collections");
        var getCollectionResponse = await _client.GetFromJsonAsync<CollectionResponseModel>($"public/collections/{collection.Id}");

        var firstCollection = getCollectionsResponse.Data.First(x => x.ExternalId == "shared-collection-with-group");

        var update = new CollectionUpdateRequestModel
        {
            ExternalId = firstCollection.ExternalId,
            Groups = firstCollection.Groups?.Select(x => new AssociationWithPermissionsRequestModel
            {
                Id = x.Id,
                ReadOnly = x.ReadOnly,
                HidePasswords = x.HidePasswords,
                Manage = x.Manage
            }),
        };

        await _client.PutAsJsonAsync($"public/collections/{firstCollection.Id}", update);

        var result = await _factory.GetService<ICollectionRepository>()
            .GetByIdWithAccessAsync(firstCollection.Id);

        Assert.NotNull(result);
        Assert.NotEmpty(result.Item2.Groups);
        Assert.NotEmpty(result.Item2.Users);
    }

    [Fact]
    public async Task List_ExcludesDefaultUserCollections_IncludesGroupsAndUsers()
    {
        // Arrange
        var collectionRepository = _factory.GetService<ICollectionRepository>();
        var groupRepository = _factory.GetService<IGroupRepository>();

        var defaultCollection = new Collection
        {
            OrganizationId = _organization.Id,
            Name = "My Items",
            Type = CollectionType.DefaultUserCollection
        };
        await collectionRepository.CreateAsync(defaultCollection, null, null);

        var group = await groupRepository.CreateAsync(new Group
        {
            OrganizationId = _organization.Id,
            Name = "Test Group",
            ExternalId = $"test-group-{Guid.NewGuid()}",
        });

        var (_, user) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(
            _factory,
            _organization.Id,
            OrganizationUserType.User);

        var sharedCollection = await OrganizationTestHelpers.CreateCollectionAsync(
            _factory,
            _organization.Id,
            "Shared Collection with Access",
            externalId: "shared-collection-with-access",
            groups:
            [
                new CollectionAccessSelection { Id = group.Id, ReadOnly = false, HidePasswords = false, Manage = true }
            ],
            users:
            [
                new CollectionAccessSelection { Id = user.Id, ReadOnly = true, HidePasswords = true, Manage = false }
            ]);

        // Act
        var response = await _client.GetFromJsonAsync<ListResponseModel<CollectionResponseModel>>("public/collections");

        // Assert
        Assert.NotNull(response);

        Assert.DoesNotContain(response.Data, c => c.Id == defaultCollection.Id);

        var collectionResponse = response.Data.First(c => c.Id == sharedCollection.Id);
        Assert.NotNull(collectionResponse.Groups);
        Assert.Single(collectionResponse.Groups);

        var groupResponse = collectionResponse.Groups.First();
        Assert.Equal(group.Id, groupResponse.Id);
        Assert.False(groupResponse.ReadOnly);
        Assert.False(groupResponse.HidePasswords);
        Assert.True(groupResponse.Manage);
    }

    [Fact]
    public async Task Get_CollectionBelongsToRouteOrg_ReturnsOk()
    {
        var collection = await OrganizationTestHelpers.CreateCollectionAsync(
            _factory,
            _organization.Id,
            "Same Org Collection",
            users:
            [
                new CollectionAccessSelection { Id = _organizationOwner.Id, ReadOnly = false, HidePasswords = false, Manage = true }
            ]);

        await _loginHelper.LoginAsync(_ownerEmail);

        var response = await _client.GetAsync(
            $"organizations/{_organization.Id}/collections/{collection.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetAllWithAccess_AsOwner_ReturnsBothSharedAndDefaultCollections()
    {
        // Arrange
        await _loginHelper.LoginAsync(_ownerEmail);

        var collectionRepository = _factory.GetService<ICollectionRepository>();
        var groupRepository = _factory.GetService<IGroupRepository>();

        var group = await groupRepository.CreateAsync(new Group
        {
            OrganizationId = _organization.Id,
            Name = $"GetAllWithAccess-Group-{Guid.NewGuid()}",
            ExternalId = $"GetAllWithAccess-Group-{Guid.NewGuid()}",
        });

        // Shared collection with a user grant
        var sharedExternalId = $"Shared-External-{Guid.NewGuid()}";
        var sharedCollection = await OrganizationTestHelpers.CreateCollectionAsync(
            _factory,
            _organization.Id,
            $"Shared-{Guid.NewGuid()}",
            users:
            [
                new CollectionAccessSelection { Id = _organizationOwner.Id, ReadOnly = true, HidePasswords = false, Manage = false }
            ],
            externalId: sharedExternalId);

        // Default user collection
        var defaultCollection = new Collection
        {
            OrganizationId = _organization.Id,
            Name = $"Default-{Guid.NewGuid()}",
            Type = CollectionType.DefaultUserCollection
        };
        await collectionRepository.CreateAsync(defaultCollection, null,
        [
            new CollectionAccessSelection { Id = _organizationOwner.Id, ReadOnly = false, HidePasswords = false, Manage = true }
        ]);

        // Collection reachable only through a group grant
        var groupOnlyCollection = await OrganizationTestHelpers.CreateCollectionAsync(
            _factory,
            _organization.Id,
            $"GroupOnly-{Guid.NewGuid()}",
            groups:
            [
                new CollectionAccessSelection { Id = group.Id, ReadOnly = false, HidePasswords = false, Manage = true }
            ]);

        // Collection with no assignments
        var unassignedCollection = await OrganizationTestHelpers.CreateCollectionAsync(
            _factory,
            _organization.Id,
            $"Unassigned-{Guid.NewGuid()}");

        // Act
        var httpResponse = await _client.GetAsync($"organizations/{_organization.Id}/collections/access");

        // Assert
        Assert.Equal(HttpStatusCode.OK, httpResponse.StatusCode);

        using var jsonDoc = JsonDocument.Parse(await httpResponse.Content.ReadAsStringAsync());
        var data = jsonDoc.RootElement.GetProperty("data").EnumerateArray().ToList();

        // The response carries only the fields the reports read
        string[] collectionProps = ["id", "organizationId", "name", "externalId", "type", "defaultUserCollectionEmail", "users", "groups", "object"];
        string[] assignmentProps = ["id", "readOnly", "hidePasswords", "manage"];
        Assert.All(data, c =>
        {
            Assert.Equal(collectionProps.Order(), c.EnumerateObject().Select(p => p.Name).Order());
            Assert.Equal("collectionAccessReport", c.GetProperty("object").GetString());
            var assignments = c.GetProperty("users").EnumerateArray().Concat(c.GetProperty("groups").EnumerateArray());
            Assert.All(assignments, a =>
                Assert.Equal(assignmentProps.Order(), a.EnumerateObject().Select(p => p.Name).Order()));
        });

        var sharedResult = Assert.Single(data, c => c.GetProperty("id").GetGuid() == sharedCollection.Id);
        Assert.Equal((int)CollectionType.SharedCollection, sharedResult.GetProperty("type").GetInt32());
        Assert.Equal(sharedCollection.Name, sharedResult.GetProperty("name").GetString());
        Assert.Equal(_organization.Id, sharedResult.GetProperty("organizationId").GetGuid());
        Assert.Equal(sharedExternalId, sharedResult.GetProperty("externalId").GetString());
        Assert.Equal(JsonValueKind.Null, sharedResult.GetProperty("defaultUserCollectionEmail").ValueKind);
        var sharedUser = Assert.Single(sharedResult.GetProperty("users").EnumerateArray());
        Assert.Equal(_organizationOwner.Id, sharedUser.GetProperty("id").GetGuid());
        Assert.True(sharedUser.GetProperty("readOnly").GetBoolean());
        Assert.False(sharedUser.GetProperty("hidePasswords").GetBoolean());
        Assert.False(sharedUser.GetProperty("manage").GetBoolean());
        Assert.Empty(sharedResult.GetProperty("groups").EnumerateArray());

        // A My Items collection is returned with its owner as a user assignment
        var defaultResult = Assert.Single(data, c => c.GetProperty("id").GetGuid() == defaultCollection.Id);
        Assert.Equal((int)CollectionType.DefaultUserCollection, defaultResult.GetProperty("type").GetInt32());
        var defaultUser = Assert.Single(defaultResult.GetProperty("users").EnumerateArray());
        Assert.Equal(_organizationOwner.Id, defaultUser.GetProperty("id").GetGuid());
        Assert.True(defaultUser.GetProperty("manage").GetBoolean());

        var groupOnlyResult = Assert.Single(data, c => c.GetProperty("id").GetGuid() == groupOnlyCollection.Id);
        Assert.Equal((int)CollectionType.SharedCollection, groupOnlyResult.GetProperty("type").GetInt32());
        var groupOnlyGroup = Assert.Single(groupOnlyResult.GetProperty("groups").EnumerateArray());
        Assert.Equal(group.Id, groupOnlyGroup.GetProperty("id").GetGuid());
        Assert.True(groupOnlyGroup.GetProperty("manage").GetBoolean());
        Assert.Empty(groupOnlyResult.GetProperty("users").EnumerateArray());

        var unassignedResult = Assert.Single(data, c => c.GetProperty("id").GetGuid() == unassignedCollection.Id);
        Assert.Equal(JsonValueKind.Array, unassignedResult.GetProperty("users").ValueKind);
        Assert.Empty(unassignedResult.GetProperty("users").EnumerateArray());
        Assert.Equal(JsonValueKind.Array, unassignedResult.GetProperty("groups").ValueKind);
        Assert.Empty(unassignedResult.GetProperty("groups").EnumerateArray());
    }

    [Fact]
    public async Task GetAllWithAccess_AsUserWithoutAccessReports_ReturnsUnauthorized()
    {
        var (userEmail, _) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(
            _factory,
            _organization.Id,
            OrganizationUserType.User);

        await _loginHelper.LoginAsync(userEmail);

        var response = await _client.GetAsync(
            $"organizations/{_organization.Id}/collections/access");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
