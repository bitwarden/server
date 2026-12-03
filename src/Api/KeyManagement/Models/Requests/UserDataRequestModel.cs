using Bit.Api.Auth.Models.Request;
using Bit.Api.Tools.Models.Request;
using Bit.Api.Vault.Models.Request;

namespace Bit.Api.KeyManagement.Models.Requests;

public class AccountDataRequestModel
{
    public required IEnumerable<CipherWithIdRequestModel> Ciphers { get; set; }
    public required IEnumerable<FolderWithIdRequestModel> Folders { get; set; }
    public required IEnumerable<SendWithIdRequestModel> Sends { get; set; }

    /// <summary>
    /// The user's agent connections, each with its PSK re-wrapped under the new user key. Optional for
    /// backward compatibility; when present, the rotation validator requires every existing connection.
    /// </summary>
    public IEnumerable<ConnectedAppWithIdRequestModel> ConnectedApps { get; set; } = [];
}
