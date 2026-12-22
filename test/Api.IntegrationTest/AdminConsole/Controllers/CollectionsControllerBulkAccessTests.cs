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
/// Authorization tests for <c>POST organizations/{orgId}/collections/bulk-access</c>. Every case runs with
/// <see cref="FeatureFlagKeys.CollectionAuthorizationServices"/> on and off. Where the two paths differ, a comment says why.
/// </summary>
public class CollectionsControllerBulkAccessTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;
    private readonly IFeatureService _featureService;

    private Organization _organization = null!;
    private OrganizationUser _owner = null!;
    private OrganizationUser _targetMember = null!;
    private Group _targetGroup = null!;

    public CollectionsControllerBulkAccessTests(ApiApplicationFactory factory)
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
        (_, _targetMember) = await CreateMemberAsync(OrganizationUserType.User);
        _targetGroup = await OrganizationTestHelpers.CreateGroup(_factory, _organization.Id);
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData(OrganizationUserType.Owner, true)]
    [InlineData(OrganizationUserType.Owner, false)]
    [InlineData(OrganizationUserType.Admin, true)]
    [InlineData(OrganizationUserType.Admin, false)]
    public async Task PostBulkAccess_AsOwnerOrAdmin_WithAdminAccessToAllCollections_AddsAccess(
        OrganizationUserType type, bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var collections = await CreateCollectionsManagedByOwnerAsync();
        var (email, _) = await CreateMemberAsync(type);

        var response = await PostAsync(email, Ids(collections), collectionAuthorizationServicesEnabled);

        await AssertAccessAddedAsync(response, collections);
    }

    [Theory]
    [InlineData(OrganizationUserType.Owner, true)]
    [InlineData(OrganizationUserType.Owner, false)]
    [InlineData(OrganizationUserType.Admin, true)]
    [InlineData(OrganizationUserType.Admin, false)]
    public async Task PostBulkAccess_AsOwnerOrAdmin_WithoutAdminAccessToAllCollections_ReturnsNotFound(
        OrganizationUserType type, bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var collections = await CreateCollectionsManagedByOwnerAsync();
        var (email, _) = await CreateMemberAsync(type);

        var response = await PostAsync(email, Ids(collections), collectionAuthorizationServicesEnabled);

        await AssertAccessNotAddedAsync(response, collections);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulkAccess_AsAdmin_WhenCollectionsAreManagedOrOrphaned_AddsAccess(
        bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var (email, admin) = await CreateMemberAsync(OrganizationUserType.Admin);
        var managed = await CreateCollectionAsync(admin.Id);
        var orphaned = await CreateCollectionAsync();

        var response = await PostAsync(email, [managed.Id, orphaned.Id], collectionAuthorizationServicesEnabled);

        await AssertAccessAddedAsync(response, [managed, orphaned]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulkAccess_WhenMemberManagesEveryCollection_AddsAccess(
        bool collectionAuthorizationServicesEnabled)
    {
        var (email, member) = await CreateMemberAsync(OrganizationUserType.User);
        var collections = new[] { await CreateCollectionAsync(member.Id), await CreateCollectionAsync(member.Id) };

        var response = await PostAsync(email, Ids(collections), collectionAuthorizationServicesEnabled);

        await AssertAccessAddedAsync(response, collections);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulkAccess_WhenMemberManagesOnlySomeCollections_ReturnsNotFoundAndAddsNoAccess(
        bool collectionAuthorizationServicesEnabled)
    {
        var (email, member) = await CreateMemberAsync(OrganizationUserType.User);
        var managed = await CreateCollectionAsync(member.Id);
        var unmanaged = await CreateCollectionAsync(_owner.Id);

        var response = await PostAsync(email, [managed.Id, unmanaged.Id], collectionAuthorizationServicesEnabled);

        await AssertAccessNotAddedAsync(response, [managed, unmanaged]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulkAccess_WithEditAnyCollectionPermission_AddsAccess(
        bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var collections = await CreateCollectionsManagedByOwnerAsync();
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Custom,
            new Permissions { EditAnyCollection = true });

        var response = await PostAsync(email, Ids(collections), collectionAuthorizationServicesEnabled);

        await AssertAccessAddedAsync(response, collections);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulkAccess_WithManageUsersAndManageGroupsPermissions_AddsAccess(
        bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var collections = await CreateCollectionsManagedByOwnerAsync();
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Custom,
            new Permissions { ManageUsers = true, ManageGroups = true });

        var response = await PostAsync(email, Ids(collections), collectionAuthorizationServicesEnabled);

        await AssertAccessAddedAsync(response, collections);
    }

    // The endpoint changes user and group access together, so one of the two permissions is not enough.
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    public async Task PostBulkAccess_WithOnlyManageUsersOrManageGroupsPermission_ReturnsNotFound(
        bool manageUsers, bool manageGroups, bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var collections = await CreateCollectionsManagedByOwnerAsync();
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Custom,
            new Permissions { ManageUsers = manageUsers, ManageGroups = manageGroups });

        var response = await PostAsync(email, Ids(collections), collectionAuthorizationServicesEnabled);

        await AssertAccessNotAddedAsync(response, collections);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulkAccess_WhenACollectionBelongsToAnotherOrganization_ReturnsNotFound(
        bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var collection = await CreateCollectionAsync();
        var (otherOrganization, _) = await SignUpOrganizationAsync();
        var otherCollection = await OrganizationTestHelpers.CreateCollectionAsync(
            _factory, otherOrganization.Id, "other-collection");
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Owner);

        var response = await PostAsync(
            email, [collection.Id, otherCollection.Id], collectionAuthorizationServicesEnabled);

        await AssertAccessNotAddedAsync(response, [collection, otherCollection]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulkAccess_WhenACollectionDoesNotExist_ReturnsNotFound(
        bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var collection = await CreateCollectionAsync();
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Owner);

        var response = await PostAsync(
            email, [collection.Id, Guid.NewGuid()], collectionAuthorizationServicesEnabled);

        await AssertAccessNotAddedAsync(response, [collection]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulkAccess_WithNoCollections_ReturnsNotFound(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Owner);

        var response = await PostAsync(email, [], collectionAuthorizationServicesEnabled);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulkAccess_WithADefaultCollection_ReturnsNotFound(bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(true);
        var collection = await CreateCollectionAsync();
        var (_, assignedMember) = await CreateMemberAsync(OrganizationUserType.User);
        var defaultCollection = await CreateDefaultCollectionAsync(assignedMember.Id);
        var (email, _) = await CreateMemberAsync(OrganizationUserType.Owner);

        var response = await PostAsync(
            email, [collection.Id, defaultCollection.Id], collectionAuthorizationServicesEnabled);

        await AssertAccessNotAddedAsync(response, [collection, defaultCollection]);
    }

    [Theory]
    [InlineData(ProviderType.Msp, true)]
    [InlineData(ProviderType.Msp, false)]
    [InlineData(ProviderType.BusinessUnit, true)]
    [InlineData(ProviderType.BusinessUnit, false)]
    public async Task PostBulkAccess_AsProviderUser_AddsAccess(
        ProviderType providerType, bool collectionAuthorizationServicesEnabled)
    {
        await SetAllowAdminAccessToAllCollectionItemsAsync(false);
        var collections = await CreateCollectionsManagedByOwnerAsync();
        var email = await CreateProviderUserAsync(providerType);

        var response = await PostAsync(email, Ids(collections), collectionAuthorizationServicesEnabled);

        await AssertAccessAddedAsync(response, collections);
    }

    [Fact]
    public async Task PostBulkAccess_AsResellerProviderUser_ReturnsNotFound()
    {
        var collections = await CreateCollectionsManagedByOwnerAsync();
        var email = await CreateProviderUserAsync(ProviderType.Reseller);

        var response = await PostAsync(email, Ids(collections), collectionAuthorizationServicesEnabled: true);

        await AssertAccessNotAddedAsync(response, collections);
    }

    // TODO: Remove with the CollectionAuthorizationServices flag. The legacy handler allows reseller providers.
    [Fact]
    public async Task PostBulkAccess_AsResellerProviderUser_WithLegacyAuthorization_AddsAccess()
    {
        var collections = await CreateCollectionsManagedByOwnerAsync();
        var email = await CreateProviderUserAsync(ProviderType.Reseller);

        var response = await PostAsync(email, Ids(collections), collectionAuthorizationServicesEnabled: false);

        await AssertAccessAddedAsync(response, collections);
    }

    [Fact]
    public async Task PostBulkAccess_AsUserOfDisabledProvider_ReturnsNotFound()
    {
        var collections = await CreateCollectionsManagedByOwnerAsync();
        var email = await CreateUserOfDisabledProviderAsync();

        var response = await PostAsync(email, Ids(collections), collectionAuthorizationServicesEnabled: true);

        await AssertAccessNotAddedAsync(response, collections);
    }

    // TODO: Remove with the CollectionAuthorizationServices flag. The legacy handler allows disabled providers.
    [Fact]
    public async Task PostBulkAccess_AsUserOfDisabledProvider_WithLegacyAuthorization_AddsAccess()
    {
        var collections = await CreateCollectionsManagedByOwnerAsync();
        var email = await CreateUserOfDisabledProviderAsync();

        var response = await PostAsync(email, Ids(collections), collectionAuthorizationServicesEnabled: false);

        await AssertAccessAddedAsync(response, collections);
    }

    private static List<Guid> Ids(IEnumerable<Collection> collections) => collections.Select(c => c.Id).ToList();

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

    private async Task<string> CreateUserOfDisabledProviderAsync()
    {
        var email = await CreateProviderUserAsync(ProviderType.Msp);
        var providerRepository = _factory.GetService<IProviderRepository>();
        var provider = await providerRepository.GetByOrganizationIdAsync(_organization.Id);
        provider!.Enabled = false;
        await providerRepository.ReplaceAsync(provider);
        return email;
    }

    /// <summary>Creates a collection. It is orphaned unless a manager is given.</summary>
    private Task<Collection> CreateCollectionAsync(Guid? managerId = null) =>
        OrganizationTestHelpers.CreateCollectionAsync(_factory, _organization.Id, $"collection-{Guid.NewGuid()}",
            users: managerId is null ? null : [new CollectionAccessSelection { Id = managerId.Value, Manage = true }]);

    private async Task<Collection[]> CreateCollectionsManagedByOwnerAsync() =>
        [await CreateCollectionAsync(_owner.Id), await CreateCollectionAsync(_owner.Id)];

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

    private async Task<HttpResponseMessage> PostAsync(
        string email, IEnumerable<Guid> collectionIds, bool collectionAuthorizationServicesEnabled)
    {
        _featureService.IsEnabled(FeatureFlagKeys.CollectionAuthorizationServices)
            .Returns(collectionAuthorizationServicesEnabled);
        await _loginHelper.LoginAsync(email);

        return await _client.PostAsJsonAsync($"organizations/{_organization.Id}/collections/bulk-access",
            new BulkCollectionAccessRequestModel
            {
                CollectionIds = collectionIds,
                Users = [new SelectionReadOnlyRequestModel { Id = _targetMember.Id, ReadOnly = true }],
                Groups = [new SelectionReadOnlyRequestModel { Id = _targetGroup.Id, ReadOnly = true }],
            });
    }

    private async Task AssertAccessAddedAsync(HttpResponseMessage response, IEnumerable<Collection> collections)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        foreach (var collection in collections)
        {
            var access = await GetAccessAsync(collection);
            Assert.Contains(access.Users, u => u.Id == _targetMember.Id && u.ReadOnly);
            Assert.Contains(access.Groups, g => g.Id == _targetGroup.Id && g.ReadOnly);
        }
    }

    private async Task AssertAccessNotAddedAsync(HttpResponseMessage response, IEnumerable<Collection> collections)
    {
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        foreach (var collection in collections)
        {
            var access = await GetAccessAsync(collection);
            Assert.DoesNotContain(access.Users, u => u.Id == _targetMember.Id);
            Assert.DoesNotContain(access.Groups, g => g.Id == _targetGroup.Id);
        }
    }

    private async Task<CollectionAccessDetails> GetAccessAsync(Collection collection) =>
        (await _factory.GetService<ICollectionRepository>().GetByIdWithAccessAsync(collection.Id)).Item2;
}
