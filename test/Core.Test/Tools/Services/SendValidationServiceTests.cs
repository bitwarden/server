using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.Billing.Premium.Queries;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Pricing.Premium;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Core.Tools.Entities;
using Bit.Core.Tools.Enums;
using Bit.Core.Tools.Models.Data;
using Bit.Core.Tools.Repositories;
using Bit.Core.Tools.Services;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Tools.Services;

[SutProviderCustomize]
public class SendValidationServiceTests
{
    [Theory, BitAutoData]
    public async Task StorageRemainingForSendAsync_OrgGrantedPremiumUser_UsesPricingService(
        SutProvider<SendValidationService> sutProvider,
        Send send,
        User user)
    {
        // Arrange
        send.UserId = user.Id;
        send.OrganizationId = null;
        send.Type = SendType.File;
        user.Premium = false;
        user.Storage = 1024L * 1024L * 1024L; // 1 GB used

        sutProvider.GetDependency<Bit.Core.Settings.GlobalSettings>().SelfHosted = false;
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        sutProvider.GetDependency<IHasPremiumAccessQuery>().HasPremiumAccessAsync(user.Id).Returns(true);

        var premiumPlan = new Plan
        {
            Storage = new Purchasable { Provided = 5 }
        };
        sutProvider.GetDependency<IPricingClient>().GetAvailablePremiumPlan().Returns(premiumPlan);

        // Act
        var result = await sutProvider.Sut.StorageRemainingForSendAsync(send);

        // Assert
        await sutProvider.GetDependency<IPricingClient>().Received(1).GetAvailablePremiumPlan();
        Assert.True(result > 0);
    }

    [Theory, BitAutoData]
    public async Task StorageRemainingForSendAsync_IndividualPremium_DoesNotCallPricingService(
        SutProvider<SendValidationService> sutProvider,
        Send send,
        User user)
    {
        // Arrange
        send.UserId = user.Id;
        send.OrganizationId = null;
        send.Type = SendType.File;
        user.Premium = true;
        user.MaxStorageGb = 10;

        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        sutProvider.GetDependency<IHasPremiumAccessQuery>().HasPremiumAccessAsync(user.Id).Returns(true);

        // Act
        var result = await sutProvider.Sut.StorageRemainingForSendAsync(send);

        // Assert - should NOT call pricing service for individual premium users
        await sutProvider.GetDependency<IPricingClient>().DidNotReceive().GetAvailablePremiumPlan();
    }

    [Theory, BitAutoData]
    public async Task StorageRemainingForSendAsync_EmailNotVerified_ReturnsStorage(
        SutProvider<SendValidationService> sutProvider,
        Send send,
        User user)
    {
        // Arrange
        send.UserId = user.Id;
        send.OrganizationId = null;
        send.Type = SendType.File;
        user.Premium = true;
        user.MaxStorageGb = 10;
        user.Storage = 0;
        user.EmailVerified = false;

        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        sutProvider.GetDependency<IHasPremiumAccessQuery>().HasPremiumAccessAsync(user.Id).Returns(true);

        // Act
        var result = await sutProvider.Sut.StorageRemainingForSendAsync(send);

        // Assert
        Assert.True(result > 0);
    }

    [Theory, BitAutoData]
    public async Task StorageRemainingForSendAsync_SelfHosted_DoesNotCallPricingService(
        SutProvider<SendValidationService> sutProvider,
        Send send,
        User user)
    {
        // Arrange
        send.UserId = user.Id;
        send.OrganizationId = null;
        send.Type = SendType.File;
        user.Premium = false;

        sutProvider.GetDependency<Bit.Core.Settings.GlobalSettings>().SelfHosted = true;
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        sutProvider.GetDependency<IHasPremiumAccessQuery>().HasPremiumAccessAsync(user.Id).Returns(true);

        // Act
        var result = await sutProvider.Sut.StorageRemainingForSendAsync(send);

        // Assert - should NOT call pricing service for self-hosted
        await sutProvider.GetDependency<IPricingClient>().DidNotReceive().GetAvailablePremiumPlan();
    }

