using System.Data.Common;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Entities.Provider;
using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.AdminConsole.Repositories;

public class OrganizationRepositoryTests
{
    [Theory, DatabaseData]
    public async Task GetManyByIdsAsync_ExistingOrganizations_ReturnsOrganizations(IOrganizationRepository organizationRepository)
    {
        var email = "test@email.com";

        var organization1 = await organizationRepository.CreateAsync(new Organization
        {
            Name = $"Test Org 1",
            BillingEmail = email,
            Plan = "Test",
            PrivateKey = "privatekey1"
        });

        var organization2 = await organizationRepository.CreateAsync(new Organization
        {
            Name = $"Test Org 2",
            BillingEmail = email,
            Plan = "Test",
            PrivateKey = "privatekey2"
        });

        var result = await organizationRepository.GetManyByIdsAsync([organization1.Id, organization2.Id]);

        Assert.Equal(2, result.Count);
        Assert.Contains(result, org => org.Id == organization1.Id);
        Assert.Contains(result, org => org.Id == organization2.Id);
    }

    [Theory, DatabaseData]
    public async Task CreateAsync_WithPamSeats_RoundTripsPamSeatColumns(
        IOrganizationRepository organizationRepository)
    {
        var created = await organizationRepository.CreateAsync(new Organization
        {
            Name = "Test Org PAM",
            BillingEmail = "test@email.com",
            Plan = "Test",
            PrivateKey = "privatekey",
            PamSeats = 5,
            MaxAutoscalePamSeats = 10,
        });

        var read = await organizationRepository.GetByIdAsync(created.Id);

        Assert.NotNull(read);
        Assert.Equal(5, read.PamSeats);
        Assert.Equal(10, read.MaxAutoscalePamSeats);
    }

    [Theory, DatabaseData]
    public async Task CreateAsync_WithoutPamSeatMinimum_PamSeatMinimumIsNull(
        IOrganizationRepository organizationRepository)
    {
        var created = await organizationRepository.CreateAsync(new Organization
        {
            Name = "Test Org PAM Minimum Unset",
            BillingEmail = "test@email.com",
            Plan = "Test",
            PrivateKey = "privatekey",
        });

        var read = await organizationRepository.GetByIdAsync(created.Id);

        Assert.NotNull(read);
        Assert.Null(read.PamSeatMinimum);
    }

    [Theory, DatabaseData]
    public async Task CreateAsync_WithPamSeatMinimum_RoundTripsThroughReadPaths(
        IOrganizationRepository organizationRepository)
    {
        var created = await organizationRepository.CreateAsync(new Organization
        {
            Name = "Test Org PAM Minimum",
            BillingEmail = "test@email.com",
            Plan = "Test",
            PrivateKey = "privatekey",
            PamSeatMinimum = 10,
        });

        var readById = await organizationRepository.GetByIdAsync(created.Id);
        var readManyByIds = await organizationRepository.GetManyByIdsAsync([created.Id]);

        Assert.NotNull(readById);
        Assert.Equal(10, readById.PamSeatMinimum);
        var readFromMany = Assert.Single(readManyByIds);
        Assert.Equal(10, readFromMany.PamSeatMinimum);
    }

    [Theory, DatabaseData]
    public async Task ReplaceAsync_WithPamSeatMinimum_PersistsValue(
        IOrganizationRepository organizationRepository)
    {
        var created = await organizationRepository.CreateAsync(new Organization
        {
            Name = "Test Org PAM Minimum Replace",
            BillingEmail = "test@email.com",
            Plan = "Test",
            PrivateKey = "privatekey",
        });

        created.PamSeatMinimum = 10;
        await organizationRepository.ReplaceAsync(created);

        var read = await organizationRepository.GetByIdAsync(created.Id);

        Assert.NotNull(read);
        Assert.Equal(10, read.PamSeatMinimum);
    }

    [Theory, DatabaseData]
    public async Task CreateAsync_WithoutOrganizationKeyId_OrganizationKeyIdIsNull(
        IOrganizationRepository organizationRepository)
    {
        var created = await organizationRepository.CreateAsync(new Organization
        {
            Name = "Test Org Key Id Unset",
            BillingEmail = "test@email.com",
            Plan = "Test",
            PrivateKey = "privatekey",
        });

        var read = await organizationRepository.GetByIdAsync(created.Id);

        Assert.NotNull(read);
        Assert.Null(read.OrganizationKeyId);
    }

