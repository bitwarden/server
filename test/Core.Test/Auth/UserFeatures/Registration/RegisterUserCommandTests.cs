using System.Text;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Business.Tokenables;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.InviteLinks;
using Bit.Core.AdminConsole.OrganizationFeatures.InviteLinks.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Models.Api.Request.Accounts;
using Bit.Core.Auth.Models.Business.Tokenables;
using Bit.Core.Auth.UserFeatures.Registration;
using Bit.Core.Auth.UserFeatures.Registration.Implementations;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Premium.Services;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.OrganizationFeatures.OrganizationSponsorships.FamiliesForEnterprise.Interfaces;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Test.AdminConsole.AutoFixture;
using Bit.Core.Tokens;
using Bit.Core.Utilities;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Helpers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using NSubstitute;
using OneOf.Types;
using Xunit;
using EmergencyAccessEntity = Bit.Core.Auth.Entities.EmergencyAccess;

namespace Bit.Core.Test.Auth.UserFeatures.Registration;

[SutProviderCustomize]
public class RegisterUserCommandTests
{
    // -----------------------------------------------------------------------------------------------
    // RegisterUser tests
    // -----------------------------------------------------------------------------------------------

    [Theory]
    [BitAutoData]
    public async Task RegisterUser_Succeeds(SutProvider<RegisterUserCommand> sutProvider, User user)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUser(user);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(user);

        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendWelcomeEmailAsync(user);

