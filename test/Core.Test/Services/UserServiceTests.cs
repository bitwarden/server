using System.Security.Claims;
using System.Text.Json;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Requests;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Services;
using Bit.Core.Auth.UserFeatures.TwoFactorAuth;
using Bit.Core.Auth.UserFeatures.TwoFactorAuth.Interfaces;
using Bit.Core.Billing.Models;
using Bit.Core.Billing.Models.Business;
using Bit.Core.Billing.Premium.Queries;
using Bit.Core.Billing.Services;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data.Organizations;
using Bit.Core.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Test.AdminConsole.AutoFixture;
using Bit.Core.Tools.Services;
using Bit.Core.Utilities;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Helpers;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ReturnsExtensions;
using Xunit;

namespace Bit.Core.Test.Services;

[SutProviderCustomize]
public class UserServiceTests
{
    [Theory, BitAutoData]
    public async Task SaveUserAsync_SetsNameToNull_WhenNameIsEmpty(SutProvider<UserService> sutProvider, User user)
    {
        user.Name = string.Empty;
        await sutProvider.Sut.SaveUserAsync(user);
        Assert.Null(user.Name);
    }

    [Theory, BitAutoData]
    public async Task EnablePremiumAsync_UserNotPremium_EnablesPremiumAndBumpsAccountRevisionDate(
        SutProvider<UserService> sutProvider, User user)
    {
        user.Premium = false;
        user.Gateway = GatewayType.Stripe;
        var staleAccountRevisionDate = user.AccountRevisionDate = DateTime.UtcNow.AddDays(-1);
        var expirationDate = DateTime.UtcNow.AddDays(30);
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);

        await sutProvider.Sut.EnablePremiumAsync(user.Id, expirationDate);

