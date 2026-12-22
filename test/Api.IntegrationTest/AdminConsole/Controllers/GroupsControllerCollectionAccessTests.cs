using System.Net;
using Bit.Api.AdminConsole.Models.Request;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Api.Models.Request;
using Bit.Core;
using Bit.Core.AdminConsole.AbilitiesCache;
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
using NSubstitute;
using Xunit;

namespace Bit.Api.IntegrationTest.AdminConsole.Controllers;

/// <summary>
/// Collection access and membership authorization tests for creating and updating a group. Every case runs with
/// <see cref="FeatureFlagKeys.CollectionAuthorizationServices"/> on and off. Where the two paths differ, a comment says why.
/// </summary>
public class GroupsControllerCollectionAccessTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private const string _newGroupName = "new-group";

    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;
    private readonly IFeatureService _featureService;

    private Organization _organization = null!;
    private OrganizationUser _owner = null!;

    public GroupsControllerCollectionAccessTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _factory.SubstituteService<IPushNotificationService>(_ => { });
        _factory.SubstituteService<IFeatureService>(_ => { });
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
        _featureService = _factory.GetService<IFeatureService>();
    }

    public async Task InitializeAsync()
    {
        (_organization, _owner) = await SignUpOrganizationAsync();
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Post_WhenCallerManagesTheCollection_CreatesGroupWithAccess(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var (email, admin) = await CreateMemberAsync(OrganizationUserType.Admin);
        var collection = await CreateCollectionAsync(admin.Id);

        var response = await PostAsync(email, collectionAuthorizationServicesEnabled, [collection.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AssertCreatedGroupHasAccessAsync(collection);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Post_WithManageGroupsPermission_AndAdminAccessToAllCollections_CreatesGroupWithAccess(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Custom, new Permissions { ManageGroups = true });
        var collection = await CreateCollectionManagedByOwnerAsync();

        var response = await PostAsync(email, collectionAuthorizationServicesEnabled, [collection.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AssertCreatedGroupHasAccessAsync(collection);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Post_WhenCallerCannotManageACollection_ReturnsNotFoundAndCreatesNoGroup(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var (email, admin) = await CreateMemberAsync(OrganizationUserType.Admin);
        var managed = await CreateCollectionAsync(admin.Id);
        var unmanaged = await CreateCollectionManagedByOwnerAsync();

        var response = await PostAsync(email, collectionAuthorizationServicesEnabled, [managed.Id, unmanaged.Id]);

        await AssertGroupNotCreatedAsync(response);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Post_WhenACollectionDoesNotExist_ReturnsNotFoundAndCreatesNoGroup(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Owner);
        var collection = await CreateCollectionAsync();

        var response = await PostAsync(email, collectionAuthorizationServicesEnabled, [collection.Id, Guid.NewGuid()]);

        await AssertGroupNotCreatedAsync(response);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Post_WithADefaultCollection_ReturnsNotFoundAndCreatesNoGroup(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Owner);
        var (_, assignedMember) = await CreateMemberAsync(OrganizationUserType.User);
        var defaultCollection = await CreateDefaultCollectionAsync(assignedMember.Id);

        var response = await PostAsync(email, collectionAuthorizationServicesEnabled, [defaultCollection.Id]);

        await AssertGroupNotCreatedAsync(response);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Post_AddingSelf_WithoutAdminAccessToAllCollections_CreatesGroup(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var (email, admin) = await CreateMemberAsync(OrganizationUserType.Admin);

        var response = await PostAsync(email, collectionAuthorizationServicesEnabled, [], [admin.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Post_AsResellerProviderUser_ReturnsNotFoundAndCreatesNoGroup()
    {
        var email = await CreateProviderUserAsync(ProviderType.Reseller);
        var collection = await CreateCollectionManagedByOwnerAsync();

        var response = await PostAsync(email, collectionAuthorizationServicesEnabled: true, [collection.Id]);

        await AssertGroupNotCreatedAsync(response);
    }

    // TODO: Remove with the CollectionAuthorizationServices flag. The legacy handler allows reseller providers.
    [Fact]
    public async Task Post_AsResellerProviderUser_WithLegacyAuthorization_CreatesGroupWithAccess()
    {
        var email = await CreateProviderUserAsync(ProviderType.Reseller);
        var collection = await CreateCollectionManagedByOwnerAsync();

        var response = await PostAsync(email, collectionAuthorizationServicesEnabled: false, [collection.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AssertCreatedGroupHasAccessAsync(collection);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_ChangesManagedCollections_AndKeepsAccessTheCallerCannotChange(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var (email, admin) = await CreateMemberAsync(OrganizationUserType.Admin);
        var added = await CreateCollectionAsync(admin.Id);
        var removed = await CreateCollectionAsync(admin.Id);
        var unmanaged = await CreateCollectionManagedByOwnerAsync();
        var group = await CreateGroupAsync(
            new CollectionAccessSelection { Id = removed.Id, ReadOnly = true },
            new CollectionAccessSelection { Id = unmanaged.Id, HidePasswords = true });

        // The client does not send the collection the caller cannot manage.
        var response = await PutAsync(email, collectionAuthorizationServicesEnabled, group, [added.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var access = await GetCollectionAccessAsync(group);
        Assert.Equal(2, access.Count);
        Assert.Contains(access, a => a.Id == added.Id && a.ReadOnly);
        Assert.Contains(access, a => a.Id == unmanaged.Id && a.HidePasswords && !a.ReadOnly);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_WithManageGroupsPermission_AndAdminAccessToAllCollections_UpdatesAccess(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Custom, new Permissions { ManageGroups = true });
        var collection = await CreateCollectionManagedByOwnerAsync();
        var group = await CreateGroupAsync();

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled, group, [collection.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([collection.Id], (await GetCollectionAccessAsync(group)).Select(a => a.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_WhenCallerCannotManageAPostedCollection_ReturnsNotFound(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Admin);
        var unmanaged = await CreateCollectionManagedByOwnerAsync();
        var group = await CreateGroupAsync();

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled, group, [unmanaged.Id]);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await GetCollectionAccessAsync(group));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_WhenAPostedCollectionDoesNotExist_ReturnsNotFound(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Owner);
        var group = await CreateGroupAsync();

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled, group, [Guid.NewGuid()]);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_WhenAPostedCollectionBelongsToAnotherOrganization_ReturnsNotFound(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Owner);
        var group = await CreateGroupAsync();
        var (otherOrganization, _) = await SignUpOrganizationAsync();
        // The caller manages the other collection, so only the organization check can reject it.
        var otherMember = await OrganizationTestHelpers.CreateUserAsync(
            _factory, otherOrganization.Id, email, OrganizationUserType.User);
        var otherCollection = await OrganizationTestHelpers.CreateCollectionAsync(
            _factory, otherOrganization.Id, "other-collection",
            users: [new CollectionAccessSelection { Id = otherMember.Id, Manage = true }]);

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled, group, [otherCollection.Id]);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await GetCollectionAccessAsync(group));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_WhenGroupBelongsToAnotherOrganization_ReturnsNotFound(bool collectionAuthorizationServicesEnabled)
    {
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Owner);
        var (otherOrganization, _) = await SignUpOrganizationAsync();
        var otherGroup = await OrganizationTestHelpers.CreateGroup(_factory, otherOrganization.Id);

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled, otherGroup, []);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_AddingSelf_WithoutAdminAccessToAllCollections_ReturnsBadRequest(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var (email, admin) = await CreateMemberAsync(OrganizationUserType.Admin);
        var group = await CreateGroupAsync();

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled, group, [], [admin.Id]);

        await AssertCannotAddSelfAsync(response, group);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_AddingSelf_AsProviderUserWhoIsAlsoAMember_ReturnsBadRequest(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var email = await CreateProviderUserAsync(ProviderType.Msp);
        var member = await OrganizationTestHelpers.CreateUserAsync(
            _factory, _organization.Id, email, OrganizationUserType.User);
        var group = await CreateGroupAsync();

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled, group, [], [member.Id]);

        await AssertCannotAddSelfAsync(response, group);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_AddingSelf_WithAdminAccessToAllCollections_AddsMember(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var (email, admin) = await CreateMemberAsync(OrganizationUserType.Admin);
        var group = await CreateGroupAsync();

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled, group, [], [admin.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([admin.Id], await GetMemberIdsAsync(group));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_WhenCallerIsAlreadyInTheGroup_KeepsMember(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var (email, admin) = await CreateMemberAsync(OrganizationUserType.Admin);
        var group = await CreateGroupAsync();
        await _factory.GetService<IGroupRepository>().AddGroupUsersByIdAsync(group.Id, [admin.Id], DateTime.UtcNow);

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled, group, [], [admin.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([admin.Id], await GetMemberIdsAsync(group));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_AsProviderUser_UpdatesAccess(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var email = await CreateProviderUserAsync(ProviderType.Msp);
        var collection = await CreateCollectionManagedByOwnerAsync();
        var group = await CreateGroupAsync();

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled, group, [collection.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([collection.Id], (await GetCollectionAccessAsync(group)).Select(a => a.Id));
    }

    [Fact]
    public async Task Put_AsResellerProviderUser_ReturnsNotFound()
    {
        var email = await CreateProviderUserAsync(ProviderType.Reseller);
        var collection = await CreateCollectionManagedByOwnerAsync();
        var group = await CreateGroupAsync();

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled: true, group, [collection.Id]);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await GetCollectionAccessAsync(group));
    }

    // TODO: Remove with the CollectionAuthorizationServices flag. The legacy handler allows reseller providers.
    [Fact]
    public async Task Put_AsResellerProviderUser_WithLegacyAuthorization_UpdatesAccess()
    {
        var email = await CreateProviderUserAsync(ProviderType.Reseller);
        var collection = await CreateCollectionManagedByOwnerAsync();
        var group = await CreateGroupAsync();

        var response = await PutAsync(email, collectionAuthorizationServicesEnabled: false, group, [collection.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([collection.Id], (await GetCollectionAccessAsync(group)).Select(a => a.Id));
    }

    private async Task<(Organization Organization, OrganizationUser Owner)> SignUpOrganizationAsync()
    {
        var ownerEmail = await CreateAccountAsync();
        var (organization, owner) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually,
            ownerEmail: ownerEmail,
            passwordManagerSeats: 10,
            paymentMethod: PaymentMethodType.Card);
        return (organization, owner);
    }

    private async Task<string> CreateAccountAsync()
    {
        var email = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(email);
        return email;
    }

    private async Task<(string Email, OrganizationUser OrganizationUser)> CreateMemberAsync(
        OrganizationUserType type, Permissions? permissions = null)
    {
        var email = await CreateAccountAsync();
        var organizationUser = await OrganizationTestHelpers.CreateUserAsync(_factory, _organization.Id, email, type,
            permissions: permissions);
        return (email, organizationUser);
    }

    private async Task<string> CreateProviderUserAsync(ProviderType providerType)
    {
        var email = await CreateAccountAsync();
        var provider = await ProviderTestHelpers.CreateProviderAndLinkToOrganizationAsync(
            _factory, _organization.Id, providerType);
        await ProviderTestHelpers.CreateProviderUserAsync(_factory, provider.Id, email, ProviderUserType.ServiceUser);
        return email;
    }

    /// <summary>Creates a collection. It is orphaned unless a manager is given.</summary>
    private Task<Collection> CreateCollectionAsync(Guid? managerId = null) =>
        OrganizationTestHelpers.CreateCollectionAsync(_factory, _organization.Id, $"collection-{Guid.NewGuid()}",
            users: managerId is null ? null : [new CollectionAccessSelection { Id = managerId.Value, Manage = true }]);

    private Task<Collection> CreateCollectionManagedByOwnerAsync() => CreateCollectionAsync(_owner.Id);

    private async Task<Collection> CreateDefaultCollectionAsync(Guid organizationUserId)
    {
        await OrganizationTestHelpers.EnableOrganizationDataOwnershipPolicyAsync(_factory, _organization.Id);
        var collectionRepository = _factory.GetService<ICollectionRepository>();
        await collectionRepository.CreateDefaultCollectionsAsync(_organization.Id, [organizationUserId], "My Items");
        return (await collectionRepository.GetManyByOrganizationIdAsync(_organization.Id))
            .Single(c => c.Type == CollectionType.DefaultUserCollection);
    }

    private async Task SetAllowAdminAccessToAllCollectionItemsAsync(bool value)
    {
        _organization.AllowAdminAccessToAllCollectionItems = value;
        await _factory.GetService<IOrganizationRepository>().ReplaceAsync(_organization);
        // ReplaceAsync does not refresh the ability cache.
        await _factory.GetService<IOrganizationAbilityCacheService>().UpsertOrganizationAbilityAsync(_organization);
    }

    private async Task<Group> CreateGroupAsync(params CollectionAccessSelection[] collections)
    {
        var group = await OrganizationTestHelpers.CreateGroup(_factory, _organization.Id);
        await _factory.GetService<IGroupRepository>().ReplaceAsync(group, collections);
        return group;
    }

    private async Task<HttpResponseMessage> PostAsync(
        string email, bool collectionAuthorizationServicesEnabled, IEnumerable<Guid> collectionIds, IEnumerable<Guid>? userIds = null)
    {
        await ArrangeCallerAsync(email, collectionAuthorizationServicesEnabled);
        return await _client.PostAsJsonAsync($"organizations/{_organization.Id}/groups",
            BuildRequest(collectionIds, userIds));
    }

    private async Task<HttpResponseMessage> PutAsync(string email, bool collectionAuthorizationServicesEnabled, Group group,
        IEnumerable<Guid> collectionIds, IEnumerable<Guid>? userIds = null)
    {
        await ArrangeCallerAsync(email, collectionAuthorizationServicesEnabled);
        return await _client.PutAsJsonAsync($"organizations/{_organization.Id}/groups/{group.Id}",
            BuildRequest(collectionIds, userIds));
    }

    private async Task ArrangeCallerAsync(string email, bool collectionAuthorizationServicesEnabled)
    {
        _featureService.IsEnabled(FeatureFlagKeys.CollectionAuthorizationServices).Returns(collectionAuthorizationServicesEnabled);
        await _loginHelper.LoginAsync(email);
    }

    private static GroupRequestModel BuildRequest(IEnumerable<Guid> collectionIds, IEnumerable<Guid>? userIds) => new()
    {
        Name = _newGroupName,
        Collections = collectionIds.Select(id => new SelectionReadOnlyRequestModel { Id = id, ReadOnly = true }),
        Users = userIds ?? [],
    };

    private async Task<ICollection<CollectionAccessSelection>> GetCollectionAccessAsync(Group group) =>
        (await _factory.GetService<IGroupRepository>().GetByIdWithCollectionsAsync(group.Id)).Item2;

    private Task<ICollection<Guid>> GetMemberIdsAsync(Group group) =>
        _factory.GetService<IGroupRepository>().GetManyUserIdsByIdAsync(group.Id);

    private async Task AssertCreatedGroupHasAccessAsync(Collection collection)
    {
        var groups = await _factory.GetService<IGroupRepository>().GetManyByOrganizationIdAsync(_organization.Id);
        var access = await GetCollectionAccessAsync(Assert.Single(groups));
        Assert.Equal([collection.Id], access.Select(a => a.Id));
    }

    private async Task AssertGroupNotCreatedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await _factory.GetService<IGroupRepository>().GetManyByOrganizationIdAsync(_organization.Id));
    }

    private async Task AssertCannotAddSelfAsync(HttpResponseMessage response, Group group)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("You cannot add yourself to groups.", await response.Content.ReadAsStringAsync());
        Assert.Empty(await GetMemberIdsAsync(group));
    }
}
