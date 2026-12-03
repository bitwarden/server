using Bit.Api.Auth.Models.Request;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Entities;
using Bit.Core.Exceptions;

namespace Bit.Api.KeyManagement.Validators;

/// <summary>
/// Connected-app implementation for <see cref="IRotationValidator{T,R}"/>.
/// </summary>
/// <remarks>
/// Fail-closed: every existing connection must be present in the submitted rotation, otherwise the
/// rotation is rejected. This guarantees a key rotation can never leave an agent-access PSK wrapped
/// under the discarded user key (orphaned and unreadable).
/// </remarks>
public class ConnectedAppRotationValidator
    : IRotationValidator<IEnumerable<ConnectedAppWithIdRequestModel>, IReadOnlyList<ConnectedApp>>
{
    private readonly IConnectedAppRepository _connectedAppRepository;

    public ConnectedAppRotationValidator(IConnectedAppRepository connectedAppRepository)
    {
        _connectedAppRepository = connectedAppRepository;
    }

    public async Task<IReadOnlyList<ConnectedApp>> ValidateAsync(
        User user, IEnumerable<ConnectedAppWithIdRequestModel> connectedApps)
    {
        var result = new List<ConnectedApp>();

        var existingConnectedApps = await _connectedAppRepository.GetManyByUserIdAsync(user.Id);
        if (existingConnectedApps == null || existingConnectedApps.Count == 0)
        {
            return result;
        }

        foreach (var existing in existingConnectedApps)
        {
            var connectedApp = connectedApps.FirstOrDefault(c => c.Id == existing.Id);
            if (connectedApp == null)
            {
                throw new BadRequestException("All existing connected apps must be included in the rotation.");
            }

            result.Add(connectedApp.UpdateConnectedApp(existing));
        }

        return result;
    }
}