        // The reverse Premium trial outcome is decided once, for this registration path.
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>().Received(1).Assign(user, RegistrationPath.Other);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUser_WhenCreateUserFails_ReturnsIdentityResultFailed(SutProvider<RegisterUserCommand> sutProvider, User user)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user)
            .Returns(IdentityResult.Failed());

        // Act
        var result = await sutProvider.Sut.RegisterUser(user);

        // Assert
        Assert.False(result.Succeeded);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(user);

        await sutProvider.GetDependency<IMailService>()
            .DidNotReceive()
            .SendWelcomeEmailAsync(Arg.Any<User>());
    }

    // -----------------------------------------------------------------------------------------------
    // RegisterSSOAutoProvisionedUserAsync tests
    // -----------------------------------------------------------------------------------------------
    [Theory, BitAutoData]
    public async Task RegisterSSOAutoProvisionedUserAsync_Success(
        User user,
        Organization organization,
        SutProvider<RegisterUserCommand> sutProvider)
    {
        // Arrange
        user.Id = Guid.NewGuid();
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        organization.Id = Guid.NewGuid();
        organization.Name = "Test Organization";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), organization.Id)
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user)
            .Returns(IdentityResult.Success);

        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.MjmlWelcomeEmailTemplates)
            .Returns(true);

        // Act
        var result = await sutProvider.Sut.RegisterSSOAutoProvisionedUserAsync(user, organization);

        // Assert
        Assert.True(result.Succeeded);
        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(user);

        // The reverse Premium trial outcome is decided once, for this registration path.
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>().Received(1).Assign(user, RegistrationPath.SsoProvisioned);
    }

    [Theory, BitAutoData]
    public async Task RegisterSSOAutoProvisionedUserAsync_UserRegistrationFails_ReturnsFailedResult(
        User user,
        Organization organization,
        SutProvider<RegisterUserCommand> sutProvider)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), organization.Id)
            .Returns(false);

        var expectedError = new IdentityError();
        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user)
            .Returns(IdentityResult.Failed(expectedError));

        // Act
        var result = await sutProvider.Sut.RegisterSSOAutoProvisionedUserAsync(user, organization);

        // Assert
        Assert.False(result.Succeeded);
        Assert.Contains(expectedError, result.Errors);
        await sutProvider.GetDependency<IMailService>()
            .DidNotReceive()
            .SendOrganizationUserWelcomeEmailAsync(Arg.Any<User>(), Arg.Any<string>());
    }

    [Theory]
    [BitAutoData(PlanType.EnterpriseAnnually)]
    [BitAutoData(PlanType.EnterpriseMonthly)]
    [BitAutoData(PlanType.TeamsAnnually)]
    public async Task RegisterSSOAutoProvisionedUserAsync_EnterpriseOrg_SendsOrganizationWelcomeEmail(
        PlanType planType,
        User user,
        Organization organization,
        SutProvider<RegisterUserCommand> sutProvider)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        organization.PlanType = planType;
        organization.Name = "Enterprise Org";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), organization.Id)
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user)
            .Returns(IdentityResult.Success);

        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.MjmlWelcomeEmailTemplates)
            .Returns(true);

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdAsync(Arg.Any<Guid>())
            .Returns((OrganizationUser)null);

        // Act
        await sutProvider.Sut.RegisterSSOAutoProvisionedUserAsync(user, organization);

        // Assert
        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendOrganizationUserWelcomeEmailAsync(user, organization.Name);
    }

    [Theory, BitAutoData]
    public async Task RegisterSSOAutoProvisionedUserAsync_FeatureFlagDisabled_SendsLegacyWelcomeEmail(
        User user,
        Organization organization,
        SutProvider<RegisterUserCommand> sutProvider)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), organization.Id)
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user)
            .Returns(IdentityResult.Success);

        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.MjmlWelcomeEmailTemplates)
            .Returns(false);

        // Act
        await sutProvider.Sut.RegisterSSOAutoProvisionedUserAsync(user, organization);

        // Assert
        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendWelcomeEmailAsync(user);
    }

    // -----------------------------------------------------------------------------------------------
    // RegisterUserWithOrganizationInviteToken tests
    // -----------------------------------------------------------------------------------------------

    // Simple happy path test
    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaOrganizationInviteToken_NoOrgInviteOrOrgUserIdOrReferenceData_Succeeds(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        user.ReferenceData = null;

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaOrganizationInviteToken(user, registerFinishData, null, null);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(user, registerFinishData);
    }

    // Complex happy path test
    [Theory]
    [BitAutoData(false, null)]
    [BitAutoData(true, "sampleInitiationPath")]
    [BitAutoData(true, "Secrets Manager trial")]
    public async Task RegisterUserViaOrganizationInviteToken_ComplexHappyPath_Succeeds(bool addUserReferenceData, string initiationPath,
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData, OrganizationUser orgUser, string orgInviteToken, Guid orgUserId,
        [Policy(PolicyType.TwoFactorAuthentication, true)] PolicyStatus policy)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<IGlobalSettings>()
            .DisableUserRegistration.Returns(false);

        sutProvider.GetDependency<IGlobalSettings>()
            .DisableUserRegistration.Returns(true);

        orgUser.Email = user.Email;
        orgUser.Id = orgUserId;
        orgUser.Status = OrganizationUserStatusType.Invited;

        var orgInviteTokenable = new OrgUserInviteTokenable(orgUser);

        sutProvider.GetDependency<IDataProtectorTokenFactory<OrgUserInviteTokenable>>()
            .TryUnprotect(orgInviteToken, out Arg.Any<OrgUserInviteTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = orgInviteTokenable;
                return true;
            });

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdAsync(orgUserId)
            .Returns(orgUser);

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(orgUser.OrganizationId, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        user.ReferenceData = addUserReferenceData ? $"{{\"initiationPath\":\"{initiationPath}\"}}" : null;

        // Act
        var result = await sutProvider.Sut.RegisterUserViaOrganizationInviteToken(user, registerFinishData, orgInviteToken, orgUserId);

        // Assert
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .GetByIdAsync(orgUserId);

        await sutProvider.GetDependency<IPolicyQuery>()
            .Received(1)
            .RunAsync(orgUser.OrganizationId, PolicyType.TwoFactorAuthentication);

        sutProvider.GetDependency<IUserService>()
            .Received(1)
            .SetTwoFactorProvider(user, TwoFactorProviderType.Email);

        // example serialized data: {"1":{"Enabled":true,"MetaData":{"Email":"0dbf746c-deaf-4318-811e-d98ea7155075"}}}
        var twoFactorProviders = new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.Email] = new TwoFactorProvider
            {
                MetaData = new Dictionary<string, object> { ["Email"] = user.Email.ToLowerInvariant() },
                Enabled = true
            }
        };

        var serializedTwoFactorProviders =
            JsonHelpers.LegacySerialize(twoFactorProviders, JsonHelpers.LegacyEnumKeyResolver);

        Assert.Equal(user.TwoFactorProviders, serializedTwoFactorProviders);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(Arg.Is<User>(u => u.EmailVerified && u.ApiKey != null), registerFinishData);

        if (addUserReferenceData)
        {
            if (initiationPath.Contains("Secrets Manager trial"))
            {
                await sutProvider.GetDependency<IMailService>()
                    .Received(1)
                    .SendTrialInitiationEmailAsync(user.Email);
            }
            else
            {
                await sutProvider.GetDependency<IMailService>()
                    .Received(1)
                    .SendWelcomeEmailAsync(user);
            }
        }
        else
        {
            // Even if user doesn't have reference data, we should send them welcome email
            await sutProvider.GetDependency<IMailService>()
                .Received(1)
                .SendWelcomeEmailAsync(user);
        }

        Assert.True(result.Succeeded);


        // The reverse Premium trial outcome is decided once, for this registration path.
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>().Received(1).Assign(user, RegistrationPath.OrganizationInvite);
    }

    [Theory]
    [BitAutoData("invalidOrgInviteToken")]
    [BitAutoData("nullOrgInviteToken")]
    [BitAutoData("nullOrgUserId")]
    public async Task RegisterUserViaOrganizationInviteToken_MissingOrInvalidOrgInviteDataWithDisabledOpenRegistration_ThrowsBadRequestException(string scenario,
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData, OrganizationUser orgUser, string orgInviteToken, Guid? orgUserId)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IGlobalSettings>()
            .DisableUserRegistration.Returns(true);

        switch (scenario)
        {
            case "invalidOrgInviteToken":
                orgUser.Email = null; // make org user not match user and thus make tokenable invalid
                var orgInviteTokenable = new OrgUserInviteTokenable(orgUser);

                sutProvider.GetDependency<IDataProtectorTokenFactory<OrgUserInviteTokenable>>()
                    .TryUnprotect(orgInviteToken, out Arg.Any<OrgUserInviteTokenable>())
                    .Returns(callInfo =>
                    {
                        callInfo[1] = orgInviteTokenable;
                        return true;
                    });
                break;
            case "nullOrgInviteToken":
                orgInviteToken = null;
                break;
            case "nullOrgUserId":
                orgUserId = default;
                break;
        }

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.RegisterUserViaOrganizationInviteToken(user, registerFinishData, orgInviteToken, orgUserId));
        Assert.Equal("Open registration has been disabled by the system administrator.", exception.Message);
    }

    [Theory]
    [BitAutoData("invalidOrgInviteToken")]
    [BitAutoData("nullOrgInviteToken")]
    [BitAutoData("nullOrgUserId")]
    public async Task RegisterUserViaOrganizationInviteToken_MissingOrInvalidOrgInviteDataWithEnabledOpenRegistration_ThrowsBadRequestException(string scenario,
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData, OrganizationUser orgUser, string orgInviteToken, Guid? orgUserId)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IGlobalSettings>()
            .DisableUserRegistration.Returns(false);

        string expectedErrorMessage = null;
        switch (scenario)
        {
            case "invalidOrgInviteToken":
                orgUser.Email = null; // make org user not match user and thus make tokenable invalid
                var orgInviteTokenable = new OrgUserInviteTokenable(orgUser);

                sutProvider.GetDependency<IDataProtectorTokenFactory<OrgUserInviteTokenable>>()
                    .TryUnprotect(orgInviteToken, out Arg.Any<OrgUserInviteTokenable>())
                    .Returns(callInfo =>
                    {
                        callInfo[1] = orgInviteTokenable;
                        return true;
                    });

                expectedErrorMessage = "Invalid token.";
                break;
            case "nullOrgInviteToken":
                orgInviteToken = null;
                expectedErrorMessage = "Organization user id cannot be provided without an organization invite token.";
                break;
            case "nullOrgUserId":
                orgUserId = default;
                expectedErrorMessage = "Organization invite token cannot be validated without an organization user id.";
                break;
        }

        user.ReferenceData = null;

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaOrganizationInviteToken(user, registerFinishData, orgInviteToken, orgUserId));
        Assert.Equal(expectedErrorMessage, exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaOrganizationInviteToken_BlockedDomainFromDifferentOrg_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData, OrganizationUser orgUser, string orgInviteToken, Guid orgUserId,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy)
    {
        // Arrange
        user.Email = "user@blocked-domain.com";
        orgUser.Email = user.Email;
        orgUser.Id = orgUserId;
        orgUser.Status = OrganizationUserStatusType.Invited;
        var blockingOrganizationId = Guid.NewGuid(); // Different org that has the domain blocked
        orgUser.OrganizationId = Guid.NewGuid(); // The org they're trying to join

        var orgInviteTokenable = new OrgUserInviteTokenable(orgUser);

        sutProvider.GetDependency<IDataProtectorTokenFactory<OrgUserInviteTokenable>>()
            .TryUnprotect(orgInviteToken, out Arg.Any<OrgUserInviteTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = orgInviteTokenable;
                return true;
            });

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdAsync(orgUserId)
            .Returns(orgUser);

        // Mock the new overload that excludes the organization - it should return true (domain IS blocked by another org)
        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("blocked-domain.com", orgUser.OrganizationId)
            .Returns(true);

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(Arg.Any<Guid>(), PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaOrganizationInviteToken(user, registerFinishData, orgInviteToken, orgUserId));
        Assert.Equal("This email address is claimed by an organization using Bitwarden.", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaOrganizationInviteToken_BlockedDomainFromSameOrg_Succeeds(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData, OrganizationUser orgUser, string orgInviteToken, Guid orgUserId,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy)
    {
        // Arrange
        user.Email = "user@company-domain.com";
        user.ReferenceData = null;
        orgUser.Email = user.Email;
        orgUser.Id = orgUserId;
        orgUser.Status = OrganizationUserStatusType.Invited;
        // The organization owns the domain and is trying to invite the user
        orgUser.OrganizationId = Guid.NewGuid();

        var orgInviteTokenable = new OrgUserInviteTokenable(orgUser);

        sutProvider.GetDependency<IDataProtectorTokenFactory<OrgUserInviteTokenable>>()
            .TryUnprotect(orgInviteToken, out Arg.Any<OrgUserInviteTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = orgInviteTokenable;
                return true;
            });

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdAsync(orgUserId)
            .Returns(orgUser);

        // Mock the new overload - it should return false (domain is NOT blocked by OTHER orgs)
        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("company-domain.com", orgUser.OrganizationId)
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(Arg.Any<Guid>(), PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaOrganizationInviteToken(user, registerFinishData, orgInviteToken, orgUserId);

        // Assert
        Assert.True(result.Succeeded);
        await sutProvider.GetDependency<IOrganizationDomainRepository>()
            .Received(1)
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("company-domain.com", orgUser.OrganizationId);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaOrganizationInviteToken_WithValidTokenButNullOrgUser_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData, OrganizationUser orgUser, string orgInviteToken, Guid orgUserId)
    {
        // Arrange
        user.Email = "user@example.com";
        orgUser.Email = user.Email;
        orgUser.Id = orgUserId;

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        var orgInviteTokenable = new OrgUserInviteTokenable(orgUser);

        sutProvider.GetDependency<IDataProtectorTokenFactory<OrgUserInviteTokenable>>()
            .TryUnprotect(orgInviteToken, out Arg.Any<OrgUserInviteTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = orgInviteTokenable;
                return true;
            });

        // Mock GetByIdAsync to return null - simulating a deleted or non-existent organization user
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdAsync(orgUserId)
            .Returns((OrganizationUser)null);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaOrganizationInviteToken(user, registerFinishData, orgInviteToken, orgUserId));
        Assert.Equal("Invalid organization user invitation.", exception.Message);

        // Verify that GetByIdAsync was called
        await sutProvider.GetDependency<IOrganizationUserRepository>()
            .Received(1)
            .GetByIdAsync(orgUserId);

        // Verify that user creation was never attempted
        await sutProvider.GetDependency<ICreateUserCommand>()
            .DidNotReceive()
            .CreateAsync(Arg.Any<User>(), Arg.Any<RegisterFinishData>());
    }

    [Theory]
    [BitAutoData(OrganizationUserStatusType.Revoked)]
    [BitAutoData(OrganizationUserStatusType.Accepted)]
    [BitAutoData(OrganizationUserStatusType.Confirmed)]
    [BitAutoData(OrganizationUserStatusType.Staged)]
    public async Task RegisterUserViaOrganizationInviteToken_OrgUserNotInvited_ThrowsBadRequestException(
        OrganizationUserStatusType status,
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData, OrganizationUser orgUser,
        string orgInviteToken, Guid orgUserId,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy)
    {
        // Arrange
        user.Email = "user@example.com";
        orgUser.Email = user.Email;
        orgUser.Id = orgUserId;
        orgUser.Status = status;

        var orgInviteTokenable = new OrgUserInviteTokenable(orgUser);

        sutProvider.GetDependency<IDataProtectorTokenFactory<OrgUserInviteTokenable>>()
            .TryUnprotect(orgInviteToken, out Arg.Any<OrgUserInviteTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = orgInviteTokenable;
                return true;
            });

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdAsync(orgUserId)
            .Returns(orgUser);

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(orgUser.OrganizationId, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaOrganizationInviteToken(user, registerFinishData, orgInviteToken, orgUserId));
        Assert.Equal("Invalid organization user invitation.", exception.Message);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .DidNotReceive()
            .CreateAsync(Arg.Any<User>(), Arg.Any<RegisterFinishData>());
    }

    // -----------------------------------------------------------------------------------------------
    // RegisterUserViaEmailVerificationToken tests
    // -----------------------------------------------------------------------------------------------

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationToken_Succeeds(SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData, string emailVerificationToken, bool receiveMarketingMaterials)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials, emailSent: true);
                return true;
            });

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaEmailVerificationToken(user, registerFinishData, emailVerificationToken);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(Arg.Is<User>(u => u.Name == user.Name && u.EmailVerified == true && u.ApiKey != null), registerFinishData);

        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendWelcomeEmailAsync(user);

        // The reverse Premium trial outcome is decided once, for this registration path.
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>().Received(1).Assign(user, RegistrationPath.EmailVerification, RegistrationSource.Standard);
    }

    [Theory]
    [BitAutoData(true, false, true)]
    [BitAutoData(false, true, false)]
    // TODO: PM-45479 - Delete the two null-EmailSent rows.
    [BitAutoData(new object?[] { null, true, true })]
    [BitAutoData(new object?[] { null, false, false })]
    public async Task RegisterUserViaEmailVerificationToken_SetsEmailVerifiedFromTokenEmailSent(
        bool? emailSent, bool enableEmailVerification, bool expectedEmailVerified,
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IGlobalSettings>()
            .EnableEmailVerification = enableEmailVerification;

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                var tokenable = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name);
                tokenable.EmailSent = emailSent;
                callInfo[1] = tokenable;
                return true;
            });

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaEmailVerificationToken(user, registerFinishData, emailVerificationToken);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(Arg.Is<User>(u => u.EmailVerified == expectedEmailVerified), registerFinishData);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationToken_InvalidToken_ThrowsBadRequestException(SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData, string emailVerificationToken, bool receiveMarketingMaterials)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create("wrongEmail@test.com", user.Name, receiveMarketingMaterials);
                return true;
            });

        // Act & Assert
        var result = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.RegisterUserViaEmailVerificationToken(user, registerFinishData, emailVerificationToken));
        Assert.Equal("Invalid email verification token.", result.Message);

    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationToken_DisabledOpenRegistration_ThrowsBadRequestException(SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData, string emailVerificationToken)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IGlobalSettings>()
            .DisableUserRegistration = true;

        // Act & Assert
        var result = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.RegisterUserViaEmailVerificationToken(user, registerFinishData, emailVerificationToken));
        Assert.Equal("Open registration has been disabled by the system administrator.", result.Message);

    }

    // -----------------------------------------------------------------------------------------------
    // RegisterUserViaEmailVerificationTokenAndOpenOrgInvite tests
    // -----------------------------------------------------------------------------------------------

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_ValidLink_PassesExcludeOrgId(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, bool receiveMarketingMaterials,
        Guid organizationId, Guid code,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials);
                return true;
            });

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organizationId, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        await sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(user, registerFinishData, emailVerificationToken, openOrgInvite);

        // Assert
        await sutProvider.GetDependency<IOrganizationDomainRepository>()
            .Received(1)
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), organizationId);
    }

    [Theory]
    [BitAutoData(true, false, true)]
    [BitAutoData(false, true, false)]
    // TODO: PM-45479 - Delete the two null-EmailSent rows.
    [BitAutoData(new object?[] { null, true, true })]
    [BitAutoData(new object?[] { null, false, false })]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_SetsEmailVerifiedFromTokenEmailSent(
        bool? emailSent, bool enableEmailVerification, bool expectedEmailVerified,
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, Guid organizationId, Guid code,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IGlobalSettings>()
            .EnableEmailVerification = enableEmailVerification;

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                var tokenable = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name);
                tokenable.EmailSent = emailSent;
                callInfo[1] = tokenable;
                return true;
            });

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organizationId, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(
            user, registerFinishData, emailVerificationToken, openOrgInvite);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(Arg.Is<User>(u => u.EmailVerified == expectedEmailVerified), registerFinishData);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_InvalidCode_ThrowsBadRequest(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, Guid organizationId, Guid code)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new InviteLinkNotFound()));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(user, registerFinishData, emailVerificationToken, openOrgInvite));
        Assert.Equal("Invalid or expired organization invite link.", exception.Message);

        await sutProvider.GetDependency<IPolicyQuery>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_LinksDisabled_ThrowsBadRequest(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, Guid organizationId, Guid code)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new InviteLinkNotAvailable()));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(user, registerFinishData, emailVerificationToken, openOrgInvite));
        Assert.Equal("Invalid or expired organization invite link.", exception.Message);

        await sutProvider.GetDependency<IPolicyQuery>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_LinksEnabled_UnblocksClaimedDomain(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, bool receiveMarketingMaterials,
        Guid organizationId, Guid code,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy)
    {
        // Arrange
        user.Email = "user@claimed-domain.com";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        // Excluded-org path returns false; unfiltered path would return true.
        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("claimed-domain.com", (Guid?)null)
            .Returns(true);
        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("claimed-domain.com", organizationId)
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials);
                return true;
            });

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organizationId, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(user, registerFinishData, emailVerificationToken, openOrgInvite);

        // Assert
        Assert.True(result.Succeeded);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_OpenRegistrationDisabled_Succeeds(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, bool receiveMarketingMaterials,
        Guid organizationId, Guid code,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy)
    {
        // The DisableUserRegistration self-hosted admin toggle targets open self-registration.
        // Possession of a valid open-org invite is the authorization for this path, so this method
        // must proceed with the toggle on — fedramp deployments rely on this combination.
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IGlobalSettings>()
            .DisableUserRegistration = true;

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials);
                return true;
            });

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organizationId, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        var result = await sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(
            user, registerFinishData, emailVerificationToken, openOrgInvite);

        Assert.True(result.Succeeded);
        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(user, registerFinishData);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_InvalidToken_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, bool receiveMarketingMaterials, Guid organizationId, Guid code)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        // Token unprotect yields a tokenable bound to a different email.
        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create("wrongEmail@test.com", user.Name, receiveMarketingMaterials);
                return true;
            });

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(user, registerFinishData, emailVerificationToken, openOrgInvite));
        Assert.Equal("Invalid email verification token.", exception.Message);

        await sutProvider.GetDependency<IPolicyQuery>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_NonMatchingUnicodeEmail_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, bool receiveMarketingMaterials, Guid organizationId, Guid code,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy)
    {
        // Arrange
        user.Email = "user@books.example";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organizationId, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Token unprotect yields a tokenable bound to a different email.
        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create("user@b\uA74Fks.example", user.Name, receiveMarketingMaterials, emailSent: true);
                return true;
            });

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(user, registerFinishData, emailVerificationToken, openOrgInvite));
        Assert.Equal("Invalid email verification token.", exception.Message);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .DidNotReceiveWithAnyArgs()
            .CreateAsync(default, default(RegisterFinishData));
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_TwoFactorPolicyEnabled_SeedsEmail2FaBeforeCreate(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, bool receiveMarketingMaterials, Guid organizationId, Guid code,
        [Policy(PolicyType.TwoFactorAuthentication, true)] PolicyStatus policy)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        user.TwoFactorProviders = null;
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials);
                return true;
            });

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organizationId, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        // Capture the User state at CreateAsync time so we can assert 2FA was seeded BEFORE create.
        string? twoFactorProvidersAtCreate = null;
        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(Arg.Do<User>(u => twoFactorProvidersAtCreate = u.TwoFactorProviders), registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(
            user, registerFinishData, emailVerificationToken, openOrgInvite);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<IPolicyQuery>()
            .Received(1)
            .RunAsync(organizationId, PolicyType.TwoFactorAuthentication);

        sutProvider.GetDependency<IUserService>()
            .Received(1)
            .SetTwoFactorProvider(user, TwoFactorProviderType.Email);

        var expectedTwoFactorProviders = new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.Email] = new TwoFactorProvider
            {
                MetaData = new Dictionary<string, object> { ["Email"] = user.Email.ToLowerInvariant() },
                Enabled = true
            }
        };
        var expectedSerialized = JsonHelpers.LegacySerialize(expectedTwoFactorProviders, JsonHelpers.LegacyEnumKeyResolver);
        Assert.Equal(expectedSerialized, twoFactorProvidersAtCreate);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_TwoFactorPolicyDisabled_DoesNotTouch2FA(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, bool receiveMarketingMaterials, Guid organizationId, Guid code,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        user.TwoFactorProviders = null;
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials);
                return true;
            });

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organizationId, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        string? twoFactorProvidersAtCreate = "sentinel";
        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(Arg.Do<User>(u => twoFactorProvidersAtCreate = u.TwoFactorProviders), registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(
            user, registerFinishData, emailVerificationToken, openOrgInvite);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<IPolicyQuery>()
            .Received(1)
            .RunAsync(organizationId, PolicyType.TwoFactorAuthentication);

        sutProvider.GetDependency<IUserService>()
            .DidNotReceiveWithAnyArgs()
            .SetTwoFactorProvider(default, default);

        Assert.Null(twoFactorProvidersAtCreate);
    }

    [Theory]
    [BitAutoData(PlanType.EnterpriseAnnually)]
    [BitAutoData(PlanType.EnterpriseMonthly)]
    [BitAutoData(PlanType.TeamsAnnually)]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_Succeeds_SendsOrgAwareWelcomeEmail(
        PlanType planType,
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        Organization organization, string emailVerificationToken, bool receiveMarketingMaterials, Guid code,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        organization.PlanType = planType;
        organization.Name = "Open Invite Org";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organization.Id, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organization.Id, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials);
                return true;
            });

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organization.Id, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(organization.Id)
            .Returns(organization);

        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.MjmlWelcomeEmailTemplates)
            .Returns(true);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(
            user, registerFinishData, emailVerificationToken, openOrgInvite);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<IOrganizationRepository>()
            .Received(1)
            .GetByIdAsync(organization.Id);

        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendOrganizationUserWelcomeEmailAsync(user, organization.Name);

        // The reverse Premium trial outcome is decided once, for this registration path.
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>().Received(1).Assign(user, RegistrationPath.EmailVerificationWithOpenOrganizationInvite);
    }

    [Theory]
    [BitAutoData(PlanType.FamiliesAnnually)]
    [BitAutoData(PlanType.Free)]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_Succeeds_FreeOrFamiliesOrg_SendsFamiliesWelcomeEmail(
        PlanType planType,
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        Organization organization, string emailVerificationToken, bool receiveMarketingMaterials, Guid code,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        organization.PlanType = planType;
        organization.Name = "Families Org";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organization.Id, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organization.Id, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials);
                return true;
            });

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organization.Id, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(organization.Id)
            .Returns(organization);

        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.MjmlWelcomeEmailTemplates)
            .Returns(true);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(
            user, registerFinishData, emailVerificationToken, openOrgInvite);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendFreeOrgOrFamilyOrgUserWelcomeEmailAsync(user, organization.Name);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_DomainBlockFires_ShortCircuitsBeforePolicyCheck(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, Guid organizationId, Guid code)
    {
        // Arrange
        user.Email = "user@blocked-domain.com";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        // The excluded-org filter still returns true — some OTHER org has claimed the domain.
        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("blocked-domain.com", organizationId)
            .Returns(true);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(user, registerFinishData, emailVerificationToken, openOrgInvite));
        Assert.Equal("This email address is claimed by an organization using Bitwarden.", exception.Message);

        await sutProvider.GetDependency<IPolicyQuery>()
            .DidNotReceiveWithAnyArgs()
            .RunAsync(default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_ComplexHappyPath_TwoFactorPolicyAndOrgAwareWelcomeEmail_Succeeds(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        Organization organization, string emailVerificationToken, bool receiveMarketingMaterials, Guid code,
        [Policy(PolicyType.TwoFactorAuthentication, true)] PolicyStatus policy)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        user.TwoFactorProviders = null;
        organization.PlanType = PlanType.EnterpriseAnnually;
        organization.Name = "Enterprise Open Invite Org";
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organization.Id, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organization.Id, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials);
                return true;
            });

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organization.Id, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        string? twoFactorProvidersAtCreate = null;
        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(Arg.Do<User>(u => twoFactorProvidersAtCreate = u.TwoFactorProviders), registerFinishData)
            .Returns(IdentityResult.Success);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(organization.Id)
            .Returns(organization);

        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.MjmlWelcomeEmailTemplates)
            .Returns(true);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(
            user, registerFinishData, emailVerificationToken, openOrgInvite);

        // Assert
        Assert.True(result.Succeeded);

        // 2FA seeded before create, in the expected shape.
        sutProvider.GetDependency<IUserService>()
            .Received(1)
            .SetTwoFactorProvider(user, TwoFactorProviderType.Email);
        var expectedTwoFactorProviders = new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.Email] = new TwoFactorProvider
            {
                MetaData = new Dictionary<string, object> { ["Email"] = user.Email.ToLowerInvariant() },
                Enabled = true
            }
        };
        var expectedSerialized = JsonHelpers.LegacySerialize(expectedTwoFactorProviders, JsonHelpers.LegacyEnumKeyResolver);
        Assert.Equal(expectedSerialized, twoFactorProvidersAtCreate);

        // Org-aware welcome email dispatched on success.
        await sutProvider.GetDependency<IOrganizationRepository>()
            .Received(1)
            .GetByIdAsync(organization.Id);
        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendOrganizationUserWelcomeEmailAsync(user, organization.Name);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationTokenAndOpenOrgInvite_ClaimedDomainBypassedAnd2FaPolicyEnabled_SeedsEmail2Fa(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, bool receiveMarketingMaterials, Guid organizationId, Guid code,
        [Policy(PolicyType.TwoFactorAuthentication, true)] PolicyStatus policy)
    {
        // Arrange — an email on a domain claimed by the invite's own org, plus Require-2FA policy on
        // that same org. Both fixes must fire together: the domain-block exclusion allows the user
        // to register at all, and the 2FA policy check must still seed Email 2FA before create.
        user.Email = "user@claimed.example.com";
        user.TwoFactorProviders = null;
        var openOrgInvite = new OpenOrgInviteRequestModel { OrganizationId = organizationId, Code = code };

        sutProvider.GetDependency<IValidateOrganizationInviteLinkQuery>()
            .ValidateAsync(organizationId, code, Arg.Any<string>())
            .Returns(new CommandResult(new None()));

        // Domain is globally claimed; only the invite's org exclusion unblocks it. If the code
        // failed to pass the excludeOrgId, this test would trip the block and throw.
        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Is<Guid?>(g => g == null))
            .Returns(true);
        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), organizationId)
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials);
                return true;
            });

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organizationId, PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        string? twoFactorProvidersAtCreate = null;
        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(Arg.Do<User>(u => twoFactorProvidersAtCreate = u.TwoFactorProviders), registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(
            user, registerFinishData, emailVerificationToken, openOrgInvite);

        // Assert
        Assert.True(result.Succeeded);

        // Domain check ran with the invite's org as the exclusion — proves the bypass path was taken.
        await sutProvider.GetDependency<IOrganizationDomainRepository>()
            .Received(1)
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), organizationId);

        // 2FA policy consulted and Email 2FA seeded before create.
        await sutProvider.GetDependency<IPolicyQuery>()
            .Received(1)
            .RunAsync(organizationId, PolicyType.TwoFactorAuthentication);
        sutProvider.GetDependency<IUserService>()
            .Received(1)
            .SetTwoFactorProvider(user, TwoFactorProviderType.Email);
        Assert.NotNull(twoFactorProvidersAtCreate);
    }

    // -----------------------------------------------------------------------------------------------
    // RegisterUserViaOrganizationSponsoredFreeFamilyPlanInviteToken tests
    // -----------------------------------------------------------------------------------------------

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaOrganizationSponsoredFreeFamilyPlanInviteToken_Succeeds(SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string orgSponsoredFreeFamilyPlanInviteToken)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IValidateRedemptionTokenCommand>()
            .ValidateRedemptionTokenAsync(orgSponsoredFreeFamilyPlanInviteToken, user.Email)
            .Returns((true, new OrganizationSponsorship()));

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaOrganizationSponsoredFreeFamilyPlanInviteToken(user, registerFinishData, orgSponsoredFreeFamilyPlanInviteToken);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(Arg.Is<User>(u => u.Name == user.Name && u.EmailVerified == true && u.ApiKey != null), registerFinishData);

        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendWelcomeEmailAsync(user);

        // The reverse Premium trial outcome is decided once, for this registration path.
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>().Received(1).Assign(user, RegistrationPath.SponsoredFamilies);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaOrganizationSponsoredFreeFamilyPlanInviteToken_InvalidToken_ThrowsBadRequestException(SutProvider<RegisterUserCommand> sutProvider, User user,
        RegisterFinishData registerFinishData, string orgSponsoredFreeFamilyPlanInviteToken)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IValidateRedemptionTokenCommand>()
            .ValidateRedemptionTokenAsync(orgSponsoredFreeFamilyPlanInviteToken, user.Email)
            .Returns((false, new OrganizationSponsorship()));

        // Act & Assert
        var result = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaOrganizationSponsoredFreeFamilyPlanInviteToken(user, registerFinishData, orgSponsoredFreeFamilyPlanInviteToken));
        Assert.Equal("Invalid org sponsored free family plan token.", result.Message);

    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaOrganizationSponsoredFreeFamilyPlanInviteToken_DisabledOpenRegistration_ThrowsBadRequestException(SutProvider<RegisterUserCommand> sutProvider, User user,
        RegisterFinishData registerFinishData, string orgSponsoredFreeFamilyPlanInviteToken)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IGlobalSettings>()
            .DisableUserRegistration = true;

        // Act & Assert
        var result = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaOrganizationSponsoredFreeFamilyPlanInviteToken(user, registerFinishData, orgSponsoredFreeFamilyPlanInviteToken));
        Assert.Equal("Open registration has been disabled by the system administrator.", result.Message);
    }

    // -----------------------------------------------------------------------------------------------
    // RegisterUserViaAcceptEmergencyAccessInviteToken tests
    // -----------------------------------------------------------------------------------------------

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaAcceptEmergencyAccessInviteToken_Succeeds(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        EmergencyAccessEntity emergencyAccess, string acceptEmergencyAccessInviteToken, Guid acceptEmergencyAccessId)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        emergencyAccess.Email = user.Email;
        emergencyAccess.Id = acceptEmergencyAccessId;

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<EmergencyAccessInviteTokenable>>()
            .TryUnprotect(acceptEmergencyAccessInviteToken, out Arg.Any<EmergencyAccessInviteTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = new EmergencyAccessInviteTokenable(emergencyAccess, 10);
                return true;
            });

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaAcceptEmergencyAccessInviteToken(user, registerFinishData, acceptEmergencyAccessInviteToken, acceptEmergencyAccessId);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(Arg.Is<User>(u => u.Name == user.Name && u.EmailVerified == true && u.ApiKey != null), registerFinishData);

        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendWelcomeEmailAsync(user);

        // The reverse Premium trial outcome is decided once, for this registration path.
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>().Received(1).Assign(user, RegistrationPath.EmergencyAccessInvite);

        // The outcome must be on the user before it is saved, so one write stores it.
        Received.InOrder(() =>
        {
            sutProvider.GetDependency<IReversePremiumTrialEnrollment>()
                .Assign(user, RegistrationPath.EmergencyAccessInvite);
            sutProvider.GetDependency<ICreateUserCommand>().CreateAsync(user, registerFinishData);
        });
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaAcceptEmergencyAccessInviteToken_InvalidToken_ThrowsBadRequestException(SutProvider<RegisterUserCommand> sutProvider, User user,
        RegisterFinishData registerFinishData, EmergencyAccessEntity emergencyAccess, string acceptEmergencyAccessInviteToken, Guid acceptEmergencyAccessId)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        emergencyAccess.Email = "wrong@email.com";
        emergencyAccess.Id = acceptEmergencyAccessId;

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IDataProtectorTokenFactory<EmergencyAccessInviteTokenable>>()
            .TryUnprotect(acceptEmergencyAccessInviteToken, out Arg.Any<EmergencyAccessInviteTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = new EmergencyAccessInviteTokenable(emergencyAccess, 10);
                return true;
            });

        // Act & Assert
        var result = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaAcceptEmergencyAccessInviteToken(user, registerFinishData, acceptEmergencyAccessInviteToken, acceptEmergencyAccessId));
        Assert.Equal("Invalid accept emergency access invite token.", result.Message);

    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaAcceptEmergencyAccessInviteToken_DisabledOpenRegistration_ThrowsBadRequestException(SutProvider<RegisterUserCommand> sutProvider, User user,
        RegisterFinishData registerFinishData, string acceptEmergencyAccessInviteToken, Guid acceptEmergencyAccessId)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IGlobalSettings>()
            .DisableUserRegistration = true;

        // Act & Assert
        var result = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaAcceptEmergencyAccessInviteToken(user, registerFinishData, acceptEmergencyAccessInviteToken, acceptEmergencyAccessId));
        Assert.Equal("Open registration has been disabled by the system administrator.", result.Message);
    }

    // -----------------------------------------------------------------------------------------------
    // RegisterUserViaProviderInviteToken tests
    // -----------------------------------------------------------------------------------------------

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaProviderInviteToken_Succeeds(SutProvider<RegisterUserCommand> sutProvider,
        User user, RegisterFinishData registerFinishData, Guid providerUserId)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        // Start with plaintext
        var nowMillis = CoreHelpers.ToEpocMilliseconds(DateTime.UtcNow);
        var decryptedProviderInviteToken = $"ProviderUserInvite {providerUserId} {user.Email} {nowMillis}";

        // Get the byte array of the plaintext
        var decryptedProviderInviteTokenByteArray = Encoding.UTF8.GetBytes(decryptedProviderInviteToken);

        // Base64 encode the byte array (this is passed to protector.protect(bytes))
        var base64EncodedProviderInvToken = WebEncoders.Base64UrlEncode(decryptedProviderInviteTokenByteArray);

        var mockDataProtector = Substitute.For<IDataProtector>();

        // Given any byte array, just return the decryptedProviderInviteTokenByteArray (sidestepping any actual encryption)
        mockDataProtector.Unprotect(Arg.Any<byte[]>()).Returns(decryptedProviderInviteTokenByteArray);

        sutProvider.GetDependency<IDataProtectionProvider>()
            .CreateProtector("ProviderServiceDataProtector")
            .Returns(mockDataProtector);

        sutProvider.GetDependency<IGlobalSettings>()
            .ProviderInviteExpirationHours.Returns(120); // 5 days

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Using sutProvider in the parameters of the function means that the constructor has already run for the
        // command so we have to recreate it in order for our mock overrides to be used.
        sutProvider.Create();

        // Act
        var result = await sutProvider.Sut.RegisterUserViaProviderInviteToken(user, registerFinishData, base64EncodedProviderInvToken, providerUserId);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(Arg.Is<User>(u => u.Name == user.Name && u.EmailVerified == true && u.ApiKey != null), registerFinishData);

        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendWelcomeEmailAsync(user);

        // The reverse Premium trial outcome is decided once, for this registration path.
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>().Received(1).Assign(user, RegistrationPath.ProviderInvite);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaProviderInviteToken_InvalidToken_ThrowsBadRequestException(SutProvider<RegisterUserCommand> sutProvider,
        User user, RegisterFinishData registerFinishData, Guid providerUserId)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        // Start with plaintext
        var nowMillis = CoreHelpers.ToEpocMilliseconds(DateTime.UtcNow);
        var decryptedProviderInviteToken = $"ProviderUserInvite {providerUserId} {user.Email} {nowMillis}";

        // Get the byte array of the plaintext
        var decryptedProviderInviteTokenByteArray = Encoding.UTF8.GetBytes(decryptedProviderInviteToken);

        // Base64 encode the byte array (this is passed to protector.protect(bytes))
        var base64EncodedProviderInvToken = WebEncoders.Base64UrlEncode(decryptedProviderInviteTokenByteArray);

        var mockDataProtector = Substitute.For<IDataProtector>();

        // Given any byte array, just return the decryptedProviderInviteTokenByteArray (sidestepping any actual encryption)
        mockDataProtector.Unprotect(Arg.Any<byte[]>()).Returns(decryptedProviderInviteTokenByteArray);

        sutProvider.GetDependency<IDataProtectionProvider>()
            .CreateProtector("ProviderServiceDataProtector")
            .Returns(mockDataProtector);

        sutProvider.GetDependency<IGlobalSettings>()
            .ProviderInviteExpirationHours.Returns(120); // 5 days

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        // Using sutProvider in the parameters of the function means that the constructor has already run for the
        // command so we have to recreate it in order for our mock overrides to be used.
        sutProvider.Create();

        // Act & Assert
        var result = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaProviderInviteToken(user, registerFinishData, base64EncodedProviderInvToken, Guid.NewGuid()));
        Assert.Equal("Invalid provider invite token.", result.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaProviderInviteToken_TokenExpiredForProviderLifetime_ThrowsBadRequestException(SutProvider<RegisterUserCommand> sutProvider,
        User user, RegisterFinishData registerFinishData, Guid providerUserId)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        // Token is 2 hours old: past the provider lifetime, but within the organization invite lifetime
        var createdMillis = CoreHelpers.ToEpocMilliseconds(DateTime.UtcNow.AddHours(-2));
        var decryptedProviderInviteToken = $"ProviderUserInvite {providerUserId} {user.Email} {createdMillis}";
        var decryptedProviderInviteTokenByteArray = Encoding.UTF8.GetBytes(decryptedProviderInviteToken);
        var base64EncodedProviderInvToken = WebEncoders.Base64UrlEncode(decryptedProviderInviteTokenByteArray);

        var mockDataProtector = Substitute.For<IDataProtector>();
        mockDataProtector.Unprotect(Arg.Any<byte[]>()).Returns(decryptedProviderInviteTokenByteArray);

        sutProvider.GetDependency<IDataProtectionProvider>()
            .CreateProtector("ProviderServiceDataProtector")
            .Returns(mockDataProtector);

        sutProvider.GetDependency<IGlobalSettings>().ProviderInviteExpirationHours.Returns(1);
        sutProvider.GetDependency<IGlobalSettings>().OrganizationInviteExpirationHours.Returns(168);

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.Create();

        // Act & Assert
        var result = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaProviderInviteToken(user, registerFinishData, base64EncodedProviderInvToken, providerUserId));
        Assert.Equal("Invalid provider invite token.", result.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaProviderInviteToken_DisabledOpenRegistration_ThrowsBadRequestException(SutProvider<RegisterUserCommand> sutProvider,
        User user, RegisterFinishData registerFinishData, Guid providerUserId)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        // Start with plaintext
        var nowMillis = CoreHelpers.ToEpocMilliseconds(DateTime.UtcNow);
        var decryptedProviderInviteToken = $"ProviderUserInvite {providerUserId} {user.Email} {nowMillis}";

        // Get the byte array of the plaintext
        var decryptedProviderInviteTokenByteArray = Encoding.UTF8.GetBytes(decryptedProviderInviteToken);

        // Base64 encode the byte array (this is passed to protector.protect(bytes))
        var base64EncodedProviderInvToken = WebEncoders.Base64UrlEncode(decryptedProviderInviteTokenByteArray);

        var mockDataProtector = Substitute.For<IDataProtector>();

        // Given any byte array, just return the decryptedProviderInviteTokenByteArray (sidestepping any actual encryption)
        mockDataProtector.Unprotect(Arg.Any<byte[]>()).Returns(decryptedProviderInviteTokenByteArray);

        sutProvider.GetDependency<IDataProtectionProvider>()
            .CreateProtector("ProviderServiceDataProtector")
            .Returns(mockDataProtector);

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        sutProvider.GetDependency<IGlobalSettings>()
            .DisableUserRegistration = true;

        // Using sutProvider in the parameters of the function means that the constructor has already run for the
        // command so we have to recreate it in order for our mock overrides to be used.
        sutProvider.Create();

        // Act & Assert
        var result = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaProviderInviteToken(user, registerFinishData, base64EncodedProviderInvToken, providerUserId));
        Assert.Equal("Open registration has been disabled by the system administrator.", result.Message);
    }

    // -----------------------------------------------------------------------------------------------
    // RegisterUserViaSalesAssistedToken tests
    // -----------------------------------------------------------------------------------------------

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaSalesAssistedToken_Succeeds(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string salesAssistedToken, string name)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        var tokenable = new SalesAssistedRegistrationTokenable
        {
            Email = user.Email,
            Name = name,
            ExpirationDate = DateTime.UtcNow.AddDays(1)
        };

        sutProvider.GetDependency<IDataProtectorTokenFactory<SalesAssistedRegistrationTokenable>>()
            .TryUnprotect(salesAssistedToken, out Arg.Any<SalesAssistedRegistrationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = tokenable;
                return true;
            });

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaSalesAssistedToken(user, registerFinishData, salesAssistedToken);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(Arg.Is<User>(u => u.Name == name && u.EmailVerified && u.ApiKey != null), registerFinishData);

        // The reverse Premium trial outcome is decided once, for this registration path.
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>().Received(1).Assign(user, RegistrationPath.SalesAssisted);
    }

    // Keystone regression test: this path MUST bypass the open-registration check. When
    // DisableUserRegistration=true, ValidateOpenRegistrationAllowed() will throw
    // unconditionally. A passing result here is the executable proof that the call is absent.
    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaSalesAssistedToken_WithDisabledUserRegistration_Succeeds(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string salesAssistedToken, string name)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IGlobalSettings>()
            .DisableUserRegistration = true;

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        var tokenable = new SalesAssistedRegistrationTokenable
        {
            Email = user.Email,
            Name = name,
            ExpirationDate = DateTime.UtcNow.AddDays(1)
        };

        sutProvider.GetDependency<IDataProtectorTokenFactory<SalesAssistedRegistrationTokenable>>()
            .TryUnprotect(salesAssistedToken, out Arg.Any<SalesAssistedRegistrationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = tokenable;
                return true;
            });

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUserViaSalesAssistedToken(user, registerFinishData, salesAssistedToken);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(Arg.Is<User>(u => u.EmailVerified && u.ApiKey != null), registerFinishData);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaSalesAssistedToken_EmailMismatch_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string salesAssistedToken, string name)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        var tokenable = new SalesAssistedRegistrationTokenable
        {
            Email = "different@example.com",
            Name = name,
            ExpirationDate = DateTime.UtcNow.AddDays(1)
        };

        sutProvider.GetDependency<IDataProtectorTokenFactory<SalesAssistedRegistrationTokenable>>()
            .TryUnprotect(salesAssistedToken, out Arg.Any<SalesAssistedRegistrationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = tokenable;
                return true;
            });

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaSalesAssistedToken(user, registerFinishData, salesAssistedToken));
        Assert.Equal("Invalid token.", exception.Message);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .DidNotReceive()
            .CreateAsync(Arg.Any<User>(), Arg.Any<RegisterFinishData>());
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaSalesAssistedToken_ExpiredToken_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string salesAssistedToken, string name)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        var tokenable = new SalesAssistedRegistrationTokenable
        {
            Email = user.Email,
            Name = name,
            ExpirationDate = DateTime.UtcNow.AddDays(-1)
        };

        sutProvider.GetDependency<IDataProtectorTokenFactory<SalesAssistedRegistrationTokenable>>()
            .TryUnprotect(salesAssistedToken, out Arg.Any<SalesAssistedRegistrationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = tokenable;
                return true;
            });

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaSalesAssistedToken(user, registerFinishData, salesAssistedToken));
        Assert.Equal("Expired token.", exception.Message);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .DidNotReceive()
            .CreateAsync(Arg.Any<User>(), Arg.Any<RegisterFinishData>());
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaSalesAssistedToken_MalformedToken_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string salesAssistedToken)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>())
            .Returns(false);

        // TryUnprotect fails (returns false) for a malformed/empty token.
        sutProvider.GetDependency<IDataProtectorTokenFactory<SalesAssistedRegistrationTokenable>>()
            .TryUnprotect(salesAssistedToken, out Arg.Any<SalesAssistedRegistrationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = null;
                return false;
            });

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaSalesAssistedToken(user, registerFinishData, salesAssistedToken));
        Assert.Equal("Invalid token.", exception.Message);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .DidNotReceive()
            .CreateAsync(Arg.Any<User>(), Arg.Any<RegisterFinishData>());
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaSalesAssistedToken_BlockedDomain_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string salesAssistedToken)
    {
        // Arrange
        user.Email = "user@blocked-domain.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("blocked-domain.com")
            .Returns(true);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaSalesAssistedToken(user, registerFinishData, salesAssistedToken));
        Assert.Equal("This email address is claimed by an organization using Bitwarden.", exception.Message);

        await sutProvider.GetDependency<ICreateUserCommand>()
            .DidNotReceive()
            .CreateAsync(Arg.Any<User>(), Arg.Any<RegisterFinishData>());
    }

    // -----------------------------------------------------------------------------------------------
    // Domain blocking tests (BlockClaimedDomainAccountCreation policy)
    // -----------------------------------------------------------------------------------------------

    [Theory]
    [BitAutoData]
    public async Task RegisterUser_BlockedDomain_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user)
    {
        // Arrange
        user.Email = "user@blocked-domain.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("blocked-domain.com")
            .Returns(true);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUser(user));
        Assert.Equal("This email address is claimed by an organization using Bitwarden.", exception.Message);

        // Verify user creation was never attempted
        await sutProvider.GetDependency<ICreateUserCommand>()
            .DidNotReceive()
            .CreateAsync(Arg.Any<User>());
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUser_AllowedDomain_Succeeds(
        SutProvider<RegisterUserCommand> sutProvider, User user)
    {
        // Arrange
        user.Email = "user@allowed-domain.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("allowed-domain.com")
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterUser(user);

        // Assert
        Assert.True(result.Succeeded);
        await sutProvider.GetDependency<IOrganizationDomainRepository>()
            .Received(1)
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("allowed-domain.com");
    }

    // SendWelcomeEmail tests
    // -----------------------------------------------------------------------------------------------
    [Theory]
    [BitAutoData(PlanType.FamiliesAnnually)]
    [BitAutoData(PlanType.FamiliesAnnually2019)]
    [BitAutoData(PlanType.FamiliesAnnually2025)]
    [BitAutoData(PlanType.Free)]
    public async Task SendWelcomeEmail_FamilyOrg_SendsFamilyWelcomeEmail(
        PlanType planType,
        User user,
        Organization organization,
        SutProvider<RegisterUserCommand> sutProvider)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        organization.PlanType = planType;
        organization.Name = "Family Org";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), organization.Id)
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user)
            .Returns(IdentityResult.Success);

        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.MjmlWelcomeEmailTemplates)
            .Returns(true);

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdAsync(Arg.Any<Guid>())
            .Returns((OrganizationUser)null);

        // Act
        await sutProvider.Sut.RegisterSSOAutoProvisionedUserAsync(user, organization);

        // Assert
        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendFreeOrgOrFamilyOrgUserWelcomeEmailAsync(user, organization.Name);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationToken_BlockedDomain_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, bool receiveMarketingMaterials)
    {
        // Arrange
        user.Email = "user@blocked-domain.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("blocked-domain.com")
            .Returns(true);

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials);
                return true;
            });

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaEmailVerificationToken(user, registerFinishData, emailVerificationToken));
        Assert.Equal("This email address is claimed by an organization using Bitwarden.", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaOrganizationSponsoredFreeFamilyPlanInviteToken_BlockedDomain_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string orgSponsoredFreeFamilyPlanInviteToken)
    {
        // Arrange
        user.Email = "user@blocked-domain.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("blocked-domain.com")
            .Returns(true);

        sutProvider.GetDependency<IValidateRedemptionTokenCommand>()
            .ValidateRedemptionTokenAsync(orgSponsoredFreeFamilyPlanInviteToken, user.Email)
            .Returns((true, new OrganizationSponsorship()));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaOrganizationSponsoredFreeFamilyPlanInviteToken(user, registerFinishData, orgSponsoredFreeFamilyPlanInviteToken));
        Assert.Equal("This email address is claimed by an organization using Bitwarden.", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaAcceptEmergencyAccessInviteToken_BlockedDomain_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        EmergencyAccessEntity emergencyAccess, string acceptEmergencyAccessInviteToken, Guid acceptEmergencyAccessId)
    {
        // Arrange
        user.Email = "user@blocked-domain.com";
        emergencyAccess.Email = user.Email;
        emergencyAccess.Id = acceptEmergencyAccessId;

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("blocked-domain.com")
            .Returns(true);

        sutProvider.GetDependency<IDataProtectorTokenFactory<EmergencyAccessInviteTokenable>>()
            .TryUnprotect(acceptEmergencyAccessInviteToken, out Arg.Any<EmergencyAccessInviteTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = new EmergencyAccessInviteTokenable(emergencyAccess, 10);
                return true;
            });

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaAcceptEmergencyAccessInviteToken(user, registerFinishData, acceptEmergencyAccessInviteToken, acceptEmergencyAccessId));
        Assert.Equal("This email address is claimed by an organization using Bitwarden.", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaProviderInviteToken_BlockedDomain_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData, Guid providerUserId)
    {
        // Arrange
        user.Email = "user@blocked-domain.com";

        // Start with plaintext
        var nowMillis = CoreHelpers.ToEpocMilliseconds(DateTime.UtcNow);
        var decryptedProviderInviteToken = $"ProviderUserInvite {providerUserId} {user.Email} {nowMillis}";

        // Get the byte array of the plaintext
        var decryptedProviderInviteTokenByteArray = Encoding.UTF8.GetBytes(decryptedProviderInviteToken);

        // Base64 encode the byte array (this is passed to protector.protect(bytes))
        var base64EncodedProviderInvToken = WebEncoders.Base64UrlEncode(decryptedProviderInviteTokenByteArray);

        var mockDataProtector = Substitute.For<IDataProtector>();

        // Given any byte array, just return the decryptedProviderInviteTokenByteArray (sidestepping any actual encryption)
        mockDataProtector.Unprotect(Arg.Any<byte[]>()).Returns(decryptedProviderInviteTokenByteArray);

        sutProvider.GetDependency<IDataProtectionProvider>()
            .CreateProtector("ProviderServiceDataProtector")
            .Returns(mockDataProtector);

        sutProvider.GetDependency<IGlobalSettings>()
            .ProviderInviteExpirationHours.Returns(120); // 5 days

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("blocked-domain.com")
            .Returns(true);

        // Using sutProvider in the parameters of the function means that the constructor has already run for the
        // command so we have to recreate it in order for our mock overrides to be used.
        sutProvider.Create();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaProviderInviteToken(user, registerFinishData, base64EncodedProviderInvToken, providerUserId));
        Assert.Equal("This email address is claimed by an organization using Bitwarden.", exception.Message);
    }

    // -----------------------------------------------------------------------------------------------
    // Invalid email format tests
    // -----------------------------------------------------------------------------------------------

    [Theory]
    [BitAutoData]
    public async Task RegisterUser_InvalidEmailFormat_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user)
    {
        // Arrange
        user.Email = "invalid-email-format";

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUser(user));
        Assert.Equal("Invalid email address format.", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task RegisterUserViaEmailVerificationToken_InvalidEmailFormat_ThrowsBadRequestException(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, bool receiveMarketingMaterials)
    {
        // Arrange
        user.Email = "invalid-email-format";

        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, receiveMarketingMaterials);
                return true;
            });

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterUserViaEmailVerificationToken(user, registerFinishData, emailVerificationToken));
        Assert.Equal("Invalid email address format.", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task SendWelcomeEmail_OrganizationNull_SendsIndividualWelcomeEmail(
        User user,
        OrganizationUser orgUser,
        string orgInviteToken,
        RegisterFinishData registerFinishData,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy,
        SutProvider<RegisterUserCommand> sutProvider)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        user.ReferenceData = null;
        orgUser.Email = user.Email;
        orgUser.Status = OrganizationUserStatusType.Invited;

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdAsync(orgUser.Id)
            .Returns(orgUser);

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(Arg.Any<Guid>(), PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(orgUser.OrganizationId)
            .Returns((Organization)null);

        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.MjmlWelcomeEmailTemplates)
            .Returns(true);

        var orgInviteTokenable = new OrgUserInviteTokenable(orgUser);

        sutProvider.GetDependency<IDataProtectorTokenFactory<OrgUserInviteTokenable>>()
            .TryUnprotect(orgInviteToken, out Arg.Any<OrgUserInviteTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = orgInviteTokenable;
                return true;
            });

        // Act
        var result = await sutProvider.Sut.RegisterUserViaOrganizationInviteToken(user, registerFinishData, orgInviteToken, orgUser.Id);

        // Assert
        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendIndividualUserWelcomeEmailAsync(user);
    }

    [Theory]
    [BitAutoData]
    public async Task SendWelcomeEmail_OrganizationDisplayNameNull_SendsIndividualWelcomeEmail(
        User user,
        SutProvider<RegisterUserCommand> sutProvider)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        Organization organization = new Organization
        {
            Name = null
        };

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user)
            .Returns(IdentityResult.Success);

        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.MjmlWelcomeEmailTemplates)
            .Returns(true);

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdAsync(Arg.Any<Guid>())
            .Returns((OrganizationUser)null);

        // Act
        await sutProvider.Sut.RegisterSSOAutoProvisionedUserAsync(user, organization);

        // Assert
        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendIndividualUserWelcomeEmailAsync(user);
    }

    [Theory]
    [BitAutoData]
    public async Task GetOrganizationWelcomeEmailDetailsAsync_HappyPath_ReturnsOrganizationWelcomeEmailDetails(
        Organization organization,
        User user,
        OrganizationUser orgUser,
        RegisterFinishData registerFinishData,
        string orgInviteToken,
        [Policy(PolicyType.TwoFactorAuthentication, false)] PolicyStatus policy,
        SutProvider<RegisterUserCommand> sutProvider)
    {
        // Arrange
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        user.ReferenceData = null;
        orgUser.Email = user.Email;
        orgUser.Status = OrganizationUserStatusType.Invited;
        organization.PlanType = PlanType.EnterpriseAnnually;

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(Arg.Any<string>(), Arg.Any<Guid?>())
            .Returns(false);

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdAsync(orgUser.Id)
            .Returns(orgUser);

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(Arg.Any<Guid>(), PolicyType.TwoFactorAuthentication)
            .Returns(policy);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(orgUser.OrganizationId)
            .Returns(organization);

        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.MjmlWelcomeEmailTemplates)
            .Returns(true);

        var orgInviteTokenable = new OrgUserInviteTokenable(orgUser);

        sutProvider.GetDependency<IDataProtectorTokenFactory<OrgUserInviteTokenable>>()
            .TryUnprotect(orgInviteToken, out Arg.Any<OrgUserInviteTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = orgInviteTokenable;
                return true;
            });

        // Act
        var result = await sutProvider.Sut.RegisterUserViaOrganizationInviteToken(user, registerFinishData, orgInviteToken, orgUser.Id);

        // Assert
        Assert.True(result.Succeeded);

        await sutProvider.GetDependency<IOrganizationRepository>()
            .Received(1)
            .GetByIdAsync(orgUser.OrganizationId);

        await sutProvider.GetDependency<IMailService>()
            .Received(1)
            .SendOrganizationUserWelcomeEmailAsync(user, organization.DisplayName());
    }

    [Theory, BitAutoData]
    public async Task RegisterSSOAutoProvisionedUserAsync_WithBlockedDomain_ThrowsException(
        User user,
        Organization organization,
        SutProvider<RegisterUserCommand> sutProvider)
    {
        // Arrange
        user.Email = "user@blocked-domain.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("blocked-domain.com", organization.Id)
            .Returns(true);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.RegisterSSOAutoProvisionedUserAsync(user, organization));
        Assert.Equal("This email address is claimed by an organization using Bitwarden.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task RegisterSSOAutoProvisionedUserAsync_WithOwnClaimedDomain_Succeeds(
        User user,
        Organization organization,
        SutProvider<RegisterUserCommand> sutProvider)
    {
        // Arrange
        user.Email = "user@company-domain.com";

        // Domain is claimed by THIS organization, so it should be allowed
        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("company-domain.com", organization.Id)
            .Returns(false); // Not blocked because organization.Id is excluded

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterSSOAutoProvisionedUserAsync(user, organization);

        // Assert
        Assert.True(result.Succeeded);
        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(user);
    }

    [Theory, BitAutoData]
    public async Task RegisterSSOAutoProvisionedUserAsync_WithNonClaimedDomain_Succeeds(
        User user,
        Organization organization,
        SutProvider<RegisterUserCommand> sutProvider)
    {
        // Arrange
        user.Email = "user@unclaimed-domain.com";

        sutProvider.GetDependency<IOrganizationDomainRepository>()
            .HasVerifiedDomainWithBlockClaimedDomainPolicyAsync("unclaimed-domain.com", organization.Id)
            .Returns(false); // Domain is not claimed by any org

        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.RegisterSSOAutoProvisionedUserAsync(user, organization);

        // Assert
        Assert.True(result.Succeeded);
        await sutProvider.GetDependency<ICreateUserCommand>()
            .Received(1)
            .CreateAsync(user);
    }

    [Theory]
    [BitAutoData(RegistrationSource.Standard)]
    [BitAutoData(RegistrationSource.PremiumIntent)]
    [BitAutoData(RegistrationSource.PaidPlanTrial)]
    public async Task RegisterUserViaEmailVerificationToken_PassesTokenRegistrationSourceToEnrollmentBeforeCreatingUser(
        RegistrationSource registrationSource, SutProvider<RegisterUserCommand> sutProvider, User user,
        RegisterFinishData registerFinishData, string emailVerificationToken)
    {
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(
                    user.Email, user.Name, emailSent: true, registrationSource: registrationSource);
                return true;
            });
        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        await sutProvider.Sut.RegisterUserViaEmailVerificationToken(user, registerFinishData, emailVerificationToken);

        // The outcome must be on the user before it is saved, so one write stores it.
        Received.InOrder(() =>
        {
            sutProvider.GetDependency<IReversePremiumTrialEnrollment>()
                .Assign(user, RegistrationPath.EmailVerification, registrationSource);
            sutProvider.GetDependency<ICreateUserCommand>().CreateAsync(user, registerFinishData);
        });
    }

    [Theory, BitAutoData]
    public async Task RegisterUserViaEmailVerificationToken_TokenWithoutRegistrationSource_PassesNullToEnrollment(
        SutProvider<RegisterUserCommand> sutProvider, User user, RegisterFinishData registerFinishData,
        string emailVerificationToken)
    {
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                // The shape of a token minted before the source was recorded.
                var tokenable = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, emailSent: true);
                tokenable.RegistrationSource = null;
                callInfo[1] = tokenable;
                return true;
            });
        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(IdentityResult.Success);

        await sutProvider.Sut.RegisterUserViaEmailVerificationToken(user, registerFinishData, emailVerificationToken);

        // Null must reach the enrollment service as null. Defaulting it to Standard would enroll the account.
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>()
            .Received(1).Assign(user, RegistrationPath.EmailVerification, null);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task RegisterUserViaEmailVerificationToken_RecordsEnrollmentOnlyWhenUserIsCreated(
        bool created, SutProvider<RegisterUserCommand> sutProvider, User user,
        RegisterFinishData registerFinishData, string emailVerificationToken)
    {
        user.Email = $"test+{Guid.NewGuid()}@example.com";
        sutProvider.GetDependency<IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable>>()
            .TryUnprotect(emailVerificationToken, out Arg.Any<RegistrationEmailVerificationTokenable>())
            .Returns(callInfo =>
            {
                callInfo[1] = RegistrationEmailVerificationTokenTestHelper.Create(user.Email, user.Name, emailSent: true);
                return true;
            });
        var assignment = new ReversePremiumTrialAssignment(
            ReversePremiumTrialGroup.Trial, "eligible", RegistrationPath.EmailVerification);
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>()
            .Assign(user, RegistrationPath.EmailVerification, RegistrationSource.Standard)
            .Returns(assignment);
        // Creation can fail after the outcome is assigned, for example on password validation.
        sutProvider.GetDependency<ICreateUserCommand>()
            .CreateAsync(user, registerFinishData)
            .Returns(created ? IdentityResult.Success : IdentityResult.Failed());

        await sutProvider.Sut.RegisterUserViaEmailVerificationToken(user, registerFinishData, emailVerificationToken);

        // A signup that fails must not be counted as an enrollment.
        sutProvider.GetDependency<IReversePremiumTrialEnrollment>()
            .Received(created ? 1 : 0).RecordEnrollment(assignment);
    }
}
