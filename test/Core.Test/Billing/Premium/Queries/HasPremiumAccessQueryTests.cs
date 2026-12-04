using Bit.Core.Billing.Premium.Models;
using Bit.Core.Billing.Premium.Queries;
using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bitwarden.Server.Sdk.Features;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Billing.Premium.Queries;

[SutProviderCustomize]
public class HasPremiumAccessQueryTests
{
    [Theory, BitAutoData]
    public async Task HasPremiumAccessAsync_WhenUserHasPersonalPremium_ReturnsTrue(
        UserPremiumAccess user,
        SutProvider<HasPremiumAccessQuery> sutProvider)
    {
        // Arrange
        user.PersonalPremium = true;
        user.OrganizationPremium = false;

        sutProvider.GetDependency<IUserRepository>()
            .GetPremiumAccessAsync(user.Id)
            .Returns(user);

        // Act
        var result = await sutProvider.Sut.HasPremiumAccessAsync(user.Id);

        // Assert
        Assert.True(result);
    }

    [Theory, BitAutoData]
    public async Task HasPremiumAccessAsync_WhenUserHasNoPersonalPremiumButHasOrgPremium_ReturnsTrue(
        UserPremiumAccess user,
        SutProvider<HasPremiumAccessQuery> sutProvider)
    {
        // Arrange
        user.PersonalPremium = false;
        user.OrganizationPremium = true; // Has org premium

        sutProvider.GetDependency<IUserRepository>()
            .GetPremiumAccessAsync(user.Id)
            .Returns(user);

        // Act
        var result = await sutProvider.Sut.HasPremiumAccessAsync(user.Id);

        // Assert
        Assert.True(result);
    }

    [Theory, BitAutoData]
    public async Task HasPremiumAccessAsync_WhenUserHasNoPersonalPremiumAndNoOrgPremium_ReturnsFalse(
        UserPremiumAccess user,
        SutProvider<HasPremiumAccessQuery> sutProvider)
    {
        // Arrange
        user.PersonalPremium = false;
        user.OrganizationPremium = false;

        sutProvider.GetDependency<IUserRepository>()
            .GetPremiumAccessAsync(user.Id)
            .Returns(user);

        // Act
        var result = await sutProvider.Sut.HasPremiumAccessAsync(user.Id);

        // Assert
        Assert.False(result);
    }