    [Theory, BitAutoData]
    public async Task StorageRemainingForSendAsync_OrgSend_DoesNotCallPricingService(
        SutProvider<SendValidationService> sutProvider,
        Send send,
        Organization org)
    {
        // Arrange
        send.UserId = null;
        send.OrganizationId = org.Id;
        send.Type = SendType.File;
        org.MaxStorageGb = 100;

        sutProvider.GetDependency<IOrganizationRepository>().GetByIdAsync(org.Id).Returns(org);

        // Act
        var result = await sutProvider.Sut.StorageRemainingForSendAsync(send);

        // Assert - should NOT call pricing service for org sends
        await sutProvider.GetDependency<IPricingClient>().DidNotReceive().GetAvailablePremiumPlan();
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_WhenDisableSendPolicyEnforced_CannotCreateSend(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<DisableSendPolicyRequirement>(userId)
            .Returns(new DisableSendPolicyRequirement { DisableSend = true });

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Contains("you are only able to delete an existing Send", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_WhenSendOptionsPolicyProhibitsHidingEmail_CannotHideEmail(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        send.HideEmail = true;

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<DisableSendPolicyRequirement>(userId)
            .Returns(new DisableSendPolicyRequirement { DisableSend = false });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendOptionsPolicyRequirement>(userId)
            .Returns(new SendOptionsPolicyRequirement { DisableHideEmail = true });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement());

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Contains("you are not allowed to hide your email address", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_WhenSendOptionsPolicyProhibitsHidingEmail_CanShowEmail(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        send.HideEmail = false;

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<DisableSendPolicyRequirement>(userId)
            .Returns(new DisableSendPolicyRequirement { DisableSend = false });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendOptionsPolicyRequirement>(userId)
            .Returns(new SendOptionsPolicyRequirement { DisableHideEmail = true });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { WhoCanAccess = SendWhoCanAccessType.Any });

        // No exception implies success
        await sutProvider.Sut.ValidateUserCanSaveAsync(userId, send);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_WhenPoliciesDoNotApply_Success(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        send.HideEmail = true;

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<DisableSendPolicyRequirement>(userId)
            .Returns(new DisableSendPolicyRequirement { DisableSend = false });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendOptionsPolicyRequirement>(userId)
            .Returns(new SendOptionsPolicyRequirement { DisableHideEmail = false });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { WhoCanAccess = SendWhoCanAccessType.Any });

        // No exception implies success
        await sutProvider.Sut.ValidateUserCanSaveAsync(userId, send);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_WhenPasswordAuthRequiredByPolicy(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId
    )
    {
        send.AuthType = AuthType.None;
        send.Password = null;
        send.Emails = null;

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<DisableSendPolicyRequirement>(userId)
            .Returns(new DisableSendPolicyRequirement { DisableSend = false });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendOptionsPolicyRequirement>(userId)
            .Returns(new SendOptionsPolicyRequirement { DisableHideEmail = false });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { DisableSend = false, DisableHideEmail = false, WhoCanAccess = SendWhoCanAccessType.PasswordProtected });

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Due to an Enterprise policy your Sends must be protected by password", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_WhenEmailAuthRequiredByPolicy(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId
    )
    {
        send.AuthType = AuthType.Password;
        send.Password = "testpassword";
        send.Emails = null;

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<DisableSendPolicyRequirement>(userId)
            .Returns(new DisableSendPolicyRequirement { DisableSend = false });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendOptionsPolicyRequirement>(userId)
            .Returns(new SendOptionsPolicyRequirement { DisableHideEmail = false });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { DisableSend = false, DisableHideEmail = false, WhoCanAccess = SendWhoCanAccessType.SpecificPeople });

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Due to an Enterprise policy your Sends must be protected by email verification", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_WhenEmailAuthAndDomainsRequiredByPolicy(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId
    )
    {
        send.AuthType = AuthType.Email;
        send.Password = null;
        send.Emails = "badguy@fake-bitwarden.com";

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<DisableSendPolicyRequirement>(userId)
            .Returns(new DisableSendPolicyRequirement { DisableSend = false });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendOptionsPolicyRequirement>(userId)
            .Returns(new SendOptionsPolicyRequirement { DisableHideEmail = false });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { DisableSend = false, DisableHideEmail = false, WhoCanAccess = SendWhoCanAccessType.SpecificPeople, AllowedDomains = "bitwarden.com" });

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Due to an Enterprise policy your Sends must be protected by email verification and access granted only to the following domain(s): bitwarden.com", exception.Message);
    }

    [Theory]
    [BitAutoData(SendType.Text, SendType.File, "File")]
    [BitAutoData(SendType.File, SendType.Text, "Text")]
    public async Task ValidateUserCanSaveAsync_WhenSendTypeNotAllowedByPolicy_Throws(
        SendType sendType, SendType allowedSendType, string allowedSendTypeName,
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        send.Type = sendType;
        send.HideEmail = false;
        StubPolicies(sutProvider, userId);
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { AllowedSendTypes = [allowedSendType] });

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal($"Due to an Enterprise policy your Sends must be of the following types: {allowedSendTypeName}", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_WhenSendTypeNotAllowedByPolicy_ListsItemType(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        send.Type = SendType.Text;
        send.HideEmail = false;
        StubPolicies(sutProvider, userId);
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { AllowedSendTypes = [SendType.File, SendType.Item] });

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Due to an Enterprise policy your Sends must be of the following types: File, Item", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_WhenSendTypeAllowedByPolicy_Success(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        send.Type = SendType.Text;
        send.HideEmail = false;
        StubPolicies(sutProvider, userId);
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { AllowedSendTypes = [SendType.Text, SendType.File] });

        // No exception implies success
        await sutProvider.Sut.ValidateUserCanSaveAsync(userId, send);
    }