        await sutProvider.GetDependency<IUserRepository>().Received(1).ReplaceAsync(Arg.Is<User>(u =>
            u.Premium &&
            u.PremiumExpirationDate == expirationDate &&
            u.AccountRevisionDate > staleAccountRevisionDate));
    }

    [Theory, BitAutoData]
    public async Task DisablePremiumAsync_UserPremium_DisablesPremiumAndBumpsAccountRevisionDate(
        SutProvider<UserService> sutProvider, User user)
    {
        user.Premium = true;
        var staleAccountRevisionDate = user.AccountRevisionDate = DateTime.UtcNow.AddDays(-1);
        var expirationDate = DateTime.UtcNow.AddDays(7);
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);

        await sutProvider.Sut.DisablePremiumAsync(user.Id, expirationDate);

        await sutProvider.GetDependency<IUserRepository>().Received(1).ReplaceAsync(Arg.Is<User>(u =>
            !u.Premium &&
            u.PremiumExpirationDate == expirationDate &&
            u.AccountRevisionDate > staleAccountRevisionDate));
    }

    [Theory, BitAutoData]
    public async Task UpdateLicenseAsync_Success(SutProvider<UserService> sutProvider,
        User user, UserLicense userLicense)
    {
        using var tempDir = new TempDirectory();

        var now = DateTime.UtcNow;
        userLicense.Issued = now.AddDays(-10);
        userLicense.Expires = now.AddDays(10);
        userLicense.Version = 1;
        userLicense.Premium = true;

        user.EmailVerified = true;
        user.Email = userLicense.Email;

        sutProvider.GetDependency<IGlobalSettings>().SelfHosted = true;
        sutProvider.GetDependency<IGlobalSettings>().LicenseDirectory = tempDir.Directory;
        sutProvider.GetDependency<ILicensingService>()
            .VerifyLicense(userLicense)
            .Returns(true);
        sutProvider.GetDependency<ILicensingService>()
            .GetClaimsPrincipalFromLicense(userLicense)
            .Returns((ClaimsPrincipal)null);

        await sutProvider.Sut.UpdateLicenseAsync(user, userLicense);

        var filePath = Path.Combine(tempDir.Directory, "user", $"{user.Id}.json");
        Assert.True(File.Exists(filePath));
        var document = JsonDocument.Parse(File.OpenRead(filePath));
        var root = document.RootElement;
        Assert.Equal(JsonValueKind.Object, root.ValueKind);
        // Sort of a lazy way to test that it is indented but not sure of a better way
        Assert.Contains('\n', root.GetRawText());
        AssertHelper.AssertJsonProperty(root, "LicenseKey", JsonValueKind.String);
        AssertHelper.AssertJsonProperty(root, "Id", JsonValueKind.String);
        AssertHelper.AssertJsonProperty(root, "Premium", JsonValueKind.True);
        var versionProp = AssertHelper.AssertJsonProperty(root, "Version", JsonValueKind.Number);
        Assert.Equal(1, versionProp.GetInt32());
    }

    [Theory, BitAutoData]
    public async Task CanAccessPremium_WhenUserHasPersonalPremium_ReturnsTrueWithoutLookup(
        SutProvider<UserService> sutProvider, User user)
    {
        user.Premium = true;

        Assert.True(await sutProvider.Sut.CanAccessPremium(user));

        await sutProvider.GetDependency<IHasPremiumAccessQuery>().DidNotReceiveWithAnyArgs()
            .HasPremiumAccessAsync(Arg.Any<Guid>());
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task CanAccessPremium_WhenUserHasNoPersonalPremium_ReturnsQueryResultFromOneLookup(
        bool hasPremiumAccess, SutProvider<UserService> sutProvider, User user)
    {
        // The query result covers organization-granted Premium and an active reverse Premium trial.
        user.Premium = false;
        sutProvider.GetDependency<IHasPremiumAccessQuery>().HasPremiumAccessAsync(user.Id).Returns(hasPremiumAccess);

        var result = await sutProvider.Sut.CanAccessPremium(user);

        Assert.Equal(hasPremiumAccess, result);
        await sutProvider.GetDependency<IHasPremiumAccessQuery>().Received(1).HasPremiumAccessAsync(user.Id);
        await sutProvider.GetDependency<IHasPremiumAccessQuery>().DidNotReceiveWithAnyArgs()
            .HasPremiumFromOrganizationAsync(Arg.Any<Guid>());
    }

    [Theory, BitAutoData]
    public async Task HasPremiumFromOrganization_Returns_False_If_No_Orgs(SutProvider<UserService> sutProvider, User user)
    {
        sutProvider.GetDependency<IOrganizationUserRepository>().GetManyByUserAsync(user.Id).Returns(new List<OrganizationUser>());
        Assert.False(await sutProvider.Sut.HasPremiumFromOrganization(user));

    }

    [Theory]
    [BitAutoData(false, true)]
    [BitAutoData(true, false)]
    public async Task HasPremiumFromOrganization_Returns_False_If_Org_Not_Eligible(bool orgEnabled, bool orgUsersGetPremium, SutProvider<UserService> sutProvider, User user, OrganizationUser orgUser, Organization organization)
    {
        orgUser.OrganizationId = organization.Id;
        organization.Enabled = orgEnabled;
        organization.UsersGetPremium = orgUsersGetPremium;
        var orgAbilities = new Dictionary<Guid, OrganizationAbility>() { { organization.Id, new OrganizationAbility(organization) } };

        sutProvider.GetDependency<IOrganizationUserRepository>().GetManyByUserAsync(user.Id).Returns(new List<OrganizationUser>() { orgUser });

        Assert.False(await sutProvider.Sut.HasPremiumFromOrganization(user));
    }

    [Theory, BitAutoData]
    public async Task HasPremiumFromOrganization_Returns_True_If_Org_Eligible(SutProvider<UserService> sutProvider, User user, OrganizationUser orgUser, Organization organization)
    {
        orgUser.OrganizationId = organization.Id;
        organization.Enabled = true;
        var orgAbilities = new Dictionary<Guid, OrganizationAbility>() { { organization.Id, new OrganizationAbility(organization) } };

        sutProvider.GetDependency<IOrganizationUserRepository>().GetManyByUserAsync(user.Id).Returns(new List<OrganizationUser>() { orgUser });
        sutProvider.GetDependency<IHasPremiumAccessQuery>().HasPremiumFromOrganizationAsync(user.Id).Returns(true);

        Assert.True(await sutProvider.Sut.HasPremiumFromOrganization(user));
    }

    [Flags]
    public enum ShouldCheck
    {
        Password = 0x1,
        OTP = 0x2,
    }

    [Theory]
    // A user who has a password, and the password is valid should only check for that password
    [BitAutoData(true, "test_password", true, ShouldCheck.Password)]
    // A user who does not have a password, should only check if the OTP is valid
    [BitAutoData(false, "otp_token", true, ShouldCheck.OTP)]
    // A user who has a password but supplied a OTP, it will check password first and then try OTP
    [BitAutoData(true, "otp_token", true, ShouldCheck.Password | ShouldCheck.OTP)]
    // A user who does not have a password and supplied an invalid OTP token, should only check OTP and return invalid
    [BitAutoData(false, "bad_otp_token", false, ShouldCheck.OTP)]
    // A user who does have a password but they supply a bad one, we will check both but it will still be invalid
    [BitAutoData(true, "bad_test_password", false, ShouldCheck.Password | ShouldCheck.OTP)]
    public async Task VerifySecretAsync_Works(
        bool shouldHavePassword, string secret, bool expectedIsVerified, ShouldCheck shouldCheck, // inline theory data
        User user) // AutoFixture injected data
    {
        // Arrange
        SetupUserAndDevice(user, shouldHavePassword);

        var sutProvider = new SutProvider<UserService>()
            .CreateWithUserServiceCustomizations(user);

        // Setup the fake password verification
        sutProvider.GetDependency<IUserPasswordStore<User>>()
            .GetPasswordHashAsync(user, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("hashed_test_password"));

        sutProvider.GetDependency<IPasswordHasher<User>>()
            .VerifyHashedPassword(user, "hashed_test_password", "test_password")
            .Returns(PasswordVerificationResult.Success);

        sutProvider.GetDependency<IUserVerificationOtpStore>()
            .ValidateAndConsumeAsync(user, "otp_token")
            .Returns(true);

        var actualIsVerified = await sutProvider.Sut.VerifySecretAsync(user, secret);

        Assert.Equal(expectedIsVerified, actualIsVerified);

        await sutProvider.GetDependency<IUserVerificationOtpStore>()
            .Received(shouldCheck.HasFlag(ShouldCheck.OTP) ? 1 : 0)
            .ValidateAndConsumeAsync(user, secret);
        await sutProvider.GetDependency<IUserVerificationOtpStore>()
            .DidNotReceiveWithAnyArgs()
            .ValidateAndConsumeWithFailureLimitAsync(default!, default);

        sutProvider.GetDependency<IPasswordHasher<User>>()
            .Received(shouldCheck.HasFlag(ShouldCheck.Password) ? 1 : 0)
            .VerifyHashedPassword(user, "hashed_test_password", secret);
    }

    [Theory, BitAutoData]
    public async Task IsClaimedByAnyOrganizationAsync_WithManagingEnabledOrganization_ReturnsTrue(
        SutProvider<UserService> sutProvider, Guid userId, Organization organization)
    {
        organization.Enabled = true;
        organization.UseOrganizationDomains = true;

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByVerifiedUserEmailDomainAsync(userId)
            .Returns(new[] { organization });

        var result = await sutProvider.Sut.IsClaimedByAnyOrganizationAsync(userId);
        Assert.True(result);
    }

    [Theory, BitAutoData]
    public async Task IsClaimedByAnyOrganizationAsync_WithManagingDisabledOrganization_ReturnsFalse(
        SutProvider<UserService> sutProvider, Guid userId, Organization organization)
    {
        organization.Enabled = false;
        organization.UseOrganizationDomains = true;

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByVerifiedUserEmailDomainAsync(userId)
            .Returns(new[] { organization });

        var result = await sutProvider.Sut.IsClaimedByAnyOrganizationAsync(userId);
        Assert.False(result);
    }

    [Theory, BitAutoData]
    public async Task IsClaimedByAnyOrganizationAsync_WithOrganizationUseOrganizationDomaisFalse_ReturnsFalse(
        SutProvider<UserService> sutProvider, Guid userId, Organization organization)
    {
        organization.Enabled = true;
        organization.UseOrganizationDomains = false;

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByVerifiedUserEmailDomainAsync(userId)
            .Returns(new[] { organization });

        var result = await sutProvider.Sut.IsClaimedByAnyOrganizationAsync(userId);
        Assert.False(result);
    }

    [Theory, BitAutoData]
    public async Task DisableTwoFactorProviderAsync_TwoFactorAuthNoLongerEnabled_RevokesTwoFactorRememberTokens(
        SutProvider<UserService> sutProvider, User user)
    {
        // Arrange
        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.Email] = new() { Enabled = true }
        });
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(user.Id)
            .Returns(new RequireTwoFactorPolicyRequirement([]));

        // Act
        await sutProvider.Sut.DisableTwoFactorProviderAsync(user, TwoFactorProviderType.Email);

        // Assert
        await sutProvider.GetDependency<IRevokeTwoFactorRememberTokensCommand>()
            .Received(1)
            .RevokeAllForUserAsync(user.Id);
    }

    /// <summary>
    /// Removing a provider such that 2FA is no longer enabled revokes the 2FA remember tokens before
    /// anything is saved. If revocation fails, the removal is not persisted, so the user can simply
    /// retry instead of being left with 2FA disabled and 2FA remember tokens that would still validate
    /// upon re-enabling 2FA.
    /// </summary>
    [Theory, BitAutoData]
    public async Task DisableTwoFactorProviderAsync_TwoFactorAuthNoLongerEnabled_RememberTokenRevocationFails_DoesNotSaveRemoval(
        SutProvider<UserService> sutProvider, User user)
    {
        // Arrange
        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.Email] = new() { Enabled = true }
        });
        sutProvider.GetDependency<IRevokeTwoFactorRememberTokensCommand>()
            .RevokeAllForUserAsync(user.Id)
            .Returns(Task.FromException(new InvalidOperationException("database unavailable")));

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => sutProvider.Sut.DisableTwoFactorProviderAsync(user, TwoFactorProviderType.Email));

        // Assert
        await sutProvider.GetDependency<IUserRepository>()
            .DidNotReceiveWithAnyArgs()
            .ReplaceAsync(default!);
        await sutProvider.GetDependency<IRevokeNonCompliantOrganizationUserCommand>()
            .DidNotReceiveWithAnyArgs()
            .RevokeNonCompliantOrganizationUsersAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task DisableTwoFactorProviderAsync_OtherProvidersRemain_DoesNotRevoke(
        SutProvider<UserService> sutProvider, User user)
    {
        // Arrange
        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.Email] = new() { Enabled = true },
            [TwoFactorProviderType.Authenticator] = new() { Enabled = true }
        });
        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(user)
            .Returns(true);

        // Act
        await sutProvider.Sut.DisableTwoFactorProviderAsync(user, TwoFactorProviderType.Email);

        // Assert
        await sutProvider.GetDependency<IRevokeTwoFactorRememberTokensCommand>()
            .DidNotReceiveWithAnyArgs()
            .RevokeAllForUserAsync(default);
    }

    [Theory, BitAutoData]
    public async Task DisableTwoFactorProviderAsync_WhenOrganizationHas2FAPolicyEnabled_DisablingAllProviders_RevokesUserAndSendsEmail(
        SutProvider<UserService> sutProvider, User user,
        Organization organization1, Guid organizationUserId1,
        Organization organization2, Guid organizationUserId2)
    {
        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.Email] = new() { Enabled = true }
        });
        organization1.Enabled = organization2.Enabled = true;
        organization1.UseSso = organization2.UseSso = true;

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(user.Id)
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organization1.Id,
                    OrganizationUserId = organizationUserId1,
                    OrganizationUserStatus = OrganizationUserStatusType.Accepted,
                    PolicyType = PolicyType.TwoFactorAuthentication
                },
                new PolicyDetails
                {
                    OrganizationId = organization2.Id,
                    OrganizationUserId = organizationUserId2,
                    OrganizationUserStatus = OrganizationUserStatusType.Confirmed,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetManyByIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(organization1.Id) && ids.Contains(organization2.Id)))
            .Returns(new[] { organization1, organization2 });
        var expectedSavedProviders = JsonHelpers.LegacySerialize(new Dictionary<TwoFactorProviderType, TwoFactorProvider>(), JsonHelpers.LegacyEnumKeyResolver);

        await sutProvider.Sut.DisableTwoFactorProviderAsync(user, TwoFactorProviderType.Email);

        await sutProvider.GetDependency<IUserRepository>()
            .Received(1)
            .ReplaceAsync(Arg.Is<User>(u => u.Id == user.Id && u.TwoFactorProviders == expectedSavedProviders));
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogUserEventAsync(user.Id, EventType.User_Disabled2fa);

        // Revoke the user from the first organization
        await sutProvider.GetDependency<IRevokeNonCompliantOrganizationUserCommand>()
            .Received(1)
            .RevokeNonCompliantOrganizationUsersAsync(
                Arg.Is<RevokeOrganizationUsersRequest>(r => r.OrganizationId == organization1.Id &&
                    r.OrganizationUsers.First().Id == organizationUserId1 &&
                    r.OrganizationUsers.First().OrganizationId == organization1.Id));
        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendOrganizationUserRevokedForTwoFactorPolicyEmailAsync(organization1.DisplayName(), user.Email);

        // Remove the user from the second organization
        await sutProvider.GetDependency<IRevokeNonCompliantOrganizationUserCommand>()
            .Received(1)
            .RevokeNonCompliantOrganizationUsersAsync(
                Arg.Is<RevokeOrganizationUsersRequest>(r => r.OrganizationId == organization2.Id &&
                    r.OrganizationUsers.First().Id == organizationUserId2 &&
                    r.OrganizationUsers.First().OrganizationId == organization2.Id));
        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendOrganizationUserRevokedForTwoFactorPolicyEmailAsync(organization2.DisplayName(), user.Email);
    }

    [Theory, BitAutoData]
    public async Task DisableTwoFactorProviderAsync_UserHasOneProviderEnabled_DoesNotRevokeUserFromOrganization(
        SutProvider<UserService> sutProvider, User user, Organization organization)
    {
        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.Email] = new() { Enabled = true },
            [TwoFactorProviderType.Remember] = new() { Enabled = true }
        });
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(user.Id)
            .Returns(new RequireTwoFactorPolicyRequirement(
            [
                new PolicyDetails
                {
                    OrganizationId = organization.Id,
                    OrganizationUserStatus = OrganizationUserStatusType.Accepted,
                    PolicyType = PolicyType.TwoFactorAuthentication
                }
            ]));
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(organization.Id)
            .Returns(organization);
        sutProvider.GetDependency<ITwoFactorIsEnabledQuery>()
            .TwoFactorIsEnabledAsync(user)
            .Returns(true);
        var expectedSavedProviders = JsonHelpers.LegacySerialize(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.Remember] = new() { Enabled = true }
        }, JsonHelpers.LegacyEnumKeyResolver);

        await sutProvider.Sut.DisableTwoFactorProviderAsync(user, TwoFactorProviderType.Email);

        await sutProvider.GetDependency<IUserRepository>()
            .Received(1)
            .ReplaceAsync(Arg.Is<User>(u => u.Id == user.Id && u.TwoFactorProviders == expectedSavedProviders));
        await sutProvider.GetDependency<IRevokeNonCompliantOrganizationUserCommand>()
            .DidNotReceiveWithAnyArgs()
            .RevokeNonCompliantOrganizationUsersAsync(default);
        await sutProvider.GetDependency<IMailService>()
            .DidNotReceiveWithAnyArgs()
            .SendOrganizationUserRevokedForTwoFactorPolicyEmailAsync(default, default);
    }

    [Theory, BitAutoData]
    public async Task ActiveNewDeviceVerificationException_UserNotInCache_ReturnsFalseAsync(
        SutProvider<UserService> sutProvider)
    {
        sutProvider.GetDependency<IDistributedCache>()
            .GetAsync(Arg.Any<string>())
            .Returns(null as byte[]);

        var result = await sutProvider.Sut.ActiveNewDeviceVerificationException(Guid.NewGuid());

        Assert.False(result);
    }

    [Theory, BitAutoData]
    public async Task ActiveNewDeviceVerificationException_UserInCache_ReturnsTrueAsync(
        SutProvider<UserService> sutProvider)
    {
        sutProvider.GetDependency<IDistributedCache>()
            .GetAsync(Arg.Any<string>())
            .Returns([1]);

        var result = await sutProvider.Sut.ActiveNewDeviceVerificationException(Guid.NewGuid());

        Assert.True(result);
    }

    [Theory, BitAutoData]
    public async Task ToggleNewDeviceVerificationException_UserInCache_RemovesUserFromCache(
        SutProvider<UserService> sutProvider)
    {
        sutProvider.GetDependency<IDistributedCache>()
            .GetAsync(Arg.Any<string>())
            .Returns([1]);

        await sutProvider.Sut.ToggleNewDeviceVerificationException(Guid.NewGuid());

        await sutProvider.GetDependency<IDistributedCache>()
                .DidNotReceive()
                .SetAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<DistributedCacheEntryOptions>());
        await sutProvider.GetDependency<IDistributedCache>()
                .Received(1)
                .RemoveAsync(Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task ToggleNewDeviceVerificationException_UserNotInCache_AddsUserToCache(
        SutProvider<UserService> sutProvider)
    {
        sutProvider.GetDependency<IDistributedCache>()
            .GetAsync(Arg.Any<string>())
            .Returns(null as byte[]);

        await sutProvider.Sut.ToggleNewDeviceVerificationException(Guid.NewGuid());

        await sutProvider.GetDependency<IDistributedCache>()
                .Received(1)
                .SetAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<DistributedCacheEntryOptions>());
        await sutProvider.GetDependency<IDistributedCache>()
                .DidNotReceive()
                .RemoveAsync(Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task RecoverTwoFactorAsync_CorrectCode_ReturnsTrueAndProcessesPolicies(
        User user, SutProvider<UserService> sutProvider)
    {
        // Arrange
        var recoveryCode = "1234";
        user.TwoFactorRecoveryCode = recoveryCode;

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(user.Id)
            .Returns(new RequireTwoFactorPolicyRequirement([]));

        // Act
        var response = await sutProvider.Sut.RecoverTwoFactorAsync(user, recoveryCode);

        // Assert
        Assert.True(response);
        Assert.Null(user.TwoFactorProviders);
        // Make sure a new code was generated for the user
        Assert.NotEqual(recoveryCode, user.TwoFactorRecoveryCode);
        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendRecoverTwoFactorEmail(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<string>());
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogUserEventAsync(user.Id, EventType.User_Recovered2fa);
    }

    [Theory, BitAutoData]
    public async Task RecoverTwoFactorAsync_CorrectCode_RevokesTwoFactorRememberTokens(
        User user, SutProvider<UserService> sutProvider)
    {
        // Arrange
        var recoveryCode = "1234";
        user.TwoFactorRecoveryCode = recoveryCode;
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<RequireTwoFactorPolicyRequirement>(user.Id)
            .Returns(new RequireTwoFactorPolicyRequirement([]));

        // Act
        await sutProvider.Sut.RecoverTwoFactorAsync(user, recoveryCode);

        // Assert
        await sutProvider.GetDependency<IRevokeTwoFactorRememberTokensCommand>()
            .Received(1)
            .RevokeAllForUserAsync(user.Id);
    }

    [Theory, BitAutoData]
    public async Task RecoverTwoFactorAsync_IncorrectCode_DoesNotRevoke(
        User user, SutProvider<UserService> sutProvider)
    {
        // Arrange
        user.TwoFactorRecoveryCode = "4567";

        // Act
        await sutProvider.Sut.RecoverTwoFactorAsync(user, "1234");

        // Assert
        await sutProvider.GetDependency<IRevokeTwoFactorRememberTokensCommand>()
            .DidNotReceiveWithAnyArgs()
            .RevokeAllForUserAsync(default);
    }

    /// <summary>
    /// Revocation runs before the save that consumes the recovery code. If it ran after, a failure
    /// would commit the teardown and lose the revocation permanently: the user's next login carries
    /// no recovery code, so this method is never reached again.
    /// </summary>
    [Theory, BitAutoData]
    public async Task RecoverTwoFactorAsync_RevocationFails_DoesNotConsumeRecoveryCode(
        User user, SutProvider<UserService> sutProvider)
    {
        // Arrange
        var recoveryCode = "1234";
        user.TwoFactorRecoveryCode = recoveryCode;
        sutProvider.GetDependency<IRevokeTwoFactorRememberTokensCommand>()
            .RevokeAllForUserAsync(user.Id)
            .Returns(Task.FromException(new InvalidOperationException("database unavailable")));

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => sutProvider.Sut.RecoverTwoFactorAsync(user, recoveryCode));

        // Assert
        Assert.Equal(recoveryCode, user.TwoFactorRecoveryCode);
        Assert.NotNull(user.TwoFactorProviders);
    }

    [Theory, BitAutoData]
    public async Task RecoverTwoFactorAsync_IncorrectCode_ReturnsFalse(
        User user, SutProvider<UserService> sutProvider)
    {
        // Arrange
        var recoveryCode = "1234";
        user.TwoFactorRecoveryCode = "4567";

        // Act
        var response = await sutProvider.Sut.RecoverTwoFactorAsync(user, recoveryCode);

        // Assert
        Assert.False(response);
        Assert.NotNull(user.TwoFactorProviders);
    }

    private static void SetupUserAndDevice(User user,
        bool shouldHavePassword)
    {
        if (shouldHavePassword)
        {
            user.MasterPassword = "test_password";
        }
        else
        {
            user.MasterPassword = null;
        }
    }

    [Theory]
    [BitAutoData("")]
    [BitAutoData(" ")]
    [BitAutoData("\t")]
    public async Task AdminResetPasswordAsync_EmptyOrWhitespaceResetPasswordKey_ThrowsBadRequest(
        string resetPasswordKey,
        SutProvider<UserService> sutProvider,
        Organization organization,
        OrganizationUser orgUser,
        [Policy(PolicyType.ResetPassword, true)] PolicyStatus policy)
    {
        // Arrange
        organization.UseResetPassword = true;
        orgUser.Status = OrganizationUserStatusType.Confirmed;
        orgUser.OrganizationId = organization.Id;
        orgUser.ResetPasswordKey = resetPasswordKey;
        orgUser.UserId = Guid.NewGuid();

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(organization.Id)
            .Returns(organization);
        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organization.Id, PolicyType.ResetPassword)
            .Returns(policy);
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdAsync(orgUser.Id)
            .Returns(orgUser);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.AdminResetPasswordAsync(
                OrganizationUserType.Owner, organization.Id, orgUser.Id, "newPassword", "key"));
        Assert.Equal("Organization User not valid", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_WithClaimedAccount_ThrowsBadRequestException(
        User user,
        Organization organization,
        SutProvider<UserService> sutProvider)
    {
        organization.Enabled = true;
        organization.UseOrganizationDomains = true;

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByVerifiedUserEmailDomainAsync(user.Id)
            .Returns([organization]);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.DeleteAsync(user));

        Assert.Equal(new CannotDeleteClaimedAccountError().Message, exception.Message);
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .DidNotReceive().GetCountByOnlyOwnerAsync(user.Id);
        await sutProvider.GetDependency<IUserRepository>().DidNotReceive().DeleteAsync(user);
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_WithGatewaySubscription_CallsSubscriberService(
        User user,
        SutProvider<UserService> sutProvider)
    {
        user.GatewaySubscriptionId = "sub_test";

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByVerifiedUserEmailDomainAsync(user.Id)
            .Returns([]);

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetCountByOnlyOwnerAsync(user.Id)
            .Returns(0);

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetCountByOnlyOwnerAsync(user.Id)
            .Returns(0);

        var result = await sutProvider.Sut.DeleteAsync(user);

        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<ISubscriberService>()
            .Received(1)
            .CancelSubscription(
                user,
                cancelImmediately: false,
                Arg.Is<OffboardingSurveyResponse>(r => r.UserId == user.Id));
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_WithFileSends_DeletesFilesBeforeDbRecords(
        User user,
        SutProvider<UserService> sutProvider)
    {
        // Ensuring that the file is deleted first avoids the following situation:
        // 1. DB row is deleted successfully
        // 2. File blob fails to delete
        // 3. File blob still exists but with no parent Send
        user.GatewaySubscriptionId = null;

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByVerifiedUserEmailDomainAsync(user.Id)
            .Returns([]);

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetCountByOnlyOwnerAsync(user.Id)
            .Returns(0);

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetCountByOnlyOwnerAsync(user.Id)
            .Returns(0);

        var callOrder = new List<string>();
        sutProvider.GetDependency<ISendFileStorageService>()
            .DeleteFilesForUserAsync(user.Id)
            .Returns(Task.CompletedTask)
            .AndDoes(_ => callOrder.Add("file"));
        sutProvider.GetDependency<IUserRepository>()
            .DeleteAsync(user)
            .Returns(Task.CompletedTask)
            .AndDoes(_ => callOrder.Add("db"));

        var result = await sutProvider.Sut.DeleteAsync(user);

        Assert.True(result.Succeeded);
        await sutProvider.GetDependency<ISendFileStorageService>()
            .Received(1).DeleteFilesForUserAsync(user.Id);
        Assert.Equal(new[] { "file", "db" }, callOrder);
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_WithTokenAndInvalidToken_ReturnsFailedResult(User user)
    {
        var sutProvider = new SutProvider<UserService>()
            .CreateWithUserServiceCustomizations(user);

        var result = await sutProvider.Sut.DeleteAsync(user, "not_the_right_token");

        Assert.False(result.Succeeded);
        await sutProvider.GetDependency<IOrganizationRepository>()
            .DidNotReceive().GetByVerifiedUserEmailDomainAsync(Arg.Any<Guid>());
        await sutProvider.GetDependency<IUserRepository>().DidNotReceive().DeleteAsync(user);
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_WithTokenAndClaimedAccount_ThrowsBadRequestException(
        User user, Organization organization)
    {
        organization.Enabled = true;
        organization.UseOrganizationDomains = true;

        var sutProvider = new SutProvider<UserService>()
            .CreateWithUserServiceCustomizations(user);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByVerifiedUserEmailDomainAsync(user.Id)
            .Returns([organization]);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.DeleteAsync(user, "otp_token"));

        Assert.Equal(new CannotDeleteClaimedAccountError().Message, exception.Message);
        await sutProvider.GetDependency<IUserRepository>().DidNotReceive().DeleteAsync(user);
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_WithTokenAndUnclaimedAccount_DeletesUser(User user)
    {
        user.GatewaySubscriptionId = null;

        var sutProvider = new SutProvider<UserService>()
            .CreateWithUserServiceCustomizations(user);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByVerifiedUserEmailDomainAsync(user.Id)
            .Returns([]);

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetCountByOnlyOwnerAsync(user.Id)
            .Returns(0);
        sutProvider.GetDependency<IProviderUserRepository>()
            .GetCountByOnlyOwnerAsync(user.Id)
            .Returns(0);

        var result = await sutProvider.Sut.DeleteAsync(user, "otp_token");

        Assert.True(result.Succeeded);
        await sutProvider.GetDependency<IUserRepository>().Received(1).DeleteAsync(user);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task SetKeyConnectorKeyAsync_Success_SetsKeyAndAppliesAcceptFlag(
        bool acceptOrganizationInvite,
        SutProvider<UserService> sutProvider, User user, string key, Organization org, OrganizationUser orgUser)
    {
        // Arrange
        user.UsesKeyConnector = false;
        sutProvider.GetDependency<ICurrentContext>().Organizations.Returns([]);
        SetupKeyConnectorOrganizationUser(sutProvider, user, org, orgUser);

        // Act
#pragma warning disable CS0618 // intentionally exercising the obsolete V1 path
        var result = await sutProvider.Sut.SetKeyConnectorKeyAsync(user, key, org.Identifier!,
            acceptOrganizationInvite);
#pragma warning restore CS0618

        // Assert
        Assert.True(result.Succeeded);
        await sutProvider.GetDependency<IUserRepository>().Received(1)
            .ReplaceAsync(Arg.Is<User>(u =>
                u.Id == user.Id &&
                u.Key == key &&
                u.UsesKeyConnector &&
                u.RevisionDate == u.AccountRevisionDate));
        await sutProvider.GetDependency<IEventService>().Received(1)
            .LogUserEventAsync(user.Id, EventType.User_MigratedKeyToKeyConnector);

        var acceptOrgUserCommand = sutProvider.GetDependency<IAcceptOrgUserCommand>();
        await acceptOrgUserCommand.Received(acceptOrganizationInvite ? 1 : 0)
            .AcceptOrgUserAsync(orgUser, user, sutProvider.Sut);
        await acceptOrgUserCommand.DidNotReceiveWithAnyArgs()
            .AcceptOrgUserByOrgSsoIdAsync(default!, default!, default!);
    }

    [Theory, BitAutoData]
    public async Task SetKeyConnectorKeyAsync_DefaultAcceptOrganizationInvite_AcceptsOrgUser(
        SutProvider<UserService> sutProvider, User user, string key, Organization org, OrganizationUser orgUser)
    {
        // Arrange
        user.UsesKeyConnector = false;
        sutProvider.GetDependency<ICurrentContext>().Organizations.Returns([]);
        SetupKeyConnectorOrganizationUser(sutProvider, user, org, orgUser);

        // Act
#pragma warning disable CS0618 // intentionally exercising the obsolete V1 path
        var result = await sutProvider.Sut.SetKeyConnectorKeyAsync(user, key, org.Identifier!);
#pragma warning restore CS0618

        // Assert
        Assert.True(result.Succeeded);
        await sutProvider.GetDependency<IAcceptOrgUserCommand>().Received(1)
            .AcceptOrgUserAsync(orgUser, user, sutProvider.Sut);
    }

    [Theory, BitAutoData]
    public async Task SetKeyConnectorKeyAsync_AlreadyUsesKeyConnector_ReturnsFailedAndDoesNotWrite(
        SutProvider<UserService> sutProvider, User user, string key, string orgIdentifier)
    {
        // Arrange
        user.UsesKeyConnector = true;

        // Act
#pragma warning disable CS0618 // intentionally exercising the obsolete V1 path
        var result = await sutProvider.Sut.SetKeyConnectorKeyAsync(user, key, orgIdentifier);
#pragma warning restore CS0618

        // Assert
        Assert.False(result.Succeeded);
        await sutProvider.GetDependency<IOrganizationRepository>().DidNotReceiveWithAnyArgs()
            .GetByIdentifierAsync(default!);
        await AssertNoKeyConnectorWritesAsync(sutProvider);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task SetKeyConnectorKeyAsync_OrganizationNotFound_ThrowsAndDoesNotWrite(
        bool acceptOrganizationInvite,
        SutProvider<UserService> sutProvider, User user, string key, string orgIdentifier)
    {
        // Arrange
        user.UsesKeyConnector = false;
        sutProvider.GetDependency<ICurrentContext>().Organizations.Returns([]);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdentifierAsync(orgIdentifier)
            .ReturnsNull();

        // Act & Assert
#pragma warning disable CS0618 // intentionally exercising the obsolete V1 path
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.SetKeyConnectorKeyAsync(user, key, orgIdentifier, acceptOrganizationInvite));
#pragma warning restore CS0618
        Assert.Equal("Organization invalid.", exception.Message);

        await AssertNoKeyConnectorWritesAsync(sutProvider);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task SetKeyConnectorKeyAsync_UserNotFoundInOrganization_ThrowsAndDoesNotWrite(
        bool acceptOrganizationInvite,
        SutProvider<UserService> sutProvider, User user, string key, Organization org)
    {
        // Arrange
        user.UsesKeyConnector = false;
        sutProvider.GetDependency<ICurrentContext>().Organizations.Returns([]);
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdentifierAsync(org.Identifier!)
            .Returns(org);
        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(org.Id, user)
            .ReturnsNull();

        // Act & Assert
#pragma warning disable CS0618 // intentionally exercising the obsolete V1 path
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.SetKeyConnectorKeyAsync(user, key, org.Identifier!, acceptOrganizationInvite));
#pragma warning restore CS0618
        Assert.Equal("User not found within organization.", exception.Message);

        await AssertNoKeyConnectorWritesAsync(sutProvider);
    }

    private static void SetupKeyConnectorOrganizationUser(SutProvider<UserService> sutProvider, User user,
        Organization org, OrganizationUser orgUser)
    {
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdentifierAsync(org.Identifier!)
            .Returns(org);
        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(org.Id, user)
            .Returns(orgUser);
    }

    private static async Task AssertNoKeyConnectorWritesAsync(SutProvider<UserService> sutProvider)
    {
        await sutProvider.GetDependency<IUserRepository>().DidNotReceiveWithAnyArgs().ReplaceAsync(default!);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs()
            .LogUserEventAsync(default, default);
        await sutProvider.GetDependency<IAcceptOrgUserCommand>().DidNotReceiveWithAnyArgs()
            .AcceptOrgUserAsync(default!, default!, default!);
    }

    // PM-37165: locks in the legacy path's non-write of LastApiKeyRotationDate. Once the
    // PM37165_RotateUserApiKeyCommand flag is cleaned up and this method is deleted, this
    // test goes with it.
    [Theory, BitAutoData]
    public async Task RotateApiKeyAsync_LegacyPath_DoesNotSetLastApiKeyRotationDate(
        SutProvider<UserService> sutProvider, User user)
    {
        user.LastApiKeyRotationDate = null;

#pragma warning disable CS0618 // intentionally exercising the obsolete legacy path
        await sutProvider.Sut.RotateApiKeyAsync(user);
#pragma warning restore CS0618

        Assert.Null(user.LastApiKeyRotationDate);
    }
}

public static class UserServiceSutProviderExtensions
{
    /// <summary>
    /// Arranges a fake token provider. Must call as part of a builder pattern that ends in Create(), as it modifies
    /// the SutProvider build chain.
    /// </summary>
    private static SutProvider<UserService> SetFakeTokenProvider(this SutProvider<UserService> sutProvider, User user)
    {
        var fakeUserTwoFactorProvider = Substitute.For<IUserTwoFactorTokenProvider<User>>();

        fakeUserTwoFactorProvider
            .GenerateAsync(Arg.Any<string>(), Arg.Any<UserManager<User>>(), user)
            .Returns("OTP_TOKEN");

        fakeUserTwoFactorProvider
            .ValidateAsync(Arg.Any<string>(), Arg.Is<string>(s => s != "otp_token"), Arg.Any<UserManager<User>>(), user)
            .Returns(false);

        fakeUserTwoFactorProvider
            .ValidateAsync(Arg.Any<string>(), "otp_token", Arg.Any<UserManager<User>>(), user)
            .Returns(true);

        var fakeIdentityOptions = Substitute.For<IOptions<IdentityOptions>>();

        fakeIdentityOptions
            .Value
            .Returns(new IdentityOptions
            {
                Tokens = new TokenOptions
                {
                    ProviderMap = new Dictionary<string, TokenProviderDescriptor>()
                    {
                        ["Email"] = new TokenProviderDescriptor(typeof(IUserTwoFactorTokenProvider<User>))
                        {
                            ProviderInstance = fakeUserTwoFactorProvider,
                        },
                        // The delete-recover-token endpoint's DeleteAsync(User, string) looks up by "Default", not "Email".
                        [TokenOptions.DefaultProvider] = new TokenProviderDescriptor(typeof(IUserTwoFactorTokenProvider<User>))
                        {
                            ProviderInstance = fakeUserTwoFactorProvider,
                        }
                    }
                }
            });

        sutProvider.SetDependency(fakeIdentityOptions);
        // Also set the fake provider dependency so that we can retrieve it easily via GetDependency
        sutProvider.SetDependency(fakeUserTwoFactorProvider);

        return sutProvider;
    }

    /// <summary>
    /// Properly registers IUserPasswordStore as IUserStore so it's injected when the sut is initialized.
    /// </summary>
    private static SutProvider<UserService> SetUserPasswordStore(this SutProvider<UserService> sutProvider)
    {
        var substitutedUserPasswordStore = Substitute.For<IUserPasswordStore<User>>();

        // IUserPasswordStore must be registered under the IUserStore parameter to be properly injected
        // because this is what the constructor expects
        sutProvider.SetDependency<IUserStore<User>>(substitutedUserPasswordStore);

        // Also store it under its own type for retrieval and configuration
        sutProvider.SetDependency(substitutedUserPasswordStore);

        return sutProvider;
    }

    /// <summary>
    /// This is a hack: when autofixture initializes the sut in sutProvider, it overwrites the public
    /// PasswordHasher property with a new substitute, so it loses the configured sutProvider mock.
    /// This doesn't usually happen because our dependencies are not usually public.
    /// Call this AFTER SutProvider.Create().
    /// </summary>
    private static SutProvider<UserService> FixPasswordHasherBug(this SutProvider<UserService> sutProvider)
    {
        // Get the configured sutProvider mock and assign it back to the public property in the base class
        sutProvider.Sut.PasswordHasher = sutProvider.GetDependency<IPasswordHasher<User>>();
        return sutProvider;
    }

    /// <summary>
    /// A helper that combines all SutProvider configuration usually required for UserService.
    /// Call this instead of SutProvider.Create, after any additional configuration your test needs.
    /// </summary>
    public static SutProvider<UserService> CreateWithUserServiceCustomizations(this SutProvider<UserService> sutProvider, User user)
        => sutProvider
            .SetUserPasswordStore()
            .SetFakeTokenProvider(user)
            .Create()
            .FixPasswordHasherBug();

}
