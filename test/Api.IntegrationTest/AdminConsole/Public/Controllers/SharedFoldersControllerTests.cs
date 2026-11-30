using System.Net;
using System.Text.Json.Nodes;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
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

namespace Bit.Api.IntegrationTest.AdminConsole.Public.Controllers;

/// <summary>
/// Runs every scenario against both the new <c>public/shared-folders</c> routes and the deprecated
/// <c>public/collections</c> routes, to show that the two route groups behave identically.
/// </summary>
public class SharedFoldersControllerTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private const string SharedFoldersRoute = "public/shared-folders";
    private const string CollectionsRoute = "public/collections";

    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;

    private Organization _organization = null!;
    private Group _group = null!;

    public SharedFoldersControllerTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _factory.SubstituteService<IPushNotificationService>(_ => { });
        _factory.SubstituteService<IFeatureService>(_ => { });
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
    }

    public async Task InitializeAsync()
    {
        var ownerEmail = $"integration-test{Guid.NewGuid()}@example.com";
        await _factory.LoginWithNewAccount(ownerEmail);

        (_organization, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually,
            ownerEmail: ownerEmail,
            passwordManagerSeats: 10,
            paymentMethod: PaymentMethodType.Card);

        _group = await _factory.GetService<IGroupRepository>().CreateAsync(new Group
        {
            OrganizationId = _organization.Id,
            Name = "Shared folder group",
        });

        await _loginHelper.LoginWithOrganizationApiKeyAsync(_organization.Id);
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData(SharedFoldersRoute, "sharedFolder")]
    [InlineData(CollectionsRoute, "collection")]
    public async Task Get_ReturnsSharedFolderWithGroups(string route, string expectedObject)
    {
        var collection = await CreateCollectionWithGroupAsync();

        var response = await _client.GetAsync($"{route}/{collection.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal(expectedObject, (string?)body["object"]);
        Assert.Equal(collection.Id, (Guid?)body["id"]);
        Assert.Equal(collection.ExternalId, (string?)body["externalId"]);
        var group = Assert.Single(body["groups"]!.AsArray())!;
        Assert.Equal(_group.Id, (Guid?)group["id"]);
        Assert.True((bool?)group["readOnly"]);
        Assert.True((bool?)group["hidePasswords"]);
        Assert.False((bool?)group["manage"]);
    }

    [Theory]
    [InlineData(SharedFoldersRoute)]
    [InlineData(CollectionsRoute)]
    public async Task Get_NonExistentSharedFolder_ReturnsNotFound(string route)
    {
        var response = await _client.GetAsync($"{route}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(SharedFoldersRoute)]
    [InlineData(CollectionsRoute)]
    public async Task Get_DefaultUserCollection_ReturnsNotFound(string route)
    {
        var defaultUserCollection = await CreateDefaultUserCollectionAsync();

        var response = await _client.GetAsync($"{route}/{defaultUserCollection.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(SharedFoldersRoute, "sharedFolder")]
    [InlineData(CollectionsRoute, "collection")]
    public async Task List_ExcludesDefaultUserCollections(string route, string expectedObject)
    {
        var collection = await CreateCollectionWithGroupAsync();
        var defaultUserCollection = await CreateDefaultUserCollectionAsync();

        var response = await _client.GetAsync(route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal("list", (string?)body["object"]);
        var listed = Assert.Single(body["data"]!.AsArray())!;
        Assert.Equal(collection.Id, (Guid?)listed["id"]);
        Assert.Equal(expectedObject, (string?)listed["object"]);
        Assert.NotEqual(defaultUserCollection.Id, (Guid?)listed["id"]);
    }

    [Theory]
    [InlineData(SharedFoldersRoute, "sharedFolder")]
    [InlineData(CollectionsRoute, "collection")]
    public async Task Put_UpdatesExternalIdAndGroups(string route, string expectedObject)
    {
        var collection = await OrganizationTestHelpers.CreateCollectionAsync(_factory, _organization.Id, "Shared folder");

        var response = await _client.PutAsJsonAsync($"{route}/{collection.Id}", new
        {
            externalId = "updated-external-id",
            groups = new[] { new { id = _group.Id, readOnly = false, hidePasswords = false, manage = true } },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal(expectedObject, (string?)body["object"]);
        Assert.Equal("updated-external-id", (string?)body["externalId"]);

        var (updated, access) = await _factory.GetService<ICollectionRepository>().GetByIdWithAccessAsync(collection.Id);
        Assert.Equal("updated-external-id", updated!.ExternalId);
        var group = Assert.Single(access.Groups);
        Assert.Equal(_group.Id, group.Id);
        Assert.False(group.ReadOnly);
        Assert.True(group.Manage);
    }

    [Theory]
    [InlineData(SharedFoldersRoute)]
    [InlineData(CollectionsRoute)]
    public async Task Put_NonExistentSharedFolder_ReturnsNotFound(string route)
    {
        var response = await _client.PutAsJsonAsync($"{route}/{Guid.NewGuid()}", new { externalId = "external-id" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(SharedFoldersRoute)]
    [InlineData(CollectionsRoute)]
    public async Task Delete_DeletesSharedFolder(string route)
    {
        var collection = await OrganizationTestHelpers.CreateCollectionAsync(_factory, _organization.Id, "Shared folder");

        var response = await _client.DeleteAsync($"{route}/{collection.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(await _factory.GetService<ICollectionRepository>().GetByIdAsync(collection.Id));
    }

    [Theory]
    [InlineData(SharedFoldersRoute, "You cannot delete a My Items shared folder.")]
    [InlineData(CollectionsRoute, "You cannot delete a collection with the type as DefaultUserCollection.")]
    public async Task Delete_DefaultUserCollection_ReturnsBadRequest(string route, string expectedMessage)
    {
        var defaultUserCollection = await CreateDefaultUserCollectionAsync();

        var response = await _client.DeleteAsync($"{route}/{defaultUserCollection.Id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(expectedMessage, (string?)(await ReadJsonAsync(response))["message"]);
        Assert.NotNull(await _factory.GetService<ICollectionRepository>().GetByIdAsync(defaultUserCollection.Id));
    }

    [Theory]
    [InlineData(SharedFoldersRoute)]
    [InlineData(CollectionsRoute)]
    public async Task Unauthenticated_ReturnsUnauthorized(string route)
    {
        using var anonymousClient = _factory.CreateClient();

        var response = await anonymousClient.GetAsync(route);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task BothRoutes_ReturnTheSameData()
    {
        var collection = await CreateCollectionWithGroupAsync();

        await AssertSameDataAsync($"{SharedFoldersRoute}/{collection.Id}", $"{CollectionsRoute}/{collection.Id}");
        await AssertSameDataAsync(SharedFoldersRoute, CollectionsRoute);
    }

    private async Task AssertSameDataAsync(string sharedFoldersUrl, string collectionsUrl)
    {
        var sharedFolders = await ReadJsonAsync(await _client.GetAsync(sharedFoldersUrl));
        var collections = await ReadJsonAsync(await _client.GetAsync(collectionsUrl));

        Assert.True(JsonNode.DeepEquals(WithoutObjectType(sharedFolders), WithoutObjectType(collections)),
            $"{sharedFoldersUrl} returned {sharedFolders.ToJsonString()} but {collectionsUrl} returned {collections.ToJsonString()}");
    }

    /// <summary>
    /// Removes the per-item <c>object</c> type, the only intended difference between the two route groups.
    /// A list's own <c>"object": "list"</c> is identical on both, so it is kept.
    /// </summary>
    private static JsonNode WithoutObjectType(JsonNode node)
    {
        var copy = node.DeepClone();
        var items = copy["data"]?.AsArray().Select(i => i!) ?? [copy];
        foreach (var item in items)
        {
            item.AsObject().Remove("object");
        }
        return copy;
    }

    private static async Task<JsonNode> ReadJsonAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    private Task<Collection> CreateCollectionWithGroupAsync() =>
        OrganizationTestHelpers.CreateCollectionAsync(_factory, _organization.Id, "Shared folder",
            externalId: $"external-{Guid.NewGuid()}",
            groups: [new CollectionAccessSelection { Id = _group.Id, ReadOnly = true, HidePasswords = true, Manage = false }]);

    private async Task<Collection> CreateDefaultUserCollectionAsync()
    {
        var collection = new Collection
        {
            OrganizationId = _organization.Id,
            Name = "My Items",
            Type = CollectionType.DefaultUserCollection,
        };
        await _factory.GetService<ICollectionRepository>().CreateAsync(collection, null, null);
        return collection;
    }
}
