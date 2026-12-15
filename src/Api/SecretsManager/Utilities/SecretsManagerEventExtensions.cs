#nullable enable
using Bit.Core.Auth.Identity;
using Bit.Core.Enums;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.Services;

namespace Bit.Api.SecretsManager.Utilities;

public static class SecretsManagerEventExtensions
{
    /// <summary>
    /// Logs a secrets event for the caller <paramref name="actorId"/>, as a user or a machine account
    /// depending on <paramref name="identityClientType"/>.
    /// </summary>
    /// <remarks>
    /// Callers of any other client type are not logged.
    /// </remarks>
    public static Task LogSecretsEventAsync(this IEventService eventService, IdentityClientType identityClientType,
        Guid actorId, IEnumerable<Secret> secrets, EventType type) =>
        identityClientType switch
        {
            IdentityClientType.ServiceAccount => eventService.LogServiceAccountSecretsEventAsync(actorId, secrets, type),
            IdentityClientType.User => eventService.LogUserSecretsEventAsync(actorId, secrets, type),
            _ => Task.CompletedTask
        };

    /// <summary>
    /// Logs a projects event for the caller <paramref name="actorId"/>, as a user or a machine account
    /// depending on <paramref name="identityClientType"/>.
    /// </summary>
    /// <remarks>
    /// Callers of any other client type are not logged.
    /// </remarks>
    public static Task LogProjectsEventAsync(this IEventService eventService, IdentityClientType identityClientType,
        Guid actorId, IEnumerable<Project> projects, EventType type) =>
        identityClientType switch
        {
            IdentityClientType.ServiceAccount => eventService.LogServiceAccountProjectsEventAsync(actorId, projects, type),
            IdentityClientType.User => eventService.LogUserProjectsEventAsync(actorId, projects, type),
            _ => Task.CompletedTask
        };
}
