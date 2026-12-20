using System.Data.Common;
using System.Globalization;
using Bit.Core;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Auth.UserFeatures.UserMasterPassword;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.KeyManagement.Repositories;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using MySqlConnector;
using Npgsql;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Repositories;

public class UserRepositoryTests
{
    [DatabaseTheory, DatabaseData]
    public async Task DeleteAsync_Works(IUserRepository userRepository)
    {
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Test User",
            Email = $"test+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
        });

        await userRepository.DeleteAsync(user);

        var deletedUser = await userRepository.GetByIdAsync(user.Id);
        Assert.Null(deletedUser);
    }

    [Theory, DatabaseData]
    public async Task DeleteManyAsync_Works(IUserRepository userRepository, IOrganizationUserRepository organizationUserRepository, IOrganizationRepository organizationRepository, ICollectionRepository collectionRepository, IGroupRepository groupRepository)
    {
        var user1 = await userRepository.CreateTestUserAsync();
        var user2 = await userRepository.CreateTestUserAsync();
        var user3 = await userRepository.CreateTestUserAsync();

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var orgUser1 = await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user1);
        var orgUser3 = await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user3);

        var group1 = await groupRepository.CreateTestGroupAsync(organization, "test-group-1");
        var group2 = await groupRepository.CreateTestGroupAsync(organization, "test-group-2");
        await groupRepository.UpdateUsersAsync(group1.Id, [orgUser1.Id], DateTime.UtcNow);
        await groupRepository.UpdateUsersAsync(group2.Id, [orgUser3.Id], DateTime.UtcNow);

        var collection1 = new Collection
        {
            OrganizationId = organization.Id,
            Name = "test-collection-1"
        };
        var collection2 = new Collection
        {
            OrganizationId = organization.Id,
            Name = "test-collection-2"
        };

        await collectionRepository.CreateAsync(
            collection1,
            groups: [new CollectionAccessSelection { Id = group1.Id, HidePasswords = false, ReadOnly = false, Manage = true }],
            users: [new CollectionAccessSelection { Id = orgUser1.Id, HidePasswords = false, ReadOnly = false, Manage = true }]);
        await collectionRepository.CreateAsync(collection2,
            groups: [new CollectionAccessSelection { Id = group2.Id, HidePasswords = false, ReadOnly = false, Manage = true }],
            users: [new CollectionAccessSelection { Id = orgUser3.Id, HidePasswords = false, ReadOnly = false, Manage = true }]);

        await userRepository.DeleteManyAsync(new List<User>
        {
            user1,
            user2
        });

        var deletedUser1 = await userRepository.GetByIdAsync(user1.Id);
        var deletedUser2 = await userRepository.GetByIdAsync(user2.Id);
        var notDeletedUser3 = await userRepository.GetByIdAsync(user3.Id);

        var orgUser1Deleted = await organizationUserRepository.GetByIdAsync(user1.Id);

        var notDeletedOrgUsers = await organizationUserRepository.GetManyByUserAsync(user3.Id);

        Assert.Null(deletedUser1);
        Assert.Null(deletedUser2);
        Assert.NotNull(notDeletedUser3);

        Assert.Null(orgUser1Deleted);
        Assert.NotNull(notDeletedOrgUsers);
        Assert.True(notDeletedOrgUsers.Count > 0);

        var collection1WithUsers = await collectionRepository.GetByIdWithPermissionsAsync(collection1.Id, null, true);
        var collection2WithUsers = await collectionRepository.GetByIdWithPermissionsAsync(collection2.Id, null, true);
        Assert.Empty(collection1WithUsers.Users); // Collection1 should have no users (orgUser1 was deleted)
        Assert.Single(collection2WithUsers.Users); // Collection2 should still have orgUser3 (not deleted)
        Assert.Single(collection2WithUsers.Users);
        Assert.Equal(orgUser3.Id, collection2WithUsers.Users.First().Id);

        var group1Users = await groupRepository.GetManyUserIdsByIdAsync(group1.Id);
        var group2Users = await groupRepository.GetManyUserIdsByIdAsync(group2.Id);

        Assert.Empty(group1Users); // Group1 should have no users (orgUser1 was deleted)
        Assert.Single(group2Users); // Group2 should still have orgUser3 (not deleted)
        Assert.Equal(orgUser3.Id, group2Users.First());
    }

    [Theory, DatabaseData]
    public async Task DeleteAsync_WhenUserHasDefaultUserCollections_MigratesToSharedCollection(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository,
        ICollectionRepository collectionRepository)
    {
        var user = await userRepository.CreateTestUserAsync();
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var orgUser = await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user);

        var defaultUserCollection = new Collection
        {
            Name = "Test Collection",
            Type = CollectionType.DefaultUserCollection,
            OrganizationId = organization.Id
        };
        await collectionRepository.CreateAsync(
            defaultUserCollection,
            groups: null,
            users: [new CollectionAccessSelection { Id = orgUser.Id, HidePasswords = false, ReadOnly = false, Manage = true }]);

        await userRepository.DeleteAsync(user);

        var deletedUser = await userRepository.GetByIdAsync(user.Id);
        Assert.Null(deletedUser);

        var updatedCollection = await collectionRepository.GetByIdAsync(defaultUserCollection.Id);
        Assert.NotNull(updatedCollection);
        Assert.Equal(CollectionType.SharedCollection, updatedCollection.Type);
        Assert.Equal(user.Email, updatedCollection.DefaultUserCollectionEmail);
    }

    [Theory, DatabaseData]
    public async Task DeleteManyAsync_WhenUsersHaveDefaultUserCollections_MigratesToSharedCollection(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository,
        ICollectionRepository collectionRepository)
    {
        var user1 = await userRepository.CreateTestUserAsync();
        var user2 = await userRepository.CreateTestUserAsync();
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var orgUser1 = await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user1);
        var orgUser2 = await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user2);

        var defaultUserCollection1 = new Collection
        {
            Name = "Test Collection 1",
            Type = CollectionType.DefaultUserCollection,
            OrganizationId = organization.Id
        };

        var defaultUserCollection2 = new Collection
        {
            Name = "Test Collection 2",
            Type = CollectionType.DefaultUserCollection,
            OrganizationId = organization.Id
        };

        await collectionRepository.CreateAsync(defaultUserCollection1, groups: null, users: [new CollectionAccessSelection { Id = orgUser1.Id, HidePasswords = false, ReadOnly = false, Manage = true }]);
        await collectionRepository.CreateAsync(defaultUserCollection2, groups: null, users: [new CollectionAccessSelection { Id = orgUser2.Id, HidePasswords = false, ReadOnly = false, Manage = true }]);

        await userRepository.DeleteManyAsync([user1, user2]);

        var deletedUser1 = await userRepository.GetByIdAsync(user1.Id);
        var deletedUser2 = await userRepository.GetByIdAsync(user2.Id);
        Assert.Null(deletedUser1);
        Assert.Null(deletedUser2);

        var updatedCollection1 = await collectionRepository.GetByIdAsync(defaultUserCollection1.Id);
        Assert.NotNull(updatedCollection1);
        Assert.Equal(CollectionType.SharedCollection, updatedCollection1.Type);
        Assert.Equal(user1.Email, updatedCollection1.DefaultUserCollectionEmail);

        var updatedCollection2 = await collectionRepository.GetByIdAsync(defaultUserCollection2.Id);
        Assert.NotNull(updatedCollection2);
        Assert.Equal(CollectionType.SharedCollection, updatedCollection2.Type);
        Assert.Equal(user2.Email, updatedCollection2.DefaultUserCollectionEmail);
    }

    [Theory, DatabaseData]
    public async Task CreateAsync_WithoutReversePremiumTrial_LeavesColumnsNull(IUserRepository userRepository)
    {
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Not Evaluated",
            Email = $"not-evaluated+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
        });

        var result = await userRepository.GetByIdAsync(user.Id);

        Assert.NotNull(result);
        Assert.Null(result.ReversePremiumTrialGroup);
        Assert.Null(result.ReversePremiumTrialEndDate);
    }

    [Theory, DatabaseData]
    public async Task CreateAsync_WithReversePremiumTrial_PersistsGroupAndEndDate(IUserRepository userRepository)
    {
        var endDate = new DateTime(2027, 1, 15, 12, 30, 0, DateTimeKind.Utc);

        var user = await userRepository.CreateAsync(new User
        {
            Name = "Trial User",
            Email = $"trial+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            ReversePremiumTrialGroup = ReversePremiumTrialGroup.Trial,
            ReversePremiumTrialEndDate = endDate,
        });

        var result = await userRepository.GetByIdAsync(user.Id);

        Assert.NotNull(result);
        Assert.Equal(ReversePremiumTrialGroup.Trial, result.ReversePremiumTrialGroup);
        Assert.Equal(endDate, result.ReversePremiumTrialEndDate);
    }

    [Theory, DatabaseData]
    public async Task CreateAsync_WithReversePremiumTrialControlGroup_PersistsGroupWithoutEndDate(
        IUserRepository userRepository)
    {
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Control User",
            Email = $"control+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            ReversePremiumTrialGroup = ReversePremiumTrialGroup.Control,
        });

        var result = await userRepository.GetByIdAsync(user.Id);

        Assert.NotNull(result);
        Assert.Equal(ReversePremiumTrialGroup.Control, result.ReversePremiumTrialGroup);
        Assert.Null(result.ReversePremiumTrialEndDate);
    }

    [Theory, DatabaseData]
    public async Task ReplaceAsync_WithReversePremiumTrialCleared_DoesNotChangeGroupOrEndDate(
        IUserRepository userRepository)
    {
        var endDate = new DateTime(2027, 1, 15, 12, 30, 0, DateTimeKind.Utc);
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Trial User",
            Email = $"trial+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            ReversePremiumTrialGroup = ReversePremiumTrialGroup.Trial,
            ReversePremiumTrialEndDate = endDate,
        });

        // A replace from a stale read, or from a server that predates the columns, must not clear them.
        user.ReversePremiumTrialGroup = null;
        user.ReversePremiumTrialEndDate = null;
        user.Name = "Renamed Trial User";
        await userRepository.ReplaceAsync(user);

        var result = await userRepository.GetByIdAsync(user.Id);

        Assert.NotNull(result);
        Assert.Equal("Renamed Trial User", result.Name);
        Assert.Equal(ReversePremiumTrialGroup.Trial, result.ReversePremiumTrialGroup);
        Assert.Equal(endDate, result.ReversePremiumTrialEndDate);
    }

    [Theory, DatabaseData]
    public async Task ReplaceAsync_WithReversePremiumTrialChanged_DoesNotChangeGroupOrEndDate(
        IUserRepository userRepository)
    {
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Control User",
            Email = $"control+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            ReversePremiumTrialGroup = ReversePremiumTrialGroup.Control,
        });

        // The group is decided once, when the account is created. A later save cannot grant a trial.
        user.ReversePremiumTrialGroup = ReversePremiumTrialGroup.Trial;
        user.ReversePremiumTrialEndDate = new DateTime(2027, 1, 15, 12, 30, 0, DateTimeKind.Utc);
        await userRepository.ReplaceAsync(user);

        var result = await userRepository.GetByIdAsync(user.Id);

        Assert.NotNull(result);
        Assert.Equal(ReversePremiumTrialGroup.Control, result.ReversePremiumTrialGroup);
        Assert.Null(result.ReversePremiumTrialEndDate);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessAsync_WithReversePremiumTrial_ReturnsEndDateWithoutPremium(
        IUserRepository userRepository)
    {
        var endDate = new DateTime(2027, 1, 15, 12, 30, 0, DateTimeKind.Utc);
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Trial User",
            Email = $"trial+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            ReversePremiumTrialGroup = ReversePremiumTrialGroup.Trial,
            ReversePremiumTrialEndDate = endDate,
        });

        var result = await userRepository.GetPremiumAccessAsync(user.Id);

        Assert.NotNull(result);
        Assert.Equal(endDate, result.ReversePremiumTrialEndDate);
        Assert.False(result.PersonalPremium);
        Assert.False(result.OrganizationPremium);
        Assert.False(result.HasPremiumAccess);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessAsync_WithoutReversePremiumTrial_ReturnsNullEndDate(
        IUserRepository userRepository)
    {
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Control User",
            Email = $"control+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            ReversePremiumTrialGroup = ReversePremiumTrialGroup.Control,
        });

        var result = await userRepository.GetPremiumAccessAsync(user.Id);

        Assert.NotNull(result);
        Assert.Null(result.ReversePremiumTrialEndDate);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessAsync_WithPersonalPremium_ReturnsCorrectAccess(
        IUserRepository userRepository)
    {
        // Arrange
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Premium User",
            Email = $"premium+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = true
        });

        // Act
        var result = await userRepository.GetPremiumAccessAsync(user.Id);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.PersonalPremium);
        Assert.False(result.OrganizationPremium);
        Assert.True(result.HasPremiumAccess);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessAsync_WithOrganizationPremium_ReturnsCorrectAccess(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        // Arrange
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Org User",
            Email = $"org+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = false
        });

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user);

        // Act
        var result = await userRepository.GetPremiumAccessAsync(user.Id);

        // Assert
        Assert.NotNull(result);
        Assert.False(result.PersonalPremium);
        Assert.True(result.OrganizationPremium);
        Assert.True(result.HasPremiumAccess);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessAsync_ExpiredReverseTrialUserLeavesOrganization_LosesOrganizationPremium(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        // A user whose reverse Premium trial has ended, and who gets premium only from an organization.
        var trialEnd = new DateTime(2020, 1, 31, 0, 0, 0, DateTimeKind.Utc);
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Former Trial User",
            Email = $"former-trial+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            ReversePremiumTrialGroup = ReversePremiumTrialGroup.Trial,
            ReversePremiumTrialEndDate = trialEnd,
        });
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var organizationUser = await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user);

        var whileMember = await userRepository.GetPremiumAccessAsync(user.Id);
        Assert.NotNull(whileMember);
        Assert.True(whileMember.OrganizationPremium);

        await organizationUserRepository.DeleteAsync(organizationUser);

        // Leaving removes the only remaining source. The trial end date is unchanged and in the past,
        // so nothing brings premium back.
        var afterLeaving = await userRepository.GetPremiumAccessAsync(user.Id);
        Assert.NotNull(afterLeaving);
        Assert.False(afterLeaving.OrganizationPremium);
        Assert.False(afterLeaving.PersonalPremium);
        Assert.False(afterLeaving.HasPremiumAccess);
        Assert.Equal(trialEnd, afterLeaving.ReversePremiumTrialEndDate);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessAsync_ExpiredReverseTrialUserOrganizationDisabled_LosesOrganizationPremium(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        var trialEnd = new DateTime(2020, 1, 31, 0, 0, 0, DateTimeKind.Utc);
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Former Trial User",
            Email = $"former-trial+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            ReversePremiumTrialGroup = ReversePremiumTrialGroup.Trial,
            ReversePremiumTrialEndDate = trialEnd,
        });
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user);

        var whileEnabled = await userRepository.GetPremiumAccessAsync(user.Id);
        Assert.NotNull(whileEnabled);
        Assert.True(whileEnabled.OrganizationPremium);

        organization.Enabled = false;
        await organizationRepository.ReplaceAsync(organization);

        var afterDisabled = await userRepository.GetPremiumAccessAsync(user.Id);
        Assert.NotNull(afterDisabled);
        Assert.False(afterDisabled.OrganizationPremium);
        Assert.False(afterDisabled.HasPremiumAccess);
        Assert.Equal(trialEnd, afterDisabled.ReversePremiumTrialEndDate);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessAsync_WithDisabledOrganization_ReturnsNoOrganizationPremium(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        // Arrange
        var user = await userRepository.CreateAsync(new User
        {
            Name = "User",
            Email = $"user+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = false
        });

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        organization.Enabled = false;
        await organizationRepository.ReplaceAsync(organization);
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user);

        // Act
        var result = await userRepository.GetPremiumAccessAsync(user.Id);

        // Assert
        Assert.NotNull(result);
        Assert.False(result.OrganizationPremium);
        Assert.False(result.HasPremiumAccess);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessAsync_WithOrganizationUsersGetPremiumFalse_ReturnsNoOrganizationPremium(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        // Arrange
        var user = await userRepository.CreateAsync(new User
        {
            Name = "User",
            Email = $"{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = false
        });

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        organization.UsersGetPremium = false;
        await organizationRepository.ReplaceAsync(organization);
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user);

        // Act
        var result = await userRepository.GetPremiumAccessAsync(user.Id);

        // Assert
        Assert.NotNull(result);
        Assert.False(result.OrganizationPremium);
        Assert.False(result.HasPremiumAccess);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessAsync_WithMultipleOrganizations_OneProvidesPremium_ReturnsOrganizationPremium(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        // Arrange
        var user = await userRepository.CreateAsync(new User
        {
            Name = "User With Premium Org",
            Email = $"{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = false
        });

        var orgWithPremium = await organizationRepository.CreateTestOrganizationAsync();
        await organizationUserRepository.CreateTestOrganizationUserAsync(orgWithPremium, user);

        var orgNoPremium = await organizationRepository.CreateTestOrganizationAsync();
        orgNoPremium.UsersGetPremium = false;
        await organizationRepository.ReplaceAsync(orgNoPremium);
        await organizationUserRepository.CreateTestOrganizationUserAsync(orgNoPremium, user);

        // Act
        var result = await userRepository.GetPremiumAccessAsync(user.Id);

        // Assert
        Assert.NotNull(result);
        Assert.False(result.PersonalPremium);
        Assert.True(result.OrganizationPremium);
        Assert.True(result.HasPremiumAccess);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessAsync_WithMultipleOrganizations_NoneProvidePremium_ReturnsNoOrganizationPremium(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        // Arrange
        var user = await userRepository.CreateAsync(new User
        {
            Name = "User With No Premium Orgs",
            Email = $"{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = false
        });

        var disabledOrg = await organizationRepository.CreateTestOrganizationAsync();
        disabledOrg.Enabled = false;
        await organizationRepository.ReplaceAsync(disabledOrg);
        await organizationUserRepository.CreateTestOrganizationUserAsync(disabledOrg, user);

        var orgNoPremium = await organizationRepository.CreateTestOrganizationAsync();
        orgNoPremium.UsersGetPremium = false;
        await organizationRepository.ReplaceAsync(orgNoPremium);
        await organizationUserRepository.CreateTestOrganizationUserAsync(orgNoPremium, user);

        // Act
        var result = await userRepository.GetPremiumAccessAsync(user.Id);

        // Assert
        Assert.NotNull(result);
        Assert.False(result.PersonalPremium);
        Assert.False(result.OrganizationPremium);
        Assert.False(result.HasPremiumAccess);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessAsync_NonExistentUser_ReturnsNull(
        IUserRepository userRepository)
    {
        // Act
        var result = await userRepository.GetPremiumAccessAsync(Guid.NewGuid());

        // Assert
        Assert.Null(result);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessByIdsAsync_MultipleUsers_ReturnsCorrectAccessForEach(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        // Arrange
        var personalPremiumUser = await userRepository.CreateAsync(new User
        {
            Name = "Personal Premium",
            Email = $"{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = true
        });

        var orgPremiumUser = await userRepository.CreateAsync(new User
        {
            Name = "Org Premium",
            Email = $"{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = false
        });

        var bothPremiumUser = await userRepository.CreateAsync(new User
        {
            Name = "Both Premium",
            Email = $"{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = true
        });

        var trialEndDate = new DateTime(2027, 1, 15, 12, 30, 0, DateTimeKind.Utc);
        var noPremiumUser = await userRepository.CreateAsync(new User
        {
            Name = "No Premium",
            Email = $"{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = false,
            ReversePremiumTrialGroup = ReversePremiumTrialGroup.Trial,
            ReversePremiumTrialEndDate = trialEndDate,
        });

        var multiOrgUser = await userRepository.CreateAsync(new User
        {
            Name = "Multi Org User",
            Email = $"{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = false
        });

        var personalPremiumWithDisabledOrg = await userRepository.CreateAsync(new User
        {
            Name = "Personal Premium With Disabled Org",
            Email = $"{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            Premium = true
        });

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, orgPremiumUser);
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, bothPremiumUser);
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, multiOrgUser);

        var orgWithoutPremium = await organizationRepository.CreateTestOrganizationAsync();
        orgWithoutPremium.UsersGetPremium = false;
        await organizationRepository.ReplaceAsync(orgWithoutPremium);
        await organizationUserRepository.CreateTestOrganizationUserAsync(orgWithoutPremium, multiOrgUser);

        var disabledOrg = await organizationRepository.CreateTestOrganizationAsync();
        disabledOrg.Enabled = false;
        await organizationRepository.ReplaceAsync(disabledOrg);
        await organizationUserRepository.CreateTestOrganizationUserAsync(disabledOrg, personalPremiumWithDisabledOrg);

        // Act
        var results = await userRepository.GetPremiumAccessByIdsAsync([
            personalPremiumUser.Id,
            orgPremiumUser.Id,
            bothPremiumUser.Id,
            noPremiumUser.Id,
            multiOrgUser.Id,
            personalPremiumWithDisabledOrg.Id
        ]);

        var resultsList = results.ToList();

        // Assert
        Assert.Equal(6, resultsList.Count);

        var personalResult = resultsList.First(r => r.Id == personalPremiumUser.Id);
        Assert.True(personalResult.PersonalPremium);
        Assert.False(personalResult.OrganizationPremium);

        var orgResult = resultsList.First(r => r.Id == orgPremiumUser.Id);
        Assert.False(orgResult.PersonalPremium);
        Assert.True(orgResult.OrganizationPremium);

        var bothResult = resultsList.First(r => r.Id == bothPremiumUser.Id);
        Assert.True(bothResult.PersonalPremium);
        Assert.True(bothResult.OrganizationPremium);

        var noneResult = resultsList.First(r => r.Id == noPremiumUser.Id);
        Assert.False(noneResult.PersonalPremium);
        Assert.False(noneResult.OrganizationPremium);

        // The end date belongs to its own row only: no other user in the same read carries it.
        Assert.Equal(trialEndDate, noneResult.ReversePremiumTrialEndDate);
        Assert.All(
            resultsList.Where(r => r.Id != noPremiumUser.Id),
            r => Assert.Null(r.ReversePremiumTrialEndDate));

        var multiResult = resultsList.First(r => r.Id == multiOrgUser.Id);
        Assert.False(multiResult.PersonalPremium);
        Assert.True(multiResult.OrganizationPremium);

        var personalWithDisabledOrgResult = resultsList.First(r => r.Id == personalPremiumWithDisabledOrg.Id);
        Assert.True(personalWithDisabledOrgResult.PersonalPremium);
        Assert.False(personalWithDisabledOrgResult.OrganizationPremium);
    }

    [Theory, DatabaseData]
    public async Task GetPremiumAccessByIdsAsync_EmptyList_ReturnsEmptyResult(
        IUserRepository userRepository)
    {
        // Act
        var results = await userRepository.GetPremiumAccessByIdsAsync([]);

        // Assert
        Assert.Empty(results);
    }

    [Theory, DatabaseData]
    public async Task SetKeyConnectorUserKey_UpdatesUserKey(IUserRepository userRepository, Database database,
        IServiceProvider serviceProvider)
    {
        var user = await userRepository.CreateTestUserAsync();

        const string keyConnectorWrappedKey = "key-connector-wrapped-user-key";

        var setKeyConnectorUserKeyDelegate = userRepository.SetKeyConnectorUserKey(user.Id, keyConnectorWrappedKey);

        await DatabaseTransactionActionTestHelper.ExecuteAsync(database, setKeyConnectorUserKeyDelegate, serviceProvider);

        var updatedUser = await userRepository.GetByIdAsync(user.Id);

        Assert.NotNull(updatedUser);
        Assert.Equal(keyConnectorWrappedKey, updatedUser.Key);
        Assert.True(updatedUser.UsesKeyConnector);
        Assert.Equal(KdfType.Argon2id, updatedUser.Kdf);
        Assert.Equal(KdfConstants.ARGON2_ITERATIONS.Default, updatedUser.KdfIterations);
        Assert.Equal(KdfConstants.ARGON2_MEMORY.Default, updatedUser.KdfMemory);
        Assert.Equal(KdfConstants.ARGON2_PARALLELISM.Default, updatedUser.KdfParallelism);
        Assert.Equal(DateTime.UtcNow, updatedUser.RevisionDate, TimeSpan.FromMinutes(1));
        Assert.Equal(DateTime.UtcNow, updatedUser.AccountRevisionDate, TimeSpan.FromMinutes(1));
    }

    /// <summary>
    /// Happy Path
    /// </summary>
    [Theory, DatabaseData]
    public async Task CreateAsync_ShouldCreateUser(
        IUserRepository userRepository)
    {
        // Arrange
        var email = $"TesT+{Guid.NewGuid()}@example.com";
        var passwordSalt = "some_guid_or_random_string";
        var user = new User
        {
            Name = "Test User",
            Email = email,
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            MasterPassword = "password_hash",
            MasterPasswordSalt = passwordSalt
        };

        // Act
        user = await userRepository.CreateAsync(user);

        // Assert
        var createdUser = await userRepository.GetByIdAsync(user.Id);
        Assert.NotNull(createdUser);
        Assert.Equal("Test User", createdUser.Name);
        Assert.Equal(email, createdUser.Email);
        Assert.Equal("TEST", createdUser.ApiKey);
        Assert.Equal("stamp", createdUser.SecurityStamp);
        Assert.Equal("password_hash", createdUser.MasterPassword);
        Assert.Equal(passwordSalt, createdUser.MasterPasswordSalt);
    }

    [Theory, DatabaseData]
    public async Task CreateAsync_DefaultsLastApiKeyRotationDateToNull(
        IUserRepository userRepository)
    {
        var user = new User
        {
            Name = "Test User",
            Email = $"create+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
        };

        await userRepository.CreateAsync(user);

        var created = await userRepository.GetByIdAsync(user.Id);
        Assert.NotNull(created);
        Assert.Null(created.LastApiKeyRotationDate);
    }

    [Theory, DatabaseData]
    public async Task ReplaceAsync_SetsLastApiKeyRotationDate(
        IUserRepository userRepository)
    {
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Rotate User",
            Email = $"rotate+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
        });

        Assert.Null(user.LastApiKeyRotationDate);

        var rotatedAt = DateTime.UtcNow;
        user.LastApiKeyRotationDate = rotatedAt;
        await userRepository.ReplaceAsync(user);

        var updated = await userRepository.GetByIdAsync(user.Id);
        Assert.NotNull(updated);
        Assert.NotNull(updated.LastApiKeyRotationDate);
        Assert.Equal(rotatedAt, updated.LastApiKeyRotationDate.Value, TimeSpan.FromMinutes(1));
    }

    /// <summary>
    /// Happy path
    /// </summary>
    [Theory, DatabaseData]
    public async Task ReplaceAsync_ShouldUpdateUser(
        IUserRepository userRepository)
    {
        // Arrange
        var originalEmail = $"original+{Guid.NewGuid()}@example.com";
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Test User",
            Email = originalEmail,
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            MasterPassword = "password_hash",
        });

        // Act
        var newEmail = $"UpDAted+{Guid.NewGuid()}@example.com";
        user.Email = newEmail;
        var passwordSalt = "some_guid_or_random_string";
        user.MasterPasswordSalt = passwordSalt;
        await userRepository.ReplaceAsync(user);

        // Assert
        var updatedUser = await userRepository.GetByIdAsync(user.Id);
        Assert.NotNull(updatedUser);
        Assert.Equal("Test User", updatedUser.Name);
        Assert.Equal("TEST", updatedUser.ApiKey);
        Assert.Equal("stamp", updatedUser.SecurityStamp);
        Assert.Equal("password_hash", updatedUser.MasterPassword);
        // Assert updates where made
        Assert.Equal(newEmail, updatedUser.Email);
        Assert.Equal(passwordSalt, updatedUser.MasterPasswordSalt);
    }

    [Theory, DatabaseData]
    public async Task CreateAsync_ShouldSetMasterPasswordSaltToNullWhenNoMasterPassword(
    IUserRepository userRepository)
    {
        // Arrange
        var originalEmail = $"OriGinaL+{Guid.NewGuid()}@example.com";
        var user = new User
        {
            Name = "Test User",
            Email = originalEmail,
            ApiKey = "TEST",
            SecurityStamp = "stamp"
        };

        // Act
        await userRepository.CreateAsync(user);

        // Assert
        var updatedUser = await userRepository.GetByIdAsync(user.Id);
        Assert.NotNull(updatedUser);
        Assert.Null(updatedUser.MasterPasswordSalt);
    }

    /// <summary>
    /// In this test we are testing that the MasterPasswordUnlockData set's the password data correctly.
    /// including setting the masterPasswordSalt.
    /// <see cref="TdeSetPasswordCommand.SetMasterPasswordAsync"/> and <see cref="FinishSsoJitProvisionMasterPasswordCommand.FinishProvisionAsync"/> for reference.
    /// </summary>
    [Theory, DatabaseData]
    public async Task UpdateMasterPassword_MasterPasswordSaltIsUpdated(
        IUserRepository userRepository, Database database, IServiceProvider serviceProvider)
    {
        // Arrange
        var originalEmail = $"OriGinaL+{Guid.NewGuid()}@example.com";
        var masterPasswordUnlockData = new MasterPasswordUnlockData
        {
            Kdf = new KdfSettings
            {
                KdfType = KdfType.Argon2id,
                Iterations = KdfConstants.ARGON2_ITERATIONS.Default,
                Memory = KdfConstants.ARGON2_MEMORY.Default,
                Parallelism = KdfConstants.ARGON2_PARALLELISM.Default
            },
            MasterKeyWrappedUserKey = "wrapped-user-key",
            // The salt is set to the email in the command handlers, so we can set
            // it to the email here to verify it gets set correctly on the user.
            Salt = originalEmail.ToLowerInvariant().Trim()
        };

        // Create user with no master password so that the MasterPasswordSalt will be null
        // initially and we can verify it gets set on update.
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Test User",
            Email = originalEmail,
            ApiKey = "TEST",
            SecurityStamp = "stamp"
        });

        // Act
        var result = userRepository.SetMasterPassword(user.Id, masterPasswordUnlockData, "newMasterPasswordHash", "hint");
        Assert.NotNull(result);
        await DatabaseTransactionActionTestHelper.ExecuteAsync(database, result, serviceProvider);

        var updatedUser = await userRepository.GetByIdAsync(user.Id);
        Assert.NotNull(updatedUser);
        Assert.NotNull(updatedUser.MasterPasswordSalt);
        Assert.Equal(originalEmail.ToLowerInvariant().Trim(), updatedUser.MasterPasswordSalt);
    }

    [Theory, DatabaseData]
    public async Task UpdateUserKeysV2_UpdatesAllUserFields(IUserRepository userRepository)
    {
        // Arrange
        var user = await userRepository.CreateTestUserAsync();

        var newSecurityStamp = Guid.NewGuid().ToString();
        user.Key = "new-user-key";
        user.PrivateKey = "new-private-key";
        user.SecurityStamp = newSecurityStamp;
        user.Kdf = KdfType.Argon2id;
        user.KdfIterations = 3;
        user.KdfMemory = 64;
        user.KdfParallelism = 4;
        user.Email = $"updated+{Guid.NewGuid()}@example.com";
        user.MasterPassword = "new-master-password-hash";
        user.MasterPasswordHint = "new-hint";
        user.LastKeyRotationDate = DateTime.UtcNow;
        user.RevisionDate = DateTime.UtcNow;
        user.AccountRevisionDate = DateTime.UtcNow;
        user.SignedPublicKey = "new-signed-public-key";
        user.SecurityState = "new-security-state";
        user.SecurityVersion = 2;
        user.V2UpgradeToken = null;

        // Act
        await userRepository.ExecuteInTransactionAsync([userRepository.UpdateUserKeysV2(user)]);

        // Assert
        var updatedUser = await userRepository.GetByIdAsync(user.Id);
        Assert.NotNull(updatedUser);
        Assert.Equal("new-user-key", updatedUser.Key);
        Assert.Equal("new-private-key", updatedUser.PrivateKey);
        Assert.Equal(newSecurityStamp, updatedUser.SecurityStamp);
        Assert.Equal(KdfType.Argon2id, updatedUser.Kdf);
        Assert.Equal(3, updatedUser.KdfIterations);
        Assert.Equal(64, updatedUser.KdfMemory);
        Assert.Equal(4, updatedUser.KdfParallelism);
        Assert.Equal(user.Email, updatedUser.Email);
        Assert.Equal("new-master-password-hash", updatedUser.MasterPassword);
        Assert.Equal("new-hint", updatedUser.MasterPasswordHint);
        Assert.Equal("new-signed-public-key", updatedUser.SignedPublicKey);
        Assert.Equal("new-security-state", updatedUser.SecurityState);
        Assert.Equal(2, updatedUser.SecurityVersion);
        Assert.Null(updatedUser.V2UpgradeToken);
        Assert.Equal(DateTime.UtcNow, updatedUser.RevisionDate, TimeSpan.FromMinutes(1));
    }

    [Theory, DatabaseData]
    public async Task UpdateUserKeysV2_InvokesUpdateDataActions(IUserRepository userRepository)
    {
        // Arrange
        var user = await userRepository.CreateTestUserAsync();
        user.RevisionDate = DateTime.UtcNow;

        var actionWasInvoked = false;
        DatabaseTransactionAction action = (_, _) =>
        {
            actionWasInvoked = true;
            return Task.CompletedTask;
        };

        // Act
        await userRepository.ExecuteInTransactionAsync([userRepository.UpdateUserKeysV2(user), action]);

        // Assert
        Assert.True(actionWasInvoked);
    }

    [Theory, DatabaseData]
    public async Task GetKdfInformationByEmailAsync_WithPbkdf2User_ReturnsKdfInformation(
        IUserRepository userRepository)
    {
        // Arrange
        var email = $"test+{Guid.NewGuid()}@example.com";
        var salt = "test-salt-value";
        await userRepository.CreateAsync(new User
        {
            Name = "Test User",
            Email = email,
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            MasterPassword = "password_hash",
            MasterPasswordSalt = salt,
            Kdf = KdfType.PBKDF2_SHA256,
            KdfIterations = KdfConstants.PBKDF2_ITERATIONS.Default,
        });

        // Act
        var result = await userRepository.GetKdfInformationByEmailAsync(email);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(KdfType.PBKDF2_SHA256, result.Kdf);
        Assert.Equal(KdfConstants.PBKDF2_ITERATIONS.Default, result.KdfIterations);
        Assert.Null(result.KdfMemory);
        Assert.Null(result.KdfParallelism);
        Assert.Equal(salt, result.MasterPasswordSalt);
    }

    [Theory, DatabaseData]
    public async Task GetKdfInformationByEmailAsync_WithArgon2idUser_ReturnsKdfInformationWithMemoryAndParallelism(
        IUserRepository userRepository)
    {
        // Arrange
        var email = $"test+{Guid.NewGuid()}@example.com";
        var salt = "argon2-salt-value";
        await userRepository.CreateAsync(new User
        {
            Name = "Test User",
            Email = email,
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            MasterPassword = "password_hash",
            MasterPasswordSalt = salt,
            Kdf = KdfType.Argon2id,
            KdfIterations = KdfConstants.ARGON2_ITERATIONS.Default,
            KdfMemory = KdfConstants.ARGON2_MEMORY.Default,
            KdfParallelism = KdfConstants.ARGON2_PARALLELISM.Default,
        });

        // Act
        var result = await userRepository.GetKdfInformationByEmailAsync(email);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(KdfType.Argon2id, result.Kdf);
        Assert.Equal(KdfConstants.ARGON2_ITERATIONS.Default, result.KdfIterations);
        Assert.Equal(KdfConstants.ARGON2_MEMORY.Default, result.KdfMemory);
        Assert.Equal(KdfConstants.ARGON2_PARALLELISM.Default, result.KdfParallelism);
        Assert.Equal(salt, result.MasterPasswordSalt);
    }

    [Theory, DatabaseData]
    public async Task GetKdfInformationByEmailAsync_WithNoMasterPassword_ReturnsNullSalt(
        IUserRepository userRepository)
    {
        // Arrange
        var email = $"test+{Guid.NewGuid()}@example.com";
        await userRepository.CreateAsync(new User
        {
            Name = "Test User",
            Email = email,
            ApiKey = "TEST",
            SecurityStamp = "stamp",
        });

        // Act
        var result = await userRepository.GetKdfInformationByEmailAsync(email);

        // Assert
        Assert.NotNull(result);
        Assert.Null(result.MasterPasswordSalt);
    }

    [Theory, DatabaseData]
    public async Task GetKdfInformationByEmailAsync_WithNonExistentEmail_ReturnsNull(
        IUserRepository userRepository)
    {
        // Act
        var result = await userRepository.GetKdfInformationByEmailAsync($"nonexistent+{Guid.NewGuid()}@example.com");

        // Assert
        Assert.Null(result);
    }

    [Theory, DatabaseData]
    public async Task SetV2AccountCryptographicState_RunsDelegatesInTheCallerTransaction(
        IUserRepository userRepository)
    {
        // Arrange
        // The delegate writes the same user row the enclosing transaction has already written and not yet
        // committed. If it does not enlist in that transaction it opens a second connection and blocks on
        // the uncommitted row until the command times out, so this test failing as a timeout is the
        // regression it guards against.
        var email = $"test+{Guid.NewGuid()}@example.com";
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Test User",
            Email = email,
            ApiKey = "TEST",
            SecurityStamp = "stamp",
        });

        var masterPasswordUnlockData = new MasterPasswordUnlockData
        {
            Kdf = new KdfSettings
            {
                KdfType = KdfType.PBKDF2_SHA256,
                Iterations = KdfConstants.PBKDF2_ITERATIONS.Default,
            },
            MasterKeyWrappedUserKey = "wrapped-user-key",
            Salt = email.ToLowerInvariant().Trim(),
        };

        // Act
        await userRepository.ExecuteInTransactionAsync([
            userRepository.SetV2AccountCryptographicState(user.Id, BuildV2AccountKeysData()),
            userRepository.SetMasterPassword(user.Id, masterPasswordUnlockData, "newHash", "hint"),
        ]);

        // Assert
        // Both halves of the transaction committed: the account keys and the delegate's write.
        var updatedUser = await userRepository.GetByIdAsync(user.Id);
        Assert.NotNull(updatedUser);
        Assert.Equal("public-key", updatedUser.PublicKey);
        Assert.Equal("newHash", updatedUser.MasterPassword);
        Assert.Equal("hint", updatedUser.MasterPasswordHint);
        Assert.Equal("wrapped-user-key", updatedUser.Key);
    }

    [DatabaseTheory, DatabaseData]
    public async Task SetUserKeyId_UserHasKeyId_OverwritesKeyIdAndRevisionDate(IUserRepository userRepository)
    {
        // Arrange
        var revisionDate = DateTime.UtcNow.AddDays(-1);
        var user = await userRepository.CreateAsync(new User
        {
            Name = "Test User",
            Email = $"test+{Guid.NewGuid()}@example.com",
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            UserKeyId = "00000000000000000000000000000000",
            RevisionDate = revisionDate,
        });
        var newUserKeyId = KeyId.FromHexEncodedString("0123456789abcdef0123456789abcdef")!;

        // Act
        await userRepository.ExecuteInTransactionAsync([userRepository.SetUserKeyId(user.Id, newUserKeyId)]);

        // Assert
        var updatedUser = await userRepository.GetByIdAsync(user.Id);
        Assert.NotNull(updatedUser);
        Assert.Equal("0123456789abcdef0123456789abcdef", updatedUser.UserKeyId);
        Assert.True(updatedUser.RevisionDate > revisionDate);
    }

    [DatabaseTheory, DatabaseData]
    public async Task ExecuteInTransactionAsync_CreateUserAndSignatureKeyPair_CreatesBoth(
        IUserRepository userRepository, IUserSignatureKeyPairRepository userSignatureKeyPairRepository)
    {
        // Arrange
        var user = BuildNewV2User();
        var signatureKeyPair = BuildV2AccountKeysData().SignatureKeyPairData!;

        // Act
        await userRepository.ExecuteInTransactionAsync([
            userRepository.CreateUser(user),
            userSignatureKeyPairRepository.SetUserSignatureKeyPair(user.Id, signatureKeyPair),
        ]);

        // Assert
        var storedUser = await userRepository.GetByIdAsync(user.Id);
        Assert.NotNull(storedUser);
        Assert.Equal(user.Email, storedUser.Email);
        Assert.Equal("server-side-hash", storedUser.MasterPassword);
        Assert.Equal("wrapped-user-key", storedUser.Key);
        Assert.Equal(user.Email, storedUser.MasterPasswordSalt);
        Assert.Equal("public-key", storedUser.PublicKey);
        Assert.Equal("wrapped-private-key", storedUser.PrivateKey);
        Assert.Equal("signed-public-key", storedUser.SignedPublicKey);
        Assert.Equal("security-state", storedUser.SecurityState);
        Assert.Equal(2, storedUser.SecurityVersion);

        var storedSignatureKeyPair = await userSignatureKeyPairRepository.GetByUserIdAsync(user.Id);
        Assert.NotNull(storedSignatureKeyPair);
        Assert.Equal(SignatureAlgorithm.Ed25519, storedSignatureKeyPair.SignatureAlgorithm);
        Assert.Equal("wrapped-signing-key", storedSignatureKeyPair.WrappedSigningKey);
        Assert.Equal("verifying-key", storedSignatureKeyPair.VerifyingKey);

        // The action writes protected copies and leaves the caller's user in plaintext.
        Assert.Equal("server-side-hash", user.MasterPassword);
        Assert.Equal("wrapped-user-key", user.Key);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateUser_StoresMasterPasswordAndKeyProtected(Database database, IUserRepository userRepository)
    {
        Assert.SkipWhen(database.Type != SupportedDatabaseProviders.SqlServer || database.UseEf,
            "Covers the Dapper repository, which protects the fields itself.");

        // Arrange
        var user = BuildNewV2User();

        // Act
        await userRepository.ExecuteInTransactionAsync([userRepository.CreateUser(user)]);

        // Assert
        await using var connection = new SqlConnection(database.ConnectionString);
        var stored = await connection.QuerySingleAsync<(string MasterPassword, string Key)>(
            "SELECT [MasterPassword], [Key] FROM [dbo].[User] WHERE [Id] = @Id", new { user.Id });
        Assert.StartsWith(Constants.DatabaseFieldProtectedPrefix, stored.MasterPassword);
        Assert.StartsWith(Constants.DatabaseFieldProtectedPrefix, stored.Key);
    }

    [DatabaseTheory, DatabaseData]
    public async Task ExecuteInTransactionAsync_ActionAfterCreateUserThrows_CreatesNoUserAndThrowsTheActionException(
        IUserRepository userRepository)
    {
        // Arrange
        var user = BuildNewV2User();
        DatabaseTransactionAction failingAction = (_, _) => throw new InvalidOperationException("action failed");

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            userRepository.ExecuteInTransactionAsync([userRepository.CreateUser(user), failingAction]));

        // Assert
        Assert.Equal("action failed", exception.Message);
        Assert.Null(await userRepository.GetByIdAsync(user.Id));
    }

    [DatabaseTheory, DatabaseData]
    public async Task ExecuteInTransactionAsync_ConnectionBreaksAfterCreateUser_CreatesNoUser(
        Database database, IUserRepository userRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite,
            "SQLite runs in process and has no session to kill.");

        // Arrange
        var user = BuildNewV2User();

        // Act
        // The exception type depends on the database driver, so only the outcome is asserted.
        await Assert.ThrowsAnyAsync<Exception>(() =>
            userRepository.ExecuteInTransactionAsync([userRepository.CreateUser(user), BreakConnection(database)]));

        // Assert
        Assert.Null(await userRepository.GetByIdAsync(user.Id));
    }

    [DatabaseTheory, DatabaseData]
    public async Task ExecuteInTransactionAsync_ConnectionBreaksAfterCreateUser_ThrowsTheActionException(
        Database database, IUserRepository userRepository)
    {
        Assert.SkipWhen(database.Type != SupportedDatabaseProviders.SqlServer,
            "Covers SqlClient, which completes the transaction when the connection breaks.");

        // Arrange
        var user = BuildNewV2User();

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            userRepository.ExecuteInTransactionAsync([userRepository.CreateUser(user), BreakConnection(database)]));

        // Assert
        Assert.Equal(_connectionBrokeMessage, exception.Message);
    }

    // A value that starts with the database field protection sentinel ("P|") but cannot be
    // unprotected is ambiguous: it may be caller-supplied data that merely starts with the
    // sentinel, or genuine protector output whose key is no longer available. Silently
    // re-protecting it either way would wrap it a second time, and a later read would
    // unprotect only the outer layer and return the still-protected inner value as if it were
    // plaintext. The write must be rejected instead of guessing.
    [DatabaseTheory, DatabaseData]
    public async Task ReplaceAsync_KeyStartsWithProtectionSentinelButIsNotProtected_ThrowsAndDoesNotStore(
        IUserRepository userRepository)
    {
        var user = await userRepository.CreateTestUserAsync();

        var poisonedKey = "P|poisoned-key";
        user.Key = poisonedKey;

        await Assert.ThrowsAnyAsync<Exception>(() => userRepository.ReplaceAsync(user));

        var readBack = await userRepository.GetByIdAsync(user.Id);

        Assert.NotNull(readBack);
        Assert.NotEqual(poisonedKey, readBack.Key);
    }

    [DatabaseTheory, DatabaseData]
    public async Task ReplaceAsync_KeyIsAlreadyGenuinelyProtectedValue_DoesNotDoubleProtect(
        IUserRepository userRepository, IDataProtectionProvider dataProtectionProvider)
    {
        var dataProtector = dataProtectionProvider.CreateProtector(Constants.DatabaseFieldProtectorPurpose);
        var alreadyProtectedKey = string.Concat(
            Constants.DatabaseFieldProtectedPrefix, dataProtector.Protect("wrapped-user-key"));

        var user = await userRepository.CreateTestUserAsync();

        user.Key = alreadyProtectedKey;
        await userRepository.ReplaceAsync(user);

        var readBack = await userRepository.GetByIdAsync(user.Id);

        Assert.NotNull(readBack);
        Assert.Equal("wrapped-user-key", readBack.Key);
    }

    private const string _connectionBrokeMessage = "action failed after the connection broke";

    /// <summary>
    /// An action that kills its own database session and then fails with a known exception.
    /// </summary>
    private static DatabaseTransactionAction BreakConnection(Database database) =>
        async (connection, transaction) =>
        {
            await KillSessionAsync(database, connection, transaction);
            throw new InvalidOperationException(_connectionBrokeMessage);
        };

    private static User BuildNewV2User()
    {
        var email = $"test+{Guid.NewGuid()}@example.com";
        var user = new User
        {
            Name = "Test User",
            Email = email,
            ApiKey = "TEST",
            SecurityStamp = "stamp",
            MasterPassword = "server-side-hash",
            Key = "wrapped-user-key",
            MasterPasswordSalt = email,
            PublicKey = "public-key",
            PrivateKey = "wrapped-private-key",
            SignedPublicKey = "signed-public-key",
            SecurityState = "security-state",
            SecurityVersion = 2,
        };
        user.SetNewId();
        return user;
    }

    private static UserAccountKeysData BuildV2AccountKeysData() => new()
    {
        PublicKeyEncryptionKeyPairData = new PublicKeyEncryptionKeyPairData(
            "wrapped-private-key",
            "public-key",
            "signed-public-key"),
        SignatureKeyPairData = new SignatureKeyPairData(
            SignatureAlgorithm.Ed25519,
            "wrapped-signing-key",
            "verifying-key"),
        SecurityStateData = new SecurityStateData
        {
            SecurityState = "security-state",
            SecurityVersion = 2
        }
    };

    /// <summary>
    /// Kills the database session of <paramref name="connection"/> from a second connection, which breaks the
    /// connection as a network failure or a database failover does. Returns when the database has ended the session.
    /// </summary>
    private static async Task KillSessionAsync(Database database, DbConnection connection, DbTransaction transaction)
    {
        var (sessionIdQuery, killStatement, sessionCountQuery, killConnection) = database.Type switch
        {
            SupportedDatabaseProviders.SqlServer => ("SELECT @@SPID", "KILL {0}",
                "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE session_id = {0}",
                (DbConnection)new SqlConnection(database.ConnectionString)),
            SupportedDatabaseProviders.Postgres => ("SELECT pg_backend_pid()", "SELECT pg_terminate_backend({0})",
                "SELECT COUNT(*) FROM pg_stat_activity WHERE pid = {0}",
                new NpgsqlConnection(database.ConnectionString)),
            SupportedDatabaseProviders.MySql => ("SELECT CONNECTION_ID()", "KILL {0}",
                "SELECT COUNT(*) FROM information_schema.PROCESSLIST WHERE ID = {0}",
                new MySqlConnection(database.ConnectionString)),
            _ => throw new NotSupportedException($"{database.Type} has no session to kill."),
        };

        var sessionId = await connection.ExecuteScalarAsync<long>(sessionIdQuery, transaction: transaction);
        await using (killConnection)
        {
            await killConnection.ExecuteAsync(Format(killStatement, sessionId));

            // The kill statement can return before the database has ended the session.
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (await killConnection.ExecuteScalarAsync<long>(Format(sessionCountQuery, sessionId)) > 0)
            {
                Assert.True(DateTime.UtcNow < deadline, $"Session {sessionId} is still alive after the kill.");
                await Task.Delay(50);
            }
        }
    }

    private static string Format(string statement, long sessionId) =>
        string.Format(CultureInfo.InvariantCulture, statement, sessionId);
}
