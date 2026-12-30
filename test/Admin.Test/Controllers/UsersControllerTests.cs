using Bit.Admin.Controllers;
using Bit.Admin.Enums;
using Bit.Admin.Models;
using Bit.Admin.Services;
using Bit.Core.Billing;
using Bit.Core.Billing.Constants;
using Bit.Core.Billing.Models;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Pricing.Premium;
using Bit.Core.Billing.Services;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Core.Vault.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Stripe;
using PremiumPlan = Bit.Core.Billing.Pricing.Premium.Plan;

namespace Admin.Test.Controllers;

[ControllerCustomize(typeof(UsersController))]
[SutProviderCustomize]
public class UsersControllerTests
{
    private static void StubEditGetDependencies(SutProvider<UsersController> sutProvider, User user)
    {
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(user.Id, false)
            .Returns(new List<Bit.Core.Vault.Models.Data.CipherDetails>());

        sutProvider.Sut.TempData =
            new TempDataDictionary(new DefaultHttpContext(), Substitute.For<ITempDataProvider>());
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task Edit_Get_BillingLoadThrows_StillRendersPageWithWarning(
        User user,
        SutProvider<UsersController> sutProvider)
    {
        // PM-40292: a deleted Stripe customer makes GetBillingAsync throw. The page must still
        // render so an admin can correct the Gateway Customer ID rather than being locked out.
        StubEditGetDependencies(sutProvider, user);

        sutProvider.GetDependency<IStripePaymentService>()
            .GetBillingAsync(user)
            .ThrowsAsync(new StripeException
            {
                StripeError = new StripeError { Code = StripeConstants.ErrorCodes.ResourceMissing }
            });

        var result = await sutProvider.Sut.Edit(user.Id);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<UserEditModel>(view.Model);
        Assert.Null(model.BillingInfo);
        Assert.Null(model.BillingHistoryInfo);
        Assert.True(sutProvider.Sut.TempData.ContainsKey("Warning"));
        Assert.Equal(
            "Billing information could not be loaded. The Stripe customer may have been deleted. " +
            "You can still edit the user and set a valid Gateway Customer ID.",
            (string)sutProvider.Sut.TempData["Warning"]);
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task Edit_Get_BillingHistoryLoadThrows_StillRendersPageWithWarning(
        User user,
        BillingInfo billingInfo,
        SutProvider<UsersController> sutProvider)
    {
        // PM-40292: GetBillingAsync can succeed while GetBillingHistoryAsync throws. The catch must
        // reset both values so the billing section is hidden and the page renders, rather than
        // falling through with a non-null BillingInfo and a null BillingHistoryInfo.
        StubEditGetDependencies(sutProvider, user);

        sutProvider.GetDependency<IStripePaymentService>()
            .GetBillingAsync(user)
            .Returns(billingInfo);
        sutProvider.GetDependency<IStripePaymentService>()
            .GetBillingHistoryAsync(user)
            .ThrowsAsync(new StripeException
            {
                StripeError = new StripeError { Code = StripeConstants.ErrorCodes.ResourceMissing }
            });

        var result = await sutProvider.Sut.Edit(user.Id);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<UserEditModel>(view.Model);
        Assert.Null(model.BillingInfo);
        Assert.Null(model.BillingHistoryInfo);
        Assert.True(sutProvider.Sut.TempData.ContainsKey("Warning"));
        Assert.Equal(
            "Billing information could not be loaded. The Stripe customer may have been deleted. " +
            "You can still edit the user and set a valid Gateway Customer ID.",
            (string)sutProvider.Sut.TempData["Warning"]);
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task Edit_Get_BillingLoadThrowsUnexpectedError_StillRendersPageWithErrorToast(
        User user,
        SutProvider<UsersController> sutProvider)
    {
        // PM-40292: a billing-load failure that is NOT a missing Stripe customer (resource_missing)
        // must fall through to the generic catch, which surfaces a neutral error toast rather than
        // asserting the customer was deleted.
        StubEditGetDependencies(sutProvider, user);

        sutProvider.GetDependency<IStripePaymentService>()
            .GetBillingAsync(user)
            .ThrowsAsync(new StripeException { StripeError = new StripeError { Code = "api_error" } });

        var result = await sutProvider.Sut.Edit(user.Id);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<UserEditModel>(view.Model);
        Assert.Null(model.BillingInfo);
        Assert.Null(model.BillingHistoryInfo);
        Assert.False(sutProvider.Sut.TempData.ContainsKey("Warning"));
        Assert.True(sutProvider.Sut.TempData.ContainsKey("Error"));
        Assert.Equal(
            "Billing information could not be loaded. You can still edit the user or try reloading the page. " +
            "Contact support if the problem persists.",
            (string)sutProvider.Sut.TempData["Error"]);
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task Edit_Get_EnrolledMemberWithUpgradeToken_NeedsRecoveryKeyV2Update(
        User user,
        OrganizationUser orgUser,
        SutProvider<UsersController> sutProvider)
    {
        StubEditGetDependencies(sutProvider, user);
        orgUser.ResetPasswordKey = "enrolled";
        orgUser.V2UpgradeToken = "{}";
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns(new List<OrganizationUser> { orgUser });

        var result = await sutProvider.Sut.Edit(user.Id);

        var model = Assert.IsType<UserEditModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.True(model.User.Crypto.NeedsRecoveryKeyV2Update);
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task Edit_Get_CanUpgradePremium_SetsPremiumProvidedStorageGbFromAvailablePlan(
        User user,
        SutProvider<UsersController> sutProvider)
    {
        StubEditGetDependencies(sutProvider, user);
        sutProvider.GetDependency<IAccessControlService>()
            .UserHasPermission(Permission.User_UpgradePremium)
            .Returns(true);
        sutProvider.GetDependency<IPricingClient>()
            .GetAvailablePremiumPlan()
            .Returns(new PremiumPlan { Storage = new Purchasable { Provided = 7 } });

        var result = await sutProvider.Sut.Edit(user.Id);

        var model = Assert.IsType<UserEditModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(7, model.PremiumProvidedStorageGb);
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task Edit_Get_CannotUpgradePremium_DoesNotCallPricingService(
        User user,
        SutProvider<UsersController> sutProvider)
    {
        StubEditGetDependencies(sutProvider, user);
        sutProvider.GetDependency<IAccessControlService>()
            .UserHasPermission(Permission.User_UpgradePremium)
            .Returns(false);
        sutProvider.GetDependency<IPricingClient>()
            .GetAvailablePremiumPlan()
            .Returns(new PremiumPlan { Storage = new Purchasable { Provided = 7 } });

        var result = await sutProvider.Sut.Edit(user.Id);

        var model = Assert.IsType<UserEditModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.PremiumProvidedStorageGb);
        await sutProvider.GetDependency<IPricingClient>().DidNotReceive().GetAvailablePremiumPlan();
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task Edit_Get_AvailablePlanProvidesNoStorage_StillRendersPageWithNullStorage(
        User user,
        SutProvider<UsersController> sutProvider)
    {
        StubEditGetDependencies(sutProvider, user);
        sutProvider.GetDependency<IAccessControlService>()
            .UserHasPermission(Permission.User_UpgradePremium)
            .Returns(true);
        sutProvider.GetDependency<IPricingClient>()
            .GetAvailablePremiumPlan()
            .Returns(new PremiumPlan { Storage = new Purchasable { Provided = 0 } });

        var result = await sutProvider.Sut.Edit(user.Id);

        var model = Assert.IsType<UserEditModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.PremiumProvidedStorageGb);
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task Edit_Get_PricingServiceThrows_StillRendersPageWithNullStorage(
        User user,
        SutProvider<UsersController> sutProvider)
    {
        StubEditGetDependencies(sutProvider, user);
        sutProvider.GetDependency<IAccessControlService>()
            .UserHasPermission(Permission.User_UpgradePremium)
            .Returns(true);
        sutProvider.GetDependency<IPricingClient>()
            .GetAvailablePremiumPlan()
            .ThrowsAsync(new BillingException());

        var result = await sutProvider.Sut.Edit(user.Id);

        var model = Assert.IsType<UserEditModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.PremiumProvidedStorageGb);
        Assert.False(sutProvider.Sut.TempData.ContainsKey("Warning"));
        Assert.False(sutProvider.Sut.TempData.ContainsKey("Error"));
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task Edit_Get_NoAvailablePremiumPlan_StillRendersPageWithNullStorage(
        User user,
        SutProvider<UsersController> sutProvider)
    {
        StubEditGetDependencies(sutProvider, user);
        sutProvider.GetDependency<IAccessControlService>()
            .UserHasPermission(Permission.User_UpgradePremium)
            .Returns(true);
        sutProvider.GetDependency<IPricingClient>()
            .GetAvailablePremiumPlan()
            .ThrowsAsync(new NotFoundException());

        var result = await sutProvider.Sut.Edit(user.Id);

        var model = Assert.IsType<UserEditModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.PremiumProvidedStorageGb);
        Assert.False(sutProvider.Sut.TempData.ContainsKey("Warning"));
        Assert.False(sutProvider.Sut.TempData.ContainsKey("Error"));
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task Edit_Get_PricingServiceDoesNotAnswer_GivesUpAndRendersPageWithNullStorage(
        User user,
        SutProvider<UsersController> sutProvider)
    {
        sutProvider.WithFakeTimeProvider().Create();
        StubEditGetDependencies(sutProvider, user);
        sutProvider.GetDependency<IAccessControlService>()
            .UserHasPermission(Permission.User_UpgradePremium)
            .Returns(true);
        sutProvider.GetDependency<IPricingClient>()
            .GetAvailablePremiumPlan()
            .Returns(new TaskCompletionSource<PremiumPlan>().Task);

        var edit = sutProvider.Sut.Edit(user.Id);
        sutProvider.GetDependency<FakeTimeProvider>().Advance(TimeSpan.FromMinutes(1));
        var result = await edit;

        var model = Assert.IsType<UserEditModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.PremiumProvidedStorageGb);
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task View_MemberWithoutUpgradeToken_DoesNotNeedRecoveryKeyV2Update(
        User user,
        OrganizationUser orgUser,
        SutProvider<UsersController> sutProvider)
    {
        StubEditGetDependencies(sutProvider, user);
        orgUser.ResetPasswordKey = "enrolled";
        orgUser.V2UpgradeToken = null;
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns(new List<OrganizationUser> { orgUser });

        var result = await sutProvider.Sut.View(user.Id);

        var model = Assert.IsType<UserViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.False(model.Crypto.NeedsRecoveryKeyV2Update);
    }

    [BitAutoData]
    [SutProviderCustomize]
    [Theory]
    public async Task View_UpgradeTokenButNotEnrolled_DoesNotNeedRecoveryKeyV2Update(
        User user,
        OrganizationUser orgUser,
        SutProvider<UsersController> sutProvider)
    {
        StubEditGetDependencies(sutProvider, user);
        orgUser.ResetPasswordKey = null;
        orgUser.V2UpgradeToken = "{}";
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns(new List<OrganizationUser> { orgUser });

        var result = await sutProvider.Sut.View(user.Id);

        var model = Assert.IsType<UserViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.False(model.Crypto.NeedsRecoveryKeyV2Update);
    }
}
