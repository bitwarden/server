using Bit.Api.SecretsManager.Controllers;
using Bit.Core.Context;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.SecretsManager.Controllers;

[ControllerCustomize(typeof(SecretsManagerPortingController))]
[SutProviderCustomize]
[JsonDocumentCustomize]
public class SecretsManagerPortingControllerTests
{
    [Theory]
    [BitAutoData(false, true)]
    [BitAutoData(true, false)]
    [BitAutoData(false, false)]
    public async Task Export_NoAccess_ThrowsAndLogsNothing(bool isAdmin, bool accessSecretsManager,
        SutProvider<SecretsManagerPortingController> sutProvider, Guid organizationId)
    {
        sutProvider.GetDependency<ICurrentContext>().OrganizationAdmin(organizationId).Returns(isAdmin);
        sutProvider.GetDependency<ICurrentContext>().AccessSecretsManager(organizationId).Returns(accessSecretsManager);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Export(organizationId));

        await sutProvider.GetDependency<ISecretRepository>().DidNotReceiveWithAnyArgs()
            .GetManyDetailsByOrganizationIdAsync(default, default, default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs()
            .LogUserSecretsEventAsync(default, default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task Export_Success_LogsBulkExportEventForEverySecret(
        SutProvider<SecretsManagerPortingController> sutProvider, Guid organizationId, Guid userId)
    {
        var secrets = Enumerable.Range(0, 3)
            .Select(_ => new Secret { Id = Guid.NewGuid(), OrganizationId = organizationId })
            .ToList();
        var projects = new[] { new Project { Id = Guid.NewGuid(), OrganizationId = organizationId } };
        ArrangeAdminExport(sutProvider, organizationId, userId, projects, secrets);

        var result = await sutProvider.Sut.Export(organizationId);

        Assert.Equal(secrets.Select(s => s.Id), result.Secrets.Select(s => s.Id));
        Assert.Equal(projects.Select(p => p.Id), result.Projects.Select(p => p.Id));
        await sutProvider.GetDependency<IEventService>().Received(1)
            .LogUserSecretsEventAsync(userId,
                Arg.Is<IEnumerable<Secret>>(logged => logged.Select(s => s.Id).SequenceEqual(secrets.Select(s => s.Id))),
                EventType.Secret_BulkExported);
    }

    [Theory]
    [BitAutoData]
    public async Task Export_NoSecrets_DoesNotLogEvent(
        SutProvider<SecretsManagerPortingController> sutProvider, Guid organizationId, Guid userId)
    {
        var projects = new[] { new Project { Id = Guid.NewGuid(), OrganizationId = organizationId } };
        ArrangeAdminExport(sutProvider, organizationId, userId, projects, []);

        var result = await sutProvider.Sut.Export(organizationId);

        Assert.Empty(result.Secrets);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs()
            .LogUserSecretsEventAsync(default, default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task Export_NothingToExport_ThrowsAndLogsNothing(
        SutProvider<SecretsManagerPortingController> sutProvider, Guid organizationId, Guid userId)
    {
        ArrangeAdminExport(sutProvider, organizationId, userId, null, null);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Export(organizationId));

        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs()
            .LogUserSecretsEventAsync(default, default, default);
    }

    private static void ArrangeAdminExport(SutProvider<SecretsManagerPortingController> sutProvider,
        Guid organizationId, Guid userId, IEnumerable<Project>? projects, IEnumerable<Secret>? secrets)
    {
        sutProvider.GetDependency<ICurrentContext>().OrganizationAdmin(organizationId).Returns(true);
        sutProvider.GetDependency<ICurrentContext>().AccessSecretsManager(organizationId).Returns(true);
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IProjectRepository>()
            .GetManyByOrganizationIdAsync(organizationId, userId, AccessClientType.NoAccessCheck)
            .Returns(projects?.Select(p => new ProjectPermissionDetails { Project = p, Read = true, Write = true }));
        sutProvider.GetDependency<ISecretRepository>()
            .GetManyDetailsByOrganizationIdAsync(organizationId, userId, AccessClientType.NoAccessCheck)
            .Returns(secrets?.Select(s => new SecretPermissionDetails { Secret = s, Read = true, Write = true }));
    }
}
