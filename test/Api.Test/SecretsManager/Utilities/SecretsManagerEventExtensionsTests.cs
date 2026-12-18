#nullable enable
using Bit.Api.SecretsManager.Utilities;
using Bit.Core.Auth.Identity;
using Bit.Core.Enums;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.Services;
using Bit.Core.Test.SecretsManager.AutoFixture.ProjectsFixture;
using Bit.Core.Test.SecretsManager.AutoFixture.SecretsFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.SecretsManager.Utilities;

[ProjectCustomize]
[SecretCustomize]
public class SecretsManagerEventExtensionsTests
{
    [Theory]
    [BitAutoData]
    public async Task LogSecretsEventAsync_User_LogsUserEvent(Guid actorId, List<Secret> secrets)
    {
        var eventService = Substitute.For<IEventService>();

        await eventService.LogSecretsEventAsync(IdentityClientType.User, actorId, secrets, EventType.Secret_Edited);

        await eventService.Received(1).LogUserSecretsEventAsync(actorId, secrets, EventType.Secret_Edited);
        await eventService.DidNotReceiveWithAnyArgs()
            .LogServiceAccountSecretsEventAsync(default, default!, default);
    }

    [Theory]
    [BitAutoData]
    public async Task LogSecretsEventAsync_ServiceAccount_LogsServiceAccountEvent(Guid actorId, List<Secret> secrets)
    {
        var eventService = Substitute.For<IEventService>();

        await eventService.LogSecretsEventAsync(IdentityClientType.ServiceAccount, actorId, secrets,
            EventType.Secret_Retrieved);

        await eventService.Received(1)
            .LogServiceAccountSecretsEventAsync(actorId, secrets, EventType.Secret_Retrieved);
        await eventService.DidNotReceiveWithAnyArgs().LogUserSecretsEventAsync(default, default!, default);
    }

    [Theory]
    [BitAutoData(IdentityClientType.Organization)]
    [BitAutoData(IdentityClientType.Send)]
    [BitAutoData(IdentityClientType.AccessConnector)]
    public async Task LogSecretsEventAsync_OtherClientType_LogsNothing(IdentityClientType identityClientType,
        Guid actorId, List<Secret> secrets)
    {
        var eventService = Substitute.For<IEventService>();

        await eventService.LogSecretsEventAsync(identityClientType, actorId, secrets, EventType.Secret_Edited);

        Assert.Empty(eventService.ReceivedCalls());
    }

    [Theory]
    [BitAutoData]
    public async Task LogProjectsEventAsync_User_LogsUserEvent(Guid actorId, List<Project> projects)
    {
        var eventService = Substitute.For<IEventService>();

        await eventService.LogProjectsEventAsync(IdentityClientType.User, actorId, projects, EventType.Project_Edited);

        await eventService.Received(1).LogUserProjectsEventAsync(actorId, projects, EventType.Project_Edited);
        await eventService.DidNotReceiveWithAnyArgs()
            .LogServiceAccountProjectsEventAsync(default, default!, default);
    }

    [Theory]
    [BitAutoData]
    public async Task LogProjectsEventAsync_ServiceAccount_LogsServiceAccountEvent(Guid actorId,
        List<Project> projects)
    {
        var eventService = Substitute.For<IEventService>();

        await eventService.LogProjectsEventAsync(IdentityClientType.ServiceAccount, actorId, projects,
            EventType.Project_Retrieved);

        await eventService.Received(1)
            .LogServiceAccountProjectsEventAsync(actorId, projects, EventType.Project_Retrieved);
        await eventService.DidNotReceiveWithAnyArgs().LogUserProjectsEventAsync(default, default!, default);
    }

    [Theory]
    [BitAutoData(IdentityClientType.Organization)]
    [BitAutoData(IdentityClientType.Send)]
    [BitAutoData(IdentityClientType.AccessConnector)]
    public async Task LogProjectsEventAsync_OtherClientType_LogsNothing(IdentityClientType identityClientType,
        Guid actorId, List<Project> projects)
    {
        var eventService = Substitute.For<IEventService>();

        await eventService.LogProjectsEventAsync(identityClientType, actorId, projects, EventType.Project_Edited);

        Assert.Empty(eventService.ReceivedCalls());
    }
}