    [Theory]
    [BitAutoData(SendType.Text)]
    [BitAutoData(SendType.File)]
    public async Task ValidateUserCanSaveAsync_WhenNoSendTypeAllowedByPolicy_ThrowsSendDisabled(
        SendType sendType, SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        send.Type = sendType;
        send.HideEmail = false;
        StubPolicies(sutProvider, userId);
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { DisableSend = true, AllowedSendTypes = [] });

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Due to an Enterprise policy, you are only able to delete an existing Send.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_EmailsExceedsMaxLength_ThrowsBadRequest(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        send.Emails = new string('a', 2501);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Contains("2,500 characters", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_EmailsStartsWithProtectedPrefix_ThrowsBadRequest(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        send.Emails = Constants.DatabaseFieldProtectedPrefix + "anything";

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Contains("invalid character sequence", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_OversizeEmails_AndUserIdIsNull_StillThrows(
        SutProvider<SendValidationService> sutProvider, Send send)
    {
        // Proves the Emails guards run above the `!userId.HasValue` early return.
        send.Emails = new string('a', 2501);

        await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.ValidateUserCanSaveAsync(null, send));
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_SendDeletionDateExceedsDeletionHours_ThrowsBadRequest(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<DisableSendPolicyRequirement>(userId)
            .Returns(new DisableSendPolicyRequirement { DisableSend = false });

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendOptionsPolicyRequirement>(userId)
            .Returns(new SendOptionsPolicyRequirement { DisableHideEmail = false });

        var cases = new Dictionary<int, string>(){
            { 1, "1 hour" },
            { 24, "1 day" },
            { 48, "2 days" },
            { 72, "3 days" },
            { 168, "7 days" },
            { 336, "14 days" },
            { 720, "30 days" }
        };
        foreach (var kvp in cases)
        {
            sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
                .Returns(new SendControlsPolicyRequirement { DisableSend = false, DisableHideEmail = false, DeletionHours = kvp.Key });
            send.DeletionDate = send.CreationDate.AddHours(kvp.Key + 5);
            var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
            Assert.Equal($"Due to an Enterprise policy your Sends must have deletion dates no more than {kvp.Value} from their creation dates", exception.Message);
        }

    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_ItemNotOwned_Throws(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId, CipherDetails cipherDetails)
    {
        cipherDetails.UserId = Guid.NewGuid();
        cipherDetails.OrganizationId = null;
        SetItemMetadata(send, cipherDetails.Id);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherDetails.Id, userId).Returns(cipherDetails);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Item not found.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_ItemNotFound_Throws(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId, Guid itemId)
    {
        SetItemMetadata(send, itemId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(itemId, userId).Returns((CipherDetails?)null);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Item not found.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_ItemWithoutUser_Throws(
        SutProvider<SendValidationService> sutProvider, Send send, Guid itemId)
    {
        SetItemMetadata(send, itemId);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(null, send));
        Assert.Equal("Item not found.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_ItemOwned_Success(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId, CipherDetails cipherDetails)
    {
        cipherDetails.UserId = userId;
        cipherDetails.OrganizationId = null;
        cipherDetails.ArchivedDate = null;
        cipherDetails.DeletedDate = null;
        cipherDetails.Type = Core.Vault.Enums.CipherType.Login;
        SetItemMetadata(send, cipherDetails.Id);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherDetails.Id, userId).Returns(cipherDetails);
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<DisableSendPolicyRequirement>(userId)
            .Returns(new DisableSendPolicyRequirement());
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendOptionsPolicyRequirement>(userId)
            .Returns(new SendOptionsPolicyRequirement());
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { WhoCanAccess = SendWhoCanAccessType.Any });

        // No exception implies success
        await sutProvider.Sut.ValidateUserCanSaveAsync(userId, send);

        Assert.Equal(cipherDetails.Id, send.CipherId);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_ItemIdUnchanged_KeepsStoredCipherId(
        SutProvider<SendValidationService> sutProvider, Send send, Send stored, Guid userId, Guid itemId)
    {
        SetItemMetadata(send, itemId);
        SetItemMetadata(stored, itemId);
        stored.CipherId = itemId;
        send.CipherId = itemId;
        sutProvider.GetDependency<ISendRepository>().GetByIdAsync(send.Id).Returns(stored);
        StubPolicies(sutProvider, userId);

        await sutProvider.Sut.ValidateUserCanSaveAsync(userId, send);

        Assert.Equal(itemId, send.CipherId);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_ItemIdUnchanged_StoredCipherIdNull_HealsCipherId(
        SutProvider<SendValidationService> sutProvider, Send send, Send stored, Guid userId, Guid itemId)
    {
        SetItemMetadata(send, itemId);
        SetItemMetadata(stored, itemId);
        stored.CipherId = null;
        send.CipherId = null;
        sutProvider.GetDependency<ISendRepository>().GetByIdAsync(send.Id).Returns(stored);
        StubPolicies(sutProvider, userId);

        await sutProvider.Sut.ValidateUserCanSaveAsync(userId, send);

        Assert.Equal(itemId, send.CipherId);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_NonItemSend_ClearsCipherId(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId)
    {
        send.Type = SendType.Text;
        send.CipherId = Guid.NewGuid();
        StubPolicies(sutProvider, userId);

        await sutProvider.Sut.ValidateUserCanSaveAsync(userId, send);

        Assert.Null(send.CipherId);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_ItemIdUnchanged_SkipsOwnershipCheck(
        SutProvider<SendValidationService> sutProvider, Send send, Send stored, Guid userId, Guid itemId)
    {
        // E.g. removing auth from a Send whose item was later deleted must still succeed.
        SetItemMetadata(send, itemId);
        SetItemMetadata(stored, itemId);
        sutProvider.GetDependency<ISendRepository>().GetByIdAsync(send.Id).Returns(stored);
        StubPolicies(sutProvider, userId);

        await sutProvider.Sut.ValidateUserCanSaveAsync(userId, send);

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().GetByIdAsync(default);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_ItemIdChanged_NotOwned_Throws(
        SutProvider<SendValidationService> sutProvider, Send send, Send stored, Guid userId, CipherDetails cipherDetails)
    {
        cipherDetails.UserId = Guid.NewGuid();
        cipherDetails.OrganizationId = null;
        SetItemMetadata(send, cipherDetails.Id);
        SetItemMetadata(stored, Guid.NewGuid());
        sutProvider.GetDependency<ISendRepository>().GetByIdAsync(send.Id).Returns(stored);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherDetails.Id, userId).Returns(cipherDetails);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Item not found.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_OrganizationItemWithEditAndViewPasswordPermissions_Success(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId, CipherDetails cipherDetails)
    {
        var orgId = Guid.NewGuid();
        cipherDetails.UserId = null;
        cipherDetails.OrganizationId = orgId;
        cipherDetails.ArchivedDate = null;
        cipherDetails.DeletedDate = null;
        cipherDetails.Type = Core.Vault.Enums.CipherType.Login;
        cipherDetails.Edit = true;
        cipherDetails.ViewPassword = true;
        SetItemMetadata(send, cipherDetails.Id);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherDetails.Id, userId).Returns(cipherDetails);
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<DisableSendPolicyRequirement>(userId)
            .Returns(new DisableSendPolicyRequirement());
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendOptionsPolicyRequirement>(userId)
            .Returns(new SendOptionsPolicyRequirement());
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { WhoCanAccess = SendWhoCanAccessType.Any });

        // No exception implies success
        await sutProvider.Sut.ValidateUserCanSaveAsync(userId, send);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_OrganizationItemWithoutEditPermission_Throws(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId, CipherDetails cipherDetails)
    {
        var orgId = Guid.NewGuid();
        cipherDetails.UserId = null;
        cipherDetails.OrganizationId = orgId;
        cipherDetails.ArchivedDate = null;
        cipherDetails.DeletedDate = null;
        cipherDetails.Type = Core.Vault.Enums.CipherType.Login;
        cipherDetails.Edit = false;
        cipherDetails.ViewPassword = true;
        SetItemMetadata(send, cipherDetails.Id);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherDetails.Id, userId).Returns(cipherDetails);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Item not found.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_OrganizationItemWithoutViewPasswordPermission_Throws(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId, CipherDetails cipherDetails)
    {
        var orgId = Guid.NewGuid();
        cipherDetails.UserId = null;
        cipherDetails.OrganizationId = orgId;
        cipherDetails.ArchivedDate = null;
        cipherDetails.DeletedDate = null;
        cipherDetails.Type = Core.Vault.Enums.CipherType.Login;
        cipherDetails.Edit = true;
        cipherDetails.ViewPassword = false;
        SetItemMetadata(send, cipherDetails.Id);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherDetails.Id, userId).Returns(cipherDetails);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Item not found.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_ArchivedItem_Throws(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId, CipherDetails cipherDetails)
    {
        cipherDetails.UserId = userId;
        cipherDetails.ArchivedDate = DateTime.Now;
        SetItemMetadata(send, cipherDetails.Id);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherDetails.Id, userId).Returns(cipherDetails);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Item not found.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_DeletedItem_Throws(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId, CipherDetails cipherDetails)
    {
        cipherDetails.UserId = userId;
        cipherDetails.DeletedDate = DateTime.Now;
        SetItemMetadata(send, cipherDetails.Id);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherDetails.Id, userId).Returns(cipherDetails);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Item not found.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task ValidateUserCanSaveAsync_SSHKeyItem_Throws(
        SutProvider<SendValidationService> sutProvider, Send send, Guid userId, CipherDetails cipherDetails)
    {
        cipherDetails.UserId = userId;
        cipherDetails.Type = Core.Vault.Enums.CipherType.SSHKey;
        SetItemMetadata(send, cipherDetails.Id);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherDetails.Id, userId).Returns(cipherDetails);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateUserCanSaveAsync(userId, send));
        Assert.Equal("Item not found.", exception.Message);
    }

    private static void StubPolicies(SutProvider<SendValidationService> sutProvider, Guid userId)
    {
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<DisableSendPolicyRequirement>(userId)
            .Returns(new DisableSendPolicyRequirement());
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendOptionsPolicyRequirement>(userId)
            .Returns(new SendOptionsPolicyRequirement());
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId)
            .Returns(new SendControlsPolicyRequirement { WhoCanAccess = SendWhoCanAccessType.Any });
    }

    private static void SetItemMetadata(Send send, Guid itemId)
    {
        send.Type = SendType.Item;
        send.Emails = null;
        send.Data = System.Text.Json.JsonSerializer.Serialize(new SendItemData("name", null, SendEncryptionType.V1,
            "sealed_blob", new SendItemMetadata { ItemId = itemId, CreationDate = DateTime.UtcNow, RevisionDate = DateTime.UtcNow }));
    }
}
