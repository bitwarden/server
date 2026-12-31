using Bit.Api.Providers.Controllers;
using Bit.Api.Providers.Models.Request;
using Bit.Core.AdminConsole.Entities.Provider;
using Bit.Core.AdminConsole.Models.Business.Provider;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.AdminConsole.Services;
using Bit.Core.Exceptions;
using Bit.CurrentUser;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using NSubstitute.ReturnsExtensions;
using Xunit;

namespace Bit.Api.Test.Providers.Controllers;

[ControllerCustomize(typeof(ProviderUsersController))]
[SutProviderCustomize]
public class ProviderUsersControllerTests
{
    [Theory]
    [BitAutoData]
    public async Task Get_ProviderUserNotFound_ThrowsNotFound(Guid providerId, Guid id,
        SutProvider<ProviderUsersController> sutProvider)
    {
        sutProvider.GetDependency<IProviderUserRepository>().GetByIdAsync(id).ReturnsNull();

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Get(providerId, id));
    }

    [Theory]
    [BitAutoData]
    public async Task Get_ProviderIdMismatch_ThrowsNotFound(Guid providerId, ProviderUser providerUser,
        SutProvider<ProviderUsersController> sutProvider)
    {
        sutProvider.GetDependency<IProviderUserRepository>().GetByIdAsync(providerUser.Id).Returns(providerUser);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Get(providerId, providerUser.Id));
    }

    [Theory]
    [BitAutoData]
    public async Task Get_Success(ProviderUser providerUser,
        SutProvider<ProviderUsersController> sutProvider)
    {
        // Permissions must be valid JSON for ProviderUserResponseModel constructor
        providerUser.Permissions = null;
        sutProvider.GetDependency<IProviderUserRepository>().GetByIdAsync(providerUser.Id).Returns(providerUser);

        var result = await sutProvider.Sut.Get(providerUser.ProviderId, providerUser.Id);

        Assert.Equal(providerUser.Id, result.Id);
    }

    [Theory]
    [BitAutoData]
    public async Task Invite_PassesCallerIdToService(Guid providerId, ProviderUserInviteRequestModel model, Guid userId,
        SutProvider<ProviderUsersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentUserContext>().UserId.Returns(userId);

        await sutProvider.Sut.Invite(providerId, model);

        await sutProvider.GetDependency<IProviderService>().Received(1)
            .InviteUserAsync(Arg.Is<ProviderUserInvite<string>>(invite => invite.InvitingUserId == userId));
    }

    [Theory]
    [BitAutoData]
    public async Task BulkReinvite_PassesCallerIdToService(Guid providerId, ProviderUserBulkRequestModel model, Guid userId,
        SutProvider<ProviderUsersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentUserContext>().UserId.Returns(userId);
        sutProvider.GetDependency<IProviderService>().ResendInvitesAsync(default).ReturnsForAnyArgs([]);

        await sutProvider.Sut.BulkReinvite(providerId, model);

        await sutProvider.GetDependency<IProviderService>().Received(1)
            .ResendInvitesAsync(Arg.Is<ProviderUserInvite<Guid>>(invite => invite.InvitingUserId == userId));
    }

    [Theory]
    [BitAutoData]
    public async Task Reinvite_PassesCallerIdToService(Guid providerId, Guid id, Guid userId,
        SutProvider<ProviderUsersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentUserContext>().UserId.Returns(userId);

        await sutProvider.Sut.Reinvite(providerId, id);

        await sutProvider.GetDependency<IProviderService>().Received(1)
            .ResendInvitesAsync(Arg.Is<ProviderUserInvite<Guid>>(invite => invite.InvitingUserId == userId));
    }

    [Theory]
    [BitAutoData]
    public async Task Confirm_PassesCallerIdToService(Guid providerId, Guid id, ProviderUserConfirmRequestModel model, Guid userId,
        SutProvider<ProviderUsersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentUserContext>().UserId.Returns(userId);

        await sutProvider.Sut.Confirm(providerId, id, model);

        await sutProvider.GetDependency<IProviderService>().Received(1)
            .ConfirmUsersAsync(providerId, Arg.Any<Dictionary<Guid, string>>(), userId);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkConfirm_PassesCallerIdToService(Guid providerId, ProviderUserBulkConfirmRequestModel model, Guid userId,
        SutProvider<ProviderUsersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentUserContext>().UserId.Returns(userId);
        sutProvider.GetDependency<IProviderService>().ConfirmUsersAsync(default, default, default).ReturnsForAnyArgs([]);

        await sutProvider.Sut.BulkConfirm(providerId, model);

        await sutProvider.GetDependency<IProviderService>().Received(1)
            .ConfirmUsersAsync(providerId, Arg.Any<Dictionary<Guid, string>>(), userId);
    }

    [Theory]
    [BitAutoData]
    public async Task Put_PassesCallerIdToService(ProviderUser providerUser, ProviderUserUpdateRequestModel model, Guid userId,
        SutProvider<ProviderUsersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentUserContext>().UserId.Returns(userId);
        sutProvider.GetDependency<IProviderUserRepository>().GetByIdAsync(providerUser.Id).Returns(providerUser);

        await sutProvider.Sut.Put(providerUser.ProviderId, providerUser.Id, model);

        await sutProvider.GetDependency<IProviderService>().Received(1)
            .SaveUserAsync(providerUser, userId);
    }

    [Theory]
    [BitAutoData]
    public async Task Delete_PassesCallerIdToService(Guid providerId, Guid id, Guid userId,
        SutProvider<ProviderUsersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentUserContext>().UserId.Returns(userId);

        await sutProvider.Sut.Delete(providerId, id);

        await sutProvider.GetDependency<IProviderService>().Received(1)
            .DeleteUsersAsync(providerId, Arg.Any<IEnumerable<Guid>>(), userId);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkDelete_PassesCallerIdToService(Guid providerId, ProviderUserBulkRequestModel model, Guid userId,
        SutProvider<ProviderUsersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentUserContext>().UserId.Returns(userId);
        sutProvider.GetDependency<IProviderService>().DeleteUsersAsync(default, default, default).ReturnsForAnyArgs([]);

        await sutProvider.Sut.BulkDelete(providerId, model);

        await sutProvider.GetDependency<IProviderService>().Received(1)
            .DeleteUsersAsync(providerId, Arg.Any<IEnumerable<Guid>>(), userId);
    }
}
