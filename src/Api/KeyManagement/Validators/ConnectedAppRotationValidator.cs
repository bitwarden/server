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

        // Id is [Required], so model validation has already rejected any null before we get here.
        var submitted = connectedApps.ToDictionary(c => c.Id!.Value);
        foreach (var existing in existingConnectedApps)
        {
            if (!submitted.TryGetValue(existing.Id, out var connectedApp))
            {
                throw new BadRequestException("All existing connected apps must be included in the rotation.");
            }

            result.Add(connectedApp.UpdateConnectedApp(existing));
        }

        return result;
    }
}
