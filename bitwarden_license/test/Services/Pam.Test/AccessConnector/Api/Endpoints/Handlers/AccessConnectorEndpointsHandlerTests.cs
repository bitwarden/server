using Bit.CurrentUser;
using Bit.Services.Pam.AccessConnector.Api.Endpoints.Handlers;
using Bit.Services.Pam.AccessConnector.Api.Models.Request;
using Bit.Services.Pam.AccessConnector.Commands.Interfaces;
using Bit.Services.Pam.AccessConnector.Models;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Services.Pam.Test.AccessConnector.Api.Endpoints.Handlers;

[SutProviderCustomize]
public class AccessConnectorEndpointsHandlerTests
{
    [Theory, BitAutoData]
    public async Task Post_RegistersTheConnectorAsTheCaller(
        Guid organizationId, Guid userId, RegisterAccessConnectorRequestModel model,
        PamAccessConnectorRegistrationResult registration, SutProvider<AccessConnectorEndpointsHandler> sutProvider)
    {
        SetCaller(sutProvider, userId);
        sutProvider.GetDependency<IRegisterAccessConnectorCommand>()
            .RegisterAsync(organizationId, Arg.Any<Guid>(), model.Name, model.EncryptedPayload, model.Key)
            .Returns(registration);

        await sutProvider.Sut.Post(organizationId, model);

        await sutProvider.GetDependency<IRegisterAccessConnectorCommand>().Received(1)
            .RegisterAsync(organizationId, userId, model.Name, model.EncryptedPayload, model.Key);
    }

    [Theory, BitAutoData]
    public async Task Enable_EnablesTheConnectorAsTheCaller(
        Guid organizationId, Guid userId, Guid connectorId, SutProvider<AccessConnectorEndpointsHandler> sutProvider)
    {
        SetCaller(sutProvider, userId);

        await sutProvider.Sut.Enable(organizationId, connectorId);

        await sutProvider.GetDependency<ISetAccessConnectorStatusCommand>().Received(1)
            .SetStatusAsync(organizationId, userId, connectorId, true);
    }

    [Theory, BitAutoData]
    public async Task Disable_DisablesTheConnectorAsTheCaller(
        Guid organizationId, Guid userId, Guid connectorId, SutProvider<AccessConnectorEndpointsHandler> sutProvider)
    {
        SetCaller(sutProvider, userId);

        await sutProvider.Sut.Disable(organizationId, connectorId);

        await sutProvider.GetDependency<ISetAccessConnectorStatusCommand>().Received(1)
            .SetStatusAsync(organizationId, userId, connectorId, false);
    }

    [Theory, BitAutoData]
    public async Task Delete_DeletesTheConnectorAsTheCaller(
        Guid organizationId, Guid userId, Guid connectorId, SutProvider<AccessConnectorEndpointsHandler> sutProvider)
    {
        SetCaller(sutProvider, userId);

        await sutProvider.Sut.Delete(organizationId, connectorId);

        await sutProvider.GetDependency<IDeleteAccessConnectorCommand>().Received(1)
            .DeleteAsync(organizationId, userId, connectorId);
    }

    [Theory, BitAutoData]
    public async Task AssignTarget_AssignsTheTargetAsTheCaller(
        Guid organizationId, Guid userId, Guid connectorId, AssignAccessConnectorTargetRequestModel model,
        SutProvider<AccessConnectorEndpointsHandler> sutProvider)
    {
        SetCaller(sutProvider, userId);

        await sutProvider.Sut.AssignTarget(organizationId, connectorId, model);

        await sutProvider.GetDependency<IAssignAccessConnectorToTargetCommand>().Received(1)
            .AssignAsync(organizationId, userId, connectorId, model.TargetSystemId);
    }

    [Theory, BitAutoData]
    public async Task UnassignTarget_UnassignsTheTargetAsTheCaller(
        Guid organizationId, Guid userId, Guid connectorId, Guid targetSystemId,
        SutProvider<AccessConnectorEndpointsHandler> sutProvider)
    {
        SetCaller(sutProvider, userId);

        await sutProvider.Sut.UnassignTarget(organizationId, connectorId, targetSystemId);

        await sutProvider.GetDependency<IUnassignAccessConnectorFromTargetCommand>().Received(1)
            .UnassignAsync(organizationId, userId, connectorId, targetSystemId);
    }

    private static void SetCaller(SutProvider<AccessConnectorEndpointsHandler> sutProvider, Guid userId)
    {
        sutProvider.GetDependency<ICurrentUserContext>().UserId.Returns(userId);
    }
}
