#nullable enable

using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;

namespace Bit.Core.Auth.ConnectedApps.Commands.Interfaces;

public interface ICreateConnectedAppCommand
{
    /// <summary>
    /// Stores a new agent-access connection for the user. <paramref name="sealedData"/> is the
    /// agent-access payload sealed with the user's key (ciphertext only — the server never sees the
    /// plaintext) and <paramref name="partnerClientId"/> must resolve to a registered partner. Pushes a
    /// create to the user's other clients.
    /// </summary>
    Task<ConnectedApp> CreateAsync(Guid userId, ConnectedAppType type, string partnerClientId, string name,
        string sealedData);
}