    [Theory, DatabaseData]
    public async Task CreateAsync_WithOrganizationKeyId_RoundTripsThroughReadPaths(
        IOrganizationRepository organizationRepository)
    {
        const string organizationKeyId = "0123456789abcdef0123456789abcdef";
        var created = await organizationRepository.CreateAsync(new Organization
        {
            Name = "Test Org Key Id",
            BillingEmail = "test@email.com",
            Plan = "Test",
            PrivateKey = "privatekey",
            OrganizationKeyId = organizationKeyId,
        });

        var readById = await organizationRepository.GetByIdAsync(created.Id);
        var readManyByIds = await organizationRepository.GetManyByIdsAsync([created.Id]);

        Assert.NotNull(readById);
        Assert.Equal(organizationKeyId, readById.OrganizationKeyId);
        var readFromMany = Assert.Single(readManyByIds);
        Assert.Equal(organizationKeyId, readFromMany.OrganizationKeyId);
    }

    [Theory, DatabaseData]
    public async Task ReplaceAsync_WithOrganizationKeyId_DoesNotChangeOrganizationKeyId(
        IOrganizationRepository organizationRepository)
    {
        const string organizationKeyId = "fedcba9876543210fedcba9876543210";
        var created = await organizationRepository.CreateAsync(new Organization
        {
            Name = "Test Org Key Id Replace",
            BillingEmail = "test@email.com",
            Plan = "Test",
            PrivateKey = "privatekey",
            OrganizationKeyId = organizationKeyId,
        });

        // A replace from a stale read must not clear or change the key id.
        created.OrganizationKeyId = null;
        created.Name = "Test Org Key Id Replaced";
        await organizationRepository.ReplaceAsync(created);

        var read = await organizationRepository.GetByIdAsync(created.Id);

        Assert.NotNull(read);
        Assert.Equal("Test Org Key Id Replaced", read.Name);
        Assert.Equal(organizationKeyId, read.OrganizationKeyId);
    }

    [Theory, DatabaseData]
    public async Task SetOrganizationKeyIdAsync_WithoutOrganizationKeyId_SetsOrganizationKeyId(
        IOrganizationRepository organizationRepository)
    {
        var organizationKeyId = KeyId.FromHexEncodedString("0123456789abcdef0123456789abcdef")!;
        var organization = await organizationRepository.CreateAsync(new Organization
        {
            Name = "Test Org Without Key Id",
            BillingEmail = "test@email.com",
            Plan = "Test",
            PrivateKey = "privatekey",
        });

        var result = await organizationRepository.SetOrganizationKeyIdAsync(organization.Id, organizationKeyId);

        Assert.True(result);
        var read = await organizationRepository.GetByIdAsync(organization.Id);
        Assert.NotNull(read);
        Assert.Equal(organizationKeyId.ToString(), read.OrganizationKeyId);
        Assert.Equal(DateTime.UtcNow, read.RevisionDate, TimeSpan.FromMinutes(1));
    }

    [Theory, DatabaseData]
    public async Task SetOrganizationKeyIdAsync_WithOrganizationKeyId_DoesNotChangeOrganizationKeyId(
        IOrganizationRepository organizationRepository)
    {
        var newKeyId = KeyId.FromHexEncodedString("fedcba9876543210fedcba9876543210")!;
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var existingKeyId = organization.GetOrganizationKeyId()!;

        var result = await organizationRepository.SetOrganizationKeyIdAsync(organization.Id, newKeyId);

        Assert.False(result);
        var read = await organizationRepository.GetByIdAsync(organization.Id);
        Assert.NotNull(read);
        Assert.Equal(existingKeyId.ToString(), read.OrganizationKeyId);
    }

    [Theory, DatabaseData]
    public async Task SetOrganizationKeyIdAsync_OrganizationDoesNotExist_ReturnsFalse(
        IOrganizationRepository organizationRepository)
    {
        var organizationKeyId = KeyId.FromHexEncodedString("0123456789abcdef0123456789abcdef")!;

        var result = await organizationRepository.SetOrganizationKeyIdAsync(Guid.NewGuid(), organizationKeyId);

        Assert.False(result);
    }

    [Theory, DatabaseData]
    public async Task BuildSetOrganizationKeyIdAction_WithoutOrganizationKeyId_SetsOrganizationKeyId(
        IOrganizationRepository organizationRepository,
        Database database,
        IServiceProvider serviceProvider)
    {
        var organizationKeyId = KeyId.FromHexEncodedString("0123456789abcdef0123456789abcdef")!;
        var organization = await organizationRepository.CreateAsync(new Organization
        {
            Name = "Test Org Without Key Id",
            BillingEmail = "test@email.com",
            Plan = "Test",
            PrivateKey = "privatekey",
        });

        await DatabaseTransactionActionTestHelper.ExecuteAsync(database,
            organizationRepository.BuildSetOrganizationKeyIdAction(organization.Id, organizationKeyId),
            serviceProvider);

        var read = await organizationRepository.GetByIdAsync(organization.Id);
        Assert.NotNull(read);
        Assert.Equal(organizationKeyId.ToString(), read.OrganizationKeyId);
        Assert.Equal(DateTime.UtcNow, read.RevisionDate, TimeSpan.FromMinutes(1));
    }

