using System.Net;
using Bit.Api.AdminConsole.Models.Public.Request;
using Bit.Api.AdminConsole.Models.Public.Response;
using Bit.Api.AdminConsole.Public.Models.Request;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Api.Models.Public.Response;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bitwarden.Server.Sdk.Features;
using Xunit;
using CollectionAssignmentsListResponseModel =
    Bit.HttpExtensions.ListResponseModel<Bit.Api.AdminConsole.Models.Response.CollectionAssignmentsResponseModel>;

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
            Type = CollectionType.DefaultUserCollection,
            DefaultUserCollectionEmail = _ownerEmail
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
                new CollectionAccessSelection { Id = group.Id, ReadOnly = false, HidePasswords = true, Manage = false }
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

        var result = await httpResponse.Content
            .ReadFromJsonAsync<CollectionAssignmentsListResponseModel>();
        Assert.NotNull(result);
        var data = result.Data.ToList();

        var sharedResult = Assert.Single(data, c => c.Id == sharedCollection.Id);
        Assert.Equal(CollectionType.SharedCollection, sharedResult.Type);
        Assert.Equal(sharedCollection.Name, sharedResult.Name);
        Assert.Equal(_organization.Id, sharedResult.OrganizationId);
        Assert.Equal(sharedExternalId, sharedResult.ExternalId);
        Assert.Null(sharedResult.DefaultUserCollectionEmail);
        var sharedUser = Assert.Single(sharedResult.Users);
        Assert.Equal(_organizationOwner.Id, sharedUser.Id);
        Assert.True(sharedUser.ReadOnly);
        Assert.False(sharedUser.HidePasswords);
        Assert.False(sharedUser.Manage);
        Assert.Empty(sharedResult.Groups);

        // A My Items collection is returned with its owner as a user assignment
        var defaultResult = Assert.Single(data, c => c.Id == defaultCollection.Id);
        Assert.Equal(CollectionType.DefaultUserCollection, defaultResult.Type);
        Assert.Equal(_ownerEmail, defaultResult.DefaultUserCollectionEmail);
        var defaultUser = Assert.Single(defaultResult.Users);
        Assert.Equal(_organizationOwner.Id, defaultUser.Id);
        Assert.True(defaultUser.Manage);

        var groupOnlyResult = Assert.Single(data, c => c.Id == groupOnlyCollection.Id);
        Assert.Equal(CollectionType.SharedCollection, groupOnlyResult.Type);
        var groupOnlyGroup = Assert.Single(groupOnlyResult.Groups);
        Assert.Equal(group.Id, groupOnlyGroup.Id);
        Assert.False(groupOnlyGroup.ReadOnly);
        Assert.True(groupOnlyGroup.HidePasswords);
        Assert.False(groupOnlyGroup.Manage);
        Assert.Empty(groupOnlyResult.Users);

        var unassignedResult = Assert.Single(data, c => c.Id == unassignedCollection.Id);
        Assert.Empty(unassignedResult.Users);
        Assert.Empty(unassignedResult.Groups);

        // The owner is not a provider user, so no provider access is logged
        Assert.DoesNotContain(await GetOrganizationEventsAsync(), e => e.Type == EventType.Organization_VaultAccessed);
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

    [Fact]
    public async Task GetAllWithAccess_AsProviderUser_LogsProviderAccess()
    {
        // Arrange: a provider user who is not a member of the organization
        var providerUserEmail = $"provider-{Guid.NewGuid()}@example.com";
        await _factory.LoginWithNewAccount(providerUserEmail);
        var provider = await ProviderTestHelpers.CreateProviderAndLinkToOrganizationAsync(
            _factory, _organization.Id, ProviderType.Msp);
        await ProviderTestHelpers.CreateProviderUserAsync(
            _factory, provider.Id, providerUserEmail, ProviderUserType.ProviderAdmin);
        await _loginHelper.LoginAsync(providerUserEmail);

        // Act
        var response = await _client.GetAsync($"organizations/{_organization.Id}/collections/access");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(await GetOrganizationEventsAsync(), e => e.Type == EventType.Organization_VaultAccessed);
    }

    private async Task<IEnumerable<IEvent>> GetOrganizationEventsAsync()
    {
        var events = await _factory.GetService<IEventRepository>().GetManyByOrganizationAsync(
            _organization.Id, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(1),
            new PageOptions { PageSize = 100 });
        return events.Data;
    }
}
