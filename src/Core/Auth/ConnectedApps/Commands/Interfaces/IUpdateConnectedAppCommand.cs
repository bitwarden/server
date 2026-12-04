#nullable enable

using Bit.Core.Auth.Entities;

namespace Bit.Core.Auth.ConnectedApps.Commands.Interfaces;

public interface IUpdateConnectedAppCommand
{
    /// <summary>
    /// Updates a user's connected app — the display <paramref name="name"/> and/or the sealed
    /// agent-access payload <paramref name="data"/> (e.g. transport state a client has initialized). A
    /// <c>null</c> argument leaves that field unchanged. Throws when the connection does not exist or is
    /// not owned by the user. Pushes an update to the user's other clients so the change syncs.
    /// </summary>
    Task<ConnectedApp> UpdateAsync(Guid userId, Guid connectionId, string? name, string? data);
}