    [Theory, BitAutoData]
    public async Task HasPremiumAccessAsync_WhenUserNotFound_ThrowsNotFoundException(
        Guid userId,
        SutProvider<HasPremiumAccessQuery> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IUserRepository>()
            .GetPremiumAccessAsync(userId)
            .Returns((UserPremiumAccess?)null);

        // Act & Assert
        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.HasPremiumAccessAsync(userId));
    }

    [Theory, BitAutoData]
    public async Task HasPremiumFromOrganizationAsync_WhenUserHasNoOrganizations_ReturnsFalse(
        UserPremiumAccess user,
        SutProvider<HasPremiumAccessQuery> sutProvider)
    {
        // Arrange
        user.PersonalPremium = false;
        user.OrganizationPremium = false; // No premium from anywhere

        sutProvider.GetDependency<IUserRepository>()
            .GetPremiumAccessAsync(user.Id)
            .Returns(user);

        // Act
        var result = await sutProvider.Sut.HasPremiumFromOrganizationAsync(user.Id);

        // Assert
        Assert.False(result);
    }

    [Theory, BitAutoData]
    public async Task HasPremiumFromOrganizationAsync_WhenUserHasPremiumFromOrg_ReturnsTrue(
        UserPremiumAccess user,
        SutProvider<HasPremiumAccessQuery> sutProvider)
    {
        // Arrange
        user.PersonalPremium = false; // No personal premium
        user.OrganizationPremium = true; // But has premium from org

        sutProvider.GetDependency<IUserRepository>()
            .GetPremiumAccessAsync(user.Id)
            .Returns(user);

        // Act
        var result = await sutProvider.Sut.HasPremiumFromOrganizationAsync(user.Id);

        // Assert
        Assert.True(result);
    }

    [Theory, BitAutoData]
    public async Task HasPremiumFromOrganizationAsync_WhenUserHasOnlyPersonalPremium_ReturnsFalse(
        UserPremiumAccess user,
        SutProvider<HasPremiumAccessQuery> sutProvider)
    {
        // Arrange
        user.PersonalPremium = true; // Has personal premium
        user.OrganizationPremium = false; // Not in any org that grants premium

        sutProvider.GetDependency<IUserRepository>()
            .GetPremiumAccessAsync(user.Id)
            .Returns(user);

        // Act
        var result = await sutProvider.Sut.HasPremiumFromOrganizationAsync(user.Id);

        // Assert
        Assert.False(result); // Should return false because user is not in an org that grants premium
    }

    [Theory, BitAutoData]
    public async Task HasPremiumFromOrganizationAsync_WhenUserHasBothPersonalAndOrgPremium_ReturnsTrue(
        UserPremiumAccess user,
        SutProvider<HasPremiumAccessQuery> sutProvider)
    {
        // Arrange
        user.PersonalPremium = true; // Has personal premium
        user.OrganizationPremium = true; // Also in an org that grants premium

        sutProvider.GetDependency<IUserRepository>()
            .GetPremiumAccessAsync(user.Id)
            .Returns(user);

        // Act
        var result = await sutProvider.Sut.HasPremiumFromOrganizationAsync(user.Id);

        // Assert
        Assert.True(result); // Should return true because user IS in an org that grants premium (regardless of personal premium)
    }

    [Theory, BitAutoData]
    public async Task HasPremiumFromOrganizationAsync_WhenUserNotFound_ThrowsNotFoundException(
        Guid userId,
        SutProvider<HasPremiumAccessQuery> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IUserRepository>()
            .GetPremiumAccessAsync(userId)
            .Returns((UserPremiumAccess?)null);

        // Act & Assert
        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.HasPremiumFromOrganizationAsync(userId));
    }

    [Theory, BitAutoData]
    public async Task HasPremiumAccessAsync_Bulk_WhenEmptyList_ReturnsEmptyDictionary(
        SutProvider<HasPremiumAccessQuery> sutProvider)
    {
        // Arrange
        var userIds = new List<Guid>();

        sutProvider.GetDependency<IUserRepository>()
            .GetPremiumAccessByIdsAsync(userIds)
            .Returns(new List<UserPremiumAccess>());

        // Act
        var result = await sutProvider.Sut.HasPremiumAccessAsync(userIds);

        // Assert
        Assert.Empty(result);
    }

    [Theory, BitAutoData]
    public async Task HasPremiumAccessAsync_Bulk_ReturnsCorrectStatus(
        UserPremiumAccess user1,
        UserPremiumAccess user2,
        UserPremiumAccess user3,
        SutProvider<HasPremiumAccessQuery> sutProvider)
    {
        // Arrange
        user1.PersonalPremium = true;
        user1.OrganizationPremium = false;
        user2.PersonalPremium = false;
        user2.OrganizationPremium = false;
        user3.PersonalPremium = false;
        user3.OrganizationPremium = true;

        var users = new List<UserPremiumAccess> { user1, user2, user3 };
        var userIds = users.Select(u => u.Id).ToList();

        sutProvider.GetDependency<IUserRepository>()
            .GetPremiumAccessByIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(userIds)))
            .Returns(users);

        // Act
        var result = await sutProvider.Sut.HasPremiumAccessAsync(userIds);

        // Assert
        Assert.Equal(3, result.Count);
        Assert.True(result[user1.Id]);  // Personal premium
        Assert.False(result[user2.Id]); // No premium
        Assert.True(result[user3.Id]);  // Organization premium
    }

    // Deliberately not midnight: a comparison that dropped the time of day would then fail the
    // boundary tests below instead of passing by coincidence.
    private static readonly DateTimeOffset _trialStart = new(2027, 1, 1, 14, 37, 21, TimeSpan.Zero);
    private static readonly DateTime _trialEnd = _trialStart.UtcDateTime.AddDays(30);

    private static (HasPremiumAccessQuery Sut, IUserRepository UserRepository) CreateSutForReverseTrial(
        bool flagEnabled, DateTimeOffset now)
    {
        var userRepository = Substitute.For<IUserRepository>();
        var featureService = Substitute.For<IFeatureService>();
        featureService.IsEnabled(FeatureFlagKeys.PM35254_ReversePremiumTrial).Returns(flagEnabled);

        return (new HasPremiumAccessQuery(userRepository, featureService, new FakeTimeProvider(now)), userRepository);
    }

    private static UserPremiumAccess TrialUser(bool personalPremium = false, bool organizationPremium = false) =>
        new()
        {
            Id = Guid.NewGuid(),
            PersonalPremium = personalPremium,
            OrganizationPremium = organizationPremium,
            ReversePremiumTrialEndDate = _trialEnd
        };

    [Theory]
    [InlineData(0, true)]    // the moment the account is created
    [InlineData(29, true)]   // day 29
    [InlineData(30, false)]  // exactly the 30-day instant: access has ended
    [InlineData(31, false)]  // day 31
    public async Task HasPremiumAccessAsync_ReverseTrial_GrantsAccessOnlyBeforeEndDate(
        int daysSinceStart, bool expected)
    {
        var user = TrialUser();
        var (sut, userRepository) = CreateSutForReverseTrial(flagEnabled: true, _trialStart.AddDays(daysSinceStart));
        userRepository.GetPremiumAccessAsync(user.Id).Returns(user);

        var result = await sut.HasPremiumAccessAsync(user.Id);

        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task HasPremiumAccessAsync_ReverseTrial_OneTickBeforeEndDate_ReturnsTrue()
    {
        var user = TrialUser();
        var (sut, userRepository) = CreateSutForReverseTrial(flagEnabled: true, _trialStart.AddDays(30).AddTicks(-1));
        userRepository.GetPremiumAccessAsync(user.Id).Returns(user);

        Assert.True(await sut.HasPremiumAccessAsync(user.Id));
    }

    [Fact]
    public async Task HasPremiumAccessAsync_ReverseTrial_WhenFlagDisabled_ReturnsFalse()
    {
        var user = TrialUser();
        var (sut, userRepository) = CreateSutForReverseTrial(flagEnabled: false, _trialStart.AddDays(1));
        userRepository.GetPremiumAccessAsync(user.Id).Returns(user);

        Assert.False(await sut.HasPremiumAccessAsync(user.Id));
    }

    [Fact]
    public async Task HasPremiumAccessAsync_WhenFlagEnabledAndUserHasNoTrial_ReturnsFalse()
    {
        var user = TrialUser();
        user.ReversePremiumTrialEndDate = null;
        var (sut, userRepository) = CreateSutForReverseTrial(flagEnabled: true, _trialStart.AddDays(1));
        userRepository.GetPremiumAccessAsync(user.Id).Returns(user);

        Assert.False(await sut.HasPremiumAccessAsync(user.Id));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task HasPremiumAccessAsync_WhenTrialExpiredButUserHasStrongerSource_ReturnsTrue(
        bool personalPremium, bool organizationPremium)
    {
        var user = TrialUser(personalPremium, organizationPremium);
        var (sut, userRepository) = CreateSutForReverseTrial(flagEnabled: true, _trialStart.AddDays(45));
        userRepository.GetPremiumAccessAsync(user.Id).Returns(user);

        Assert.True(await sut.HasPremiumAccessAsync(user.Id));
    }

    [Fact]
    public async Task HasPremiumFromOrganizationAsync_WhenUserOnlyHasActiveReverseTrial_ReturnsFalse()
    {
        var user = TrialUser();
        var (sut, userRepository) = CreateSutForReverseTrial(flagEnabled: true, _trialStart.AddDays(1));
        userRepository.GetPremiumAccessAsync(user.Id).Returns(user);

        Assert.False(await sut.HasPremiumFromOrganizationAsync(user.Id));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 29)]
    [InlineData(true, 30)]
    [InlineData(true, 31)]
    [InlineData(false, 1)]
    public async Task HasPremiumAccessAsync_Bulk_ReverseTrial_AgreesWithSingleUserCheck(
        bool flagEnabled, int daysSinceStart)
    {
        // The bulk overload decides whether premium-only two-factor providers count as enabled,
        // so it must never disagree with the single-user overload for the same user and clock.
        var trialUser = TrialUser();
        var freeUser = TrialUser();
        freeUser.ReversePremiumTrialEndDate = null;
        var paidUser = TrialUser(personalPremium: true);
        var users = new List<UserPremiumAccess> { trialUser, freeUser, paidUser };
        var userIds = users.Select(u => u.Id).ToList();

        var (sut, userRepository) = CreateSutForReverseTrial(flagEnabled, _trialStart.AddDays(daysSinceStart));
        userRepository.GetPremiumAccessByIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(userIds)))
            .Returns(users);
        foreach (var user in users)
        {
            userRepository.GetPremiumAccessAsync(user.Id).Returns(user);
        }

        var bulk = await sut.HasPremiumAccessAsync(userIds);

        Assert.Equal(flagEnabled && daysSinceStart < 30, bulk[trialUser.Id]);
        Assert.False(bulk[freeUser.Id]);
        Assert.True(bulk[paidUser.Id]);
        foreach (var user in users)
        {
            Assert.Equal(await sut.HasPremiumAccessAsync(user.Id), bulk[user.Id]);
        }
    }
}