    [Theory, DatabaseData]
    public async Task BuildSetOrganizationKeyIdAction_WithOrganizationKeyId_ThrowsAndDoesNotChangeOrganizationKeyId(
        IOrganizationRepository organizationRepository,
        Database database,
        IServiceProvider serviceProvider)
    {
        var newKeyId = KeyId.FromHexEncodedString("fedcba9876543210fedcba9876543210")!;
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var existingKeyId = organization.GetOrganizationKeyId()!;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DatabaseTransactionActionTestHelper.ExecuteAsync(database,
                organizationRepository.BuildSetOrganizationKeyIdAction(organization.Id, newKeyId),
                serviceProvider));

        var read = await organizationRepository.GetByIdAsync(organization.Id);
        Assert.NotNull(read);
        Assert.Equal(existingKeyId.ToString(), read.OrganizationKeyId);
    }

    [Theory, DatabaseData]
    public async Task GetOccupiedSeatCountByOrganizationIdAsync_WithUsersAndSponsorships_ReturnsCorrectCounts(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository,
        IOrganizationSponsorshipRepository organizationSponsorshipRepository)
    {
        // Arrange
        var organization = await organizationRepository.CreateTestOrganizationAsync();

        // Create users in different states
        var user1 = await userRepository.CreateTestUserAsync("test1");
        var user2 = await userRepository.CreateTestUserAsync("test2");
        var user3 = await userRepository.CreateTestUserAsync("test3");
        var user4 = await userRepository.CreateTestUserAsync("test4");

        // Create organization users in different states
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user1); // Confirmed state
        await organizationUserRepository.CreateTestOrganizationUserInviteAsync(organization); // Invited state

        // Create a revoked user manually since there's no helper for it
        await organizationUserRepository.CreateAsync(new OrganizationUser
        {
            OrganizationId = organization.Id,
            UserId = user3.Id,
            Status = OrganizationUserStatusType.Revoked,
        });

        // Staged users do not consume a seat and must be excluded from the count
        await organizationUserRepository.CreateStagedTestOrganizationUserAsync(organization, user4);

        // Create sponsorships in different states
        await organizationSponsorshipRepository.CreateAsync(new OrganizationSponsorship
        {
            SponsoringOrganizationId = organization.Id,
            IsAdminInitiated = true,
            ToDelete = false,
            ValidUntil = null,
        });

        await organizationSponsorshipRepository.CreateAsync(new OrganizationSponsorship
        {
            SponsoringOrganizationId = organization.Id,
            IsAdminInitiated = true,
            ToDelete = true,
            ValidUntil = DateTime.UtcNow.AddDays(1),
        });

        await organizationSponsorshipRepository.CreateAsync(new OrganizationSponsorship
        {
            SponsoringOrganizationId = organization.Id,
            IsAdminInitiated = true,
            ToDelete = true,
            ValidUntil = DateTime.UtcNow.AddDays(-1), // Expired
        });

        await organizationSponsorshipRepository.CreateAsync(new OrganizationSponsorship
        {
            SponsoringOrganizationId = organization.Id,
            IsAdminInitiated = false, // Not admin initiated
            ToDelete = false,
            ValidUntil = null,
        });

        // Act
        var result = await organizationRepository.GetOccupiedSeatCountByOrganizationIdAsync(organization.Id);

        // Assert
        Assert.Equal(2, result.Users); // Confirmed + Invited users (Revoked and Staged excluded)
        Assert.Equal(2, result.Sponsored); // Two valid sponsorships
        Assert.Equal(4, result.Total); // Total occupied seats
    }

    [Theory, DatabaseData]
    public async Task GetOccupiedSeatCountByOrganizationIdAsync_WithOnlyStagedUsers_ReturnsZero(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        // Arrange
        var organization = await organizationRepository.CreateTestOrganizationAsync();

        var user = await userRepository.CreateTestUserAsync("test1");

        // Staged users are provisioned but do not consume a seat
        await organizationUserRepository.CreateStagedTestOrganizationUserAsync(organization, user);

        // Act
        var result = await organizationRepository.GetOccupiedSeatCountByOrganizationIdAsync(organization.Id);

        // Assert
        Assert.Equal(0, result.Users);
        Assert.Equal(0, result.Sponsored);
        Assert.Equal(0, result.Total);
    }

    [Theory, DatabaseData]
    public async Task GetOccupiedSeatCountByOrganizationIdAsync_WithNoUsersOrSponsorships_ReturnsZero(
        IOrganizationRepository organizationRepository)
    {
        // Arrange
        var organization = await organizationRepository.CreateTestOrganizationAsync();

        // Act
        var result = await organizationRepository.GetOccupiedSeatCountByOrganizationIdAsync(organization.Id);

        // Assert
        Assert.Equal(0, result.Users);
        Assert.Equal(0, result.Sponsored);
        Assert.Equal(0, result.Total);
    }

    [Theory, DatabaseData]
    public async Task GetOccupiedSeatCountByOrganizationIdAsync_WithOnlyRevokedUsers_ReturnsZero(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        // Arrange
        var organization = await organizationRepository.CreateTestOrganizationAsync();

        var user = await userRepository.CreateTestUserAsync("test1");

        await organizationUserRepository.CreateAsync(new OrganizationUser
        {
            OrganizationId = organization.Id,
            UserId = user.Id,
            Status = OrganizationUserStatusType.Revoked,
        });

        // Act
        var result = await organizationRepository.GetOccupiedSeatCountByOrganizationIdAsync(organization.Id);

        // Assert
        Assert.Equal(0, result.Users);
        Assert.Equal(0, result.Sponsored);
        Assert.Equal(0, result.Total);
    }

    [Theory, DatabaseData]
    public async Task GetOccupiedSeatCountByOrganizationIdAsync_WithOnlyExpiredSponsorships_ReturnsZero(
        IOrganizationRepository organizationRepository,
        IOrganizationSponsorshipRepository organizationSponsorshipRepository)
    {
        // Arrange
        var organization = await organizationRepository.CreateTestOrganizationAsync();

        await organizationSponsorshipRepository.CreateAsync(new OrganizationSponsorship
        {
            SponsoringOrganizationId = organization.Id,
            IsAdminInitiated = true,
            ToDelete = true,
            ValidUntil = DateTime.UtcNow.AddDays(-1), // Expired
        });

        // Act
        var result = await organizationRepository.GetOccupiedSeatCountByOrganizationIdAsync(organization.Id);

        // Assert
        Assert.Equal(0, result.Users);
        Assert.Equal(0, result.Sponsored);
        Assert.Equal(0, result.Total);
    }

    [Theory, DatabaseData]
    public async Task IncrementSeatCountAsync_IncrementsSeatCount(IOrganizationRepository organizationRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        organization.Seats = 5;
        await organizationRepository.ReplaceAsync(organization);

        await organizationRepository.IncrementSeatCountAsync(organization.Id, 3, DateTime.UtcNow);

        var result = await organizationRepository.GetByIdAsync(organization.Id);
        Assert.NotNull(result);
        Assert.Equal(8, result.Seats);
    }

    [DatabaseData, Theory]
    public async Task IncrementSeatCountAsync_GivenOrganizationHasNotChangedSeatCountBefore_WhenUpdatingOrgSeats_ThenSubscriptionUpdateIsSaved(
        IOrganizationRepository sutRepository)
    {
        // Arrange
        var organization = await sutRepository.CreateTestOrganizationAsync(seatCount: 2);
        var requestDate = DateTime.UtcNow;

        // Act
        await sutRepository.IncrementSeatCountAsync(organization.Id, 1, requestDate);

        // Assert
        var result = (await sutRepository.GetOrganizationsForSubscriptionSyncAsync()).ToArray();

        var updateResult = result.FirstOrDefault(x => x.Id == organization.Id);
        Assert.NotNull(updateResult);
        Assert.Equal(organization.Id, updateResult.Id);
        Assert.True(updateResult.SyncSeats);
        Assert.Equal(requestDate, updateResult.RevisionDate, TimeSpan.FromSeconds(1));
    }

    [DatabaseData, Theory]
    public async Task IncrementSeatCountAsync_GivenOrganizationHasChangedSeatCountBeforeAndRecordExists_WhenUpdatingOrgSeats_ThenSubscriptionUpdateIsSaved(
        IOrganizationRepository sutRepository)
    {
        // Arrange
        var organization = await sutRepository.CreateTestOrganizationAsync(seatCount: 2);
        await sutRepository.IncrementSeatCountAsync(organization.Id, 1, DateTime.UtcNow);

        var requestDate = DateTime.UtcNow;

        // Act
        await sutRepository.IncrementSeatCountAsync(organization.Id, 1, DateTime.UtcNow);

        // Assert
        var result = (await sutRepository.GetOrganizationsForSubscriptionSyncAsync()).ToArray();
        var updateResult = result.FirstOrDefault(x => x.Id == organization.Id);
        Assert.NotNull(updateResult);
        Assert.Equal(organization.Id, updateResult.Id);
        Assert.True(updateResult.SyncSeats);
        Assert.Equal(requestDate, updateResult.RevisionDate, TimeSpan.FromSeconds(1));
    }

    [DatabaseData, Theory]
    public async Task GetOrganizationsForSubscriptionSyncAsync_GivenOrganizationHasChangedSeatCount_WhenGettingOrgsToUpdate_ThenReturnsOrgSubscriptionUpdate(
        IOrganizationRepository sutRepository)
    {
        // Arrange
        var organization = await sutRepository.CreateTestOrganizationAsync(seatCount: 2);
        var requestDate = DateTime.UtcNow;
        await sutRepository.IncrementSeatCountAsync(organization.Id, 1, requestDate);

        // Act
        var result = (await sutRepository.GetOrganizationsForSubscriptionSyncAsync()).ToArray();

        // Assert
        var updateResult = result.FirstOrDefault(x => x.Id == organization.Id);
        Assert.NotNull(updateResult);
        Assert.Equal(organization.Id, updateResult.Id);
        Assert.True(updateResult.SyncSeats);
        Assert.Equal(requestDate, updateResult.RevisionDate, TimeSpan.FromSeconds(1));
    }

    [DatabaseData, Theory]
    public async Task UpdateSuccessfulOrganizationSyncStatusAsync_GivenOrganizationHasChangedSeatCount_WhenUpdatingStatus_ThenSuccessfullyUpdatesOrgSoItDoesntSync(
        IOrganizationRepository sutRepository)
    {
        // Arrange
        var organization = await sutRepository.CreateTestOrganizationAsync(seatCount: 2);
        var requestDate = DateTime.UtcNow;
        var syncDate = DateTime.UtcNow.AddMinutes(1);
        await sutRepository.IncrementSeatCountAsync(organization.Id, 1, requestDate);

        // Act
        await sutRepository.UpdateSuccessfulOrganizationSyncStatusAsync([organization.Id], syncDate);

        // Assert
        var result = (await sutRepository.GetOrganizationsForSubscriptionSyncAsync()).ToArray();
        Assert.Null(result.FirstOrDefault(x => x.Id == organization.Id));
    }

    [DatabaseTheory, DatabaseData]
    public async Task InitializeOrganizationAsync_UpdatesOrgAndOrgUserAtomically(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        var (user, organization, organizationUser) = await CreatePendingOrganizationWithUserAsync(
            userRepository, organizationRepository, organizationUserRepository);

        var publicKey = "public-key";
        var privateKey = "private-key";
        var userKey = "user-key";

        organization.Enabled = true;
        organization.Status = OrganizationStatusType.Created;
        organization.PublicKey = publicKey;
        organization.PrivateKey = privateKey;
        organization.RevisionDate = DateTime.UtcNow;

        organizationUser.Status = OrganizationUserStatusType.Confirmed;
        organizationUser.UserId = user.Id;
        organizationUser.Key = userKey;
        organizationUser.Email = null;

        var confirmOwnerAction = organizationUserRepository.BuildConfirmOwnerAction(organizationUser);
        await organizationRepository.InitializeOrganizationAsync(organization, confirmOwnerAction);

        var updatedOrg = await organizationRepository.GetByIdAsync(organization.Id);
        Assert.NotNull(updatedOrg);
        Assert.True(updatedOrg.Enabled);
        Assert.Equal(OrganizationStatusType.Created, updatedOrg.Status);
        Assert.Equal(publicKey, updatedOrg.PublicKey);
        Assert.Equal(privateKey, updatedOrg.PrivateKey);

        var updatedOrgUser = await organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(updatedOrgUser);
        Assert.Equal(OrganizationUserStatusType.Confirmed, updatedOrgUser.Status);
        Assert.Equal(user.Id, updatedOrgUser.UserId);
        Assert.Equal(userKey, updatedOrgUser.Key);
        Assert.Null(updatedOrgUser.Email);
    }

    [DatabaseTheory, DatabaseData]
    public async Task InitializeOrganizationAsync_SavesOwnerRevisionDateAndClearsInviteReminders(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        var (user, organization, organizationUser) = await CreatePendingOrganizationWithUserAsync(
            userRepository, organizationRepository, organizationUserRepository);
        organizationUser.InviteReminderDueDate = DateTime.UtcNow.AddDays(1);
        organizationUser.InviteRemindersSentCount = 1;
        await organizationUserRepository.ReplaceAsync(organizationUser);

        var revisionDate = new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
        organization.Enabled = true;
        organization.Status = OrganizationStatusType.Created;
        organization.PublicKey = "public-key";
        organization.PrivateKey = "private-key";
        organizationUser.Accept(user.Id);
        organizationUser.Confirm("user-key", revisionDate);

        var confirmOwnerAction = organizationUserRepository.BuildConfirmOwnerAction(organizationUser);
        await organizationRepository.InitializeOrganizationAsync(organization, confirmOwnerAction);

        var updatedOrgUser = await organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(updatedOrgUser);
        Assert.Equal(revisionDate.UtcDateTime, updatedOrgUser.RevisionDate, TimeSpan.FromSeconds(1));
        Assert.Null(updatedOrgUser.InviteReminderDueDate);
        Assert.Null(updatedOrgUser.InviteRemindersSentCount);
    }

    [DatabaseTheory, DatabaseData]
    public async Task InitializeOrganizationAsync_WhenOrgUserActionFails_RollsBackAllChanges(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        var (user, organization, organizationUser) = await CreatePendingOrganizationWithUserAsync(
            userRepository, organizationRepository, organizationUserRepository);

        organization.Enabled = true;
        organization.Status = OrganizationStatusType.Created;
        organization.PublicKey = "public-key";
        organization.PrivateKey = "private-key";
        organization.RevisionDate = DateTime.UtcNow;

        Func<DbConnection, DbTransaction, Task> failingAction =
            (DbConnection _, DbTransaction __) =>
            {
                throw new Exception("Simulated failure to test rollback");
            };

        await Assert.ThrowsAsync<Exception>(async () =>
            await organizationRepository.InitializeOrganizationAsync(organization, failingAction));

        var orgAfter = await organizationRepository.GetByIdAsync(organization.Id);
        Assert.NotNull(orgAfter);
        Assert.False(orgAfter.Enabled);
        Assert.Equal(OrganizationStatusType.Pending, orgAfter.Status);
        Assert.Null(orgAfter.PublicKey);
        Assert.Null(orgAfter.PrivateKey);

        var orgUserAfter = await organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(orgUserAfter);
        Assert.Equal(OrganizationUserStatusType.Invited, orgUserAfter.Status);
        Assert.Null(orgUserAfter.UserId);
    }

    [DatabaseTheory, DatabaseData]
    public async Task InitializeOrganizationAsync_WithSetOrganizationKeyIdAction_SetsOrganizationKeyId(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        var (user, organization, organizationUser) = await CreatePendingOrganizationWithUserAsync(
            userRepository, organizationRepository, organizationUserRepository);
        var organizationKeyId = KeyId.FromHexEncodedString("0123456789abcdef0123456789abcdef")!;

        organization.Enabled = true;
        organization.Status = OrganizationStatusType.Created;
        organization.PublicKey = "public-key";
        organization.PrivateKey = "private-key";
        organization.RevisionDate = DateTime.UtcNow;

        organizationUser.Status = OrganizationUserStatusType.Confirmed;
        organizationUser.UserId = user.Id;
        organizationUser.Key = "user-key";
        organizationUser.Email = null;

        var confirmOwnerAction = organizationUserRepository.BuildConfirmOwnerAction(organizationUser);
        await organizationRepository.InitializeOrganizationAsync(organization, confirmOwnerAction,
            [organizationRepository.BuildSetOrganizationKeyIdAction(organization.Id, organizationKeyId)]);

        var updatedOrg = await organizationRepository.GetByIdAsync(organization.Id);
        Assert.NotNull(updatedOrg);
        Assert.Equal(OrganizationStatusType.Created, updatedOrg.Status);
        Assert.Equal("public-key", updatedOrg.PublicKey);
        Assert.Equal(organizationKeyId.ToString(), updatedOrg.OrganizationKeyId);

        var updatedOrgUser = await organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(updatedOrgUser);
        Assert.Equal(OrganizationUserStatusType.Confirmed, updatedOrgUser.Status);
    }

    [DatabaseTheory, DatabaseData]
    public async Task InitializeOrganizationAsync_WhenAdditionalActionFails_RollsBackAllChanges(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        var (user, organization, organizationUser) = await CreatePendingOrganizationWithUserAsync(
            userRepository, organizationRepository, organizationUserRepository);

        organization.Enabled = true;
        organization.Status = OrganizationStatusType.Created;
        organization.PublicKey = "public-key";
        organization.PrivateKey = "private-key";
        organization.RevisionDate = DateTime.UtcNow;

        organizationUser.Status = OrganizationUserStatusType.Confirmed;
        organizationUser.UserId = user.Id;
        organizationUser.Key = "user-key";
        organizationUser.Email = null;

        DatabaseTransactionAction failingAction = (_, _) =>
            throw new Exception("Simulated failure to test rollback");

        var confirmOwnerAction = organizationUserRepository.BuildConfirmOwnerAction(organizationUser);
        await Assert.ThrowsAsync<Exception>(async () =>
            await organizationRepository.InitializeOrganizationAsync(organization, confirmOwnerAction,
                [failingAction]));

        var orgAfter = await organizationRepository.GetByIdAsync(organization.Id);
        Assert.NotNull(orgAfter);
        Assert.False(orgAfter.Enabled);
        Assert.Equal(OrganizationStatusType.Pending, orgAfter.Status);
        Assert.Null(orgAfter.PublicKey);
        Assert.Null(orgAfter.PrivateKey);

        var orgUserAfter = await organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(orgUserAfter);
        Assert.Equal(OrganizationUserStatusType.Invited, orgUserAfter.Status);
        Assert.Null(orgUserAfter.UserId);
    }

    [Theory, DatabaseData]
    public async Task GetAbilityAsync_WithExistingOrganization_ReturnsCorrectAbility(
        IOrganizationRepository organizationRepository)
    {
        // Arrange
        var organization = await organizationRepository.CreateTestOrganizationAsync();

        // Act
        var result = await organizationRepository.GetAbilityAsync(organization.Id);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(organization.Id, result.Id);
        Assert.Equal(organization.UseEvents, result.UseEvents);
        Assert.Equal(organization.Use2fa, result.Use2fa);
        Assert.Equal(organization.Use2fa && organization.TwoFactorProviders != null && organization.TwoFactorProviders != "{}", result.Using2fa);
        Assert.Equal(organization.UsersGetPremium, result.UsersGetPremium);
        Assert.Equal(organization.Enabled, result.Enabled);
        Assert.Equal(organization.UseSso, result.UseSso);
        Assert.Equal(organization.UseKeyConnector, result.UseKeyConnector);
        Assert.Equal(organization.UseScim, result.UseScim);
        Assert.Equal(organization.UseResetPassword, result.UseResetPassword);
        Assert.Equal(organization.UseCustomPermissions, result.UseCustomPermissions);
        Assert.Equal(organization.UsePolicies, result.UsePolicies);
        Assert.Equal(organization.LimitCollectionCreation, result.LimitCollectionCreation);
        Assert.Equal(organization.LimitCollectionDeletion, result.LimitCollectionDeletion);
        Assert.Equal(organization.LimitItemDeletion, result.LimitItemDeletion);
        Assert.Equal(organization.AllowAdminAccessToAllCollectionItems, result.AllowAdminAccessToAllCollectionItems);
        Assert.Equal(organization.UseRiskInsights, result.UseRiskInsights);
        Assert.Equal(organization.UseOrganizationDomains, result.UseOrganizationDomains);
        Assert.Equal(organization.UseAdminSponsoredFamilies, result.UseAdminSponsoredFamilies);
        Assert.Equal(organization.UseAutomaticUserConfirmation, result.UseAutomaticUserConfirmation);
        Assert.Equal(organization.UseDisableSmAdsForUsers, result.UseDisableSmAdsForUsers);
        Assert.Equal(organization.UsePhishingBlocker, result.UsePhishingBlocker);
        Assert.Equal(organization.UseMyItems, result.UseMyItems);
        Assert.Equal(organization.UseSecretsManager, result.UseSecretsManager);
    }

    [Theory, DatabaseData]
    public async Task GetAbilityAsync_WithNonExistentOrganization_ReturnsNull(
        IOrganizationRepository organizationRepository)
    {
        // Act
        var result = await organizationRepository.GetAbilityAsync(Guid.NewGuid());

        // Assert
        Assert.Null(result);
    }

    private static async Task<(User user, Organization organization, OrganizationUser organizationUser)>
        CreatePendingOrganizationWithUserAsync(
            IUserRepository userRepository,
            IOrganizationRepository organizationRepository,
            IOrganizationUserRepository organizationUserRepository)
    {
        var user = await userRepository.CreateTestUserAsync();

        var organization = await organizationRepository.CreateAsync(new Organization
        {
            Name = $"Pending Org {CoreHelpers.GenerateComb()}",
            BillingEmail = user.Email,
            Plan = "Teams",
            Status = OrganizationStatusType.Pending,
            Enabled = false,
            PublicKey = null,
            PrivateKey = null
        });

        var organizationUser = await organizationUserRepository.CreateAsync(new OrganizationUser
        {
            OrganizationId = organization.Id,
            Email = user.Email,
            Status = OrganizationUserStatusType.Invited,
            Type = OrganizationUserType.Owner
        });

        return (user, organization, organizationUser);
    }

    [Theory, DatabaseData]
    public async Task GetAddableToProviderByUserIdAsync_StandaloneOrg_Included(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository)
    {
        // Arrange — an org meeting all addable criteria with no ProviderOrganization link.
        var user = await userRepository.CreateTestUserAsync();
        var organization = await CreateAddableOrganizationAsync(organizationRepository);
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user);

        // Act
        var result = await organizationRepository.GetAddableToProviderByUserIdAsync(user.Id, ProviderType.Msp);

        // Assert
        Assert.Contains(result, o => o.Id == organization.Id);
    }

    [Theory, DatabaseData]
    public async Task GetAddableToProviderByUserIdAsync_ResellerLinkedOrg_Excluded(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository,
        IProviderRepository providerRepository,
        IProviderOrganizationRepository providerOrganizationRepository)
    {
        // Arrange — the regression PM-39894 addresses: a reseller-linked org keeps
        // Status = Created, so it looks addable, but it already has a ProviderOrganization row.
        var user = await userRepository.CreateTestUserAsync();
        var organization = await CreateAddableOrganizationAsync(organizationRepository);
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user);

        var provider = await providerRepository.CreateAsync(new Provider
        {
            Name = $"Reseller {CombGuid.Generate()}",
            Type = ProviderType.Reseller,
            Status = ProviderStatusType.Created,
            Enabled = true,
            BillingEmail = "reseller@example.com"
        });
        await providerOrganizationRepository.CreateAsync(new ProviderOrganization
        {
            ProviderId = provider.Id,
            OrganizationId = organization.Id
        });

        // Act
        var result = await organizationRepository.GetAddableToProviderByUserIdAsync(user.Id, ProviderType.Msp);

        // Assert
        Assert.DoesNotContain(result, o => o.Id == organization.Id);
    }

    [Theory, DatabaseData]
    public async Task GetAddableToProviderByUserIdAsync_MspLinkedOrg_Excluded(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository,
        IProviderRepository providerRepository,
        IProviderOrganizationRepository providerOrganizationRepository)
    {
        // Arrange — an org already linked to an MSP provider must not be addable again.
        var user = await userRepository.CreateTestUserAsync();
        var organization = await CreateAddableOrganizationAsync(organizationRepository);
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user);

        var provider = await providerRepository.CreateAsync(new Provider
        {
            Name = $"MSP {CombGuid.Generate()}",
            Type = ProviderType.Msp,
            Status = ProviderStatusType.Created,
            Enabled = true,
            BillingEmail = "msp@example.com"
        });
        await providerOrganizationRepository.CreateAsync(new ProviderOrganization
        {
            ProviderId = provider.Id,
            OrganizationId = organization.Id
        });

        // Act
        var result = await organizationRepository.GetAddableToProviderByUserIdAsync(user.Id, ProviderType.Msp);

        // Assert
        Assert.DoesNotContain(result, o => o.Id == organization.Id);
    }

    [Theory, DatabaseData]
    public async Task GetAddableToProviderByUserIdAsync_LinkedOrg_ExcludedForBusinessUnit(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository,
        IProviderRepository providerRepository,
        IProviderOrganizationRepository providerOrganizationRepository)
    {
        // Arrange — the provider-link exclusion must apply to the BusinessUnit branch of the
        // query too, not just MSP; this pins the predicate's placement outside the OR'd
        // plan-type group.
        var user = await userRepository.CreateTestUserAsync();
        var organization = await CreateAddableOrganizationAsync(organizationRepository);
        await organizationUserRepository.CreateTestOrganizationUserAsync(organization, user);

        var provider = await providerRepository.CreateAsync(new Provider
        {
            Name = $"Reseller {CombGuid.Generate()}",
            Type = ProviderType.Reseller,
            Status = ProviderStatusType.Created,
            Enabled = true,
            BillingEmail = "reseller@example.com"
        });
        await providerOrganizationRepository.CreateAsync(new ProviderOrganization
        {
            ProviderId = provider.Id,
            OrganizationId = organization.Id
        });

        // Act
        var result = await organizationRepository.GetAddableToProviderByUserIdAsync(
            user.Id, ProviderType.BusinessUnit);

        // Assert
        Assert.DoesNotContain(result, o => o.Id == organization.Id);
    }

    /// <summary>
    /// Builds an Organization inline that satisfies every predicate of the addable-to-provider query.
    /// The shared <c>CreateTestOrganizationAsync</c> helper defaults to Status = Managed and
    /// UseSecretsManager = true, both of which the query excludes, so we construct the org directly.
    /// </summary>
    private static Task<Organization> CreateAddableOrganizationAsync(
        IOrganizationRepository organizationRepository)
    {
        var id = CombGuid.Generate();
        return organizationRepository.CreateAsync(new Organization
        {
            Name = $"addable-{id}",
            BillingEmail = $"billing-{id}@example.com",
            Plan = "Enterprise (Annually)",
            PlanType = PlanType.EnterpriseAnnually,
            Status = OrganizationStatusType.Created,
            Enabled = true,
            UseSecretsManager = false,
            Seats = 5,
            Gateway = GatewayType.Stripe,
            GatewayCustomerId = $"cus_{id}",
            GatewaySubscriptionId = $"sub_{id}",
            PublicKey = "test-public-key",
            PrivateKey = "test-private-key"
        });
    }
}
