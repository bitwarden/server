using Bit.CurrentUser;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Services.Pam.AccessConnector.Commands.Interfaces;
using Bit.Services.Pam.AccessConnector.Rotation.Api.Endpoints.Handlers;
using Bit.Services.Pam.AccessConnector.Rotation.Api.Models.Request;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Services.Pam.Test.AccessConnector.Api.Endpoints.Handlers;

[SutProviderCustomize]
public class TargetSystemEndpointsHandlerTests
{
    [Theory, BitAutoData]
    public async Task Post_RegistersTheTargetSystemAsTheCaller(
        Guid organizationId, Guid userId, PamTargetSystemMethod method, RegisterTargetSystemRequestModel model,
        PamTargetSystem targetSystem, SutProvider<TargetSystemEndpointsHandler> sutProvider)
    {
        SetCaller(sutProvider, userId);
        model.Method = method;
        sutProvider.GetDependency<IRegisterTargetSystemCommand>()
            .RegisterAsync(organizationId, Arg.Any<Guid>(), model.Name, method)
            .Returns(targetSystem);

        await sutProvider.Sut.Post(organizationId, model);

        await sutProvider.GetDependency<IRegisterTargetSystemCommand>().Received(1)
            .RegisterAsync(organizationId, userId, model.Name, method);
    }

    [Theory, BitAutoData]
    public async Task Enable_EnablesTheTargetSystemAsTheCaller(
        Guid organizationId, Guid userId, Guid targetSystemId, SutProvider<TargetSystemEndpointsHandler> sutProvider)
    {
        SetCaller(sutProvider, userId);

        await sutProvider.Sut.Enable(organizationId, targetSystemId);

        await sutProvider.GetDependency<ISetTargetSystemStatusCommand>().Received(1)
            .SetStatusAsync(organizationId, userId, targetSystemId, true);
    }

    [Theory, BitAutoData]
    public async Task Disable_DisablesTheTargetSystemAsTheCaller(
        Guid organizationId, Guid userId, Guid targetSystemId, SutProvider<TargetSystemEndpointsHandler> sutProvider)
    {
        SetCaller(sutProvider, userId);

        await sutProvider.Sut.Disable(organizationId, targetSystemId);

        await sutProvider.GetDependency<ISetTargetSystemStatusCommand>().Received(1)
            .SetStatusAsync(organizationId, userId, targetSystemId, false);
    }

    [Theory, BitAutoData]
    public async Task Put_UpdatesTheTargetSystemAsTheCaller(
        Guid organizationId, Guid userId, Guid targetSystemId, UpdateTargetSystemRequestModel model,
        SutProvider<TargetSystemEndpointsHandler> sutProvider)
    {
        SetCaller(sutProvider, userId);

        await sutProvider.Sut.Put(organizationId, targetSystemId, model);

        await sutProvider.GetDependency<IUpdateTargetSystemCommand>().Received(1)
            .UpdateAsync(organizationId, userId, targetSystemId, model.Name, model.SealedData, model.WrappedKey);
    }

    [Theory, BitAutoData]
    public async Task Delete_DeletesTheTargetSystemAsTheCaller(
        Guid organizationId, Guid userId, Guid targetSystemId, SutProvider<TargetSystemEndpointsHandler> sutProvider)
    {
        SetCaller(sutProvider, userId);

        await sutProvider.Sut.Delete(organizationId, targetSystemId);

        await sutProvider.GetDependency<IDeleteTargetSystemCommand>().Received(1)
            .DeleteAsync(organizationId, userId, targetSystemId);
    }

    private static void SetCaller(SutProvider<TargetSystemEndpointsHandler> sutProvider, Guid userId)
    {
        sutProvider.GetDependency<ICurrentUserContext>().UserId.Returns(userId);
    }
}
