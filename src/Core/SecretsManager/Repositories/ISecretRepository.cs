// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using Bit.Core.Enums;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Models.Data.AccessPolicyUpdates;

namespace Bit.Core.SecretsManager.Repositories;

public interface ISecretRepository
{
    Task<IEnumerable<SecretPermissionDetails>> GetManyDetailsByOrganizationIdAsync(Guid organizationId, Guid userId, AccessClientType accessType);
    Task<IEnumerable<SecretPermissionDetails>> GetManyDetailsByOrganizationIdInTrashAsync(Guid organizationId);
    Task<IEnumerable<SecretPermissionDetails>> GetManyDetailsByProjectIdAsync(Guid projectId, Guid userId, AccessClientType accessType);
    Task<IEnumerable<Secret>> GetManyByOrganizationIdAsync(Guid organizationId, Guid userId, AccessClientType accessType);
    Task<IEnumerable<Secret>> GetManyByOrganizationIdInTrashByIdsAsync(Guid organizationId, IEnumerable<Guid> ids);
    Task<IEnumerable<Secret>> GetManyByIds(IEnumerable<Guid> ids);
    Task<IEnumerable<Secret>> GetManyTrashedSecretsByIds(IEnumerable<Guid> ids);
    Task<Secret> GetByIdAsync(Guid id);
    /// <summary>
    /// Creates a secret and, when <paramref name="initialVersion"/> is supplied, writes it in the
    /// same transaction so the secret is never persisted without its first snapshot. Pass null
    /// when versioning is disabled and no history should be recorded.
    /// </summary>
    /// <remarks>
    /// Secrets created without a version (through <see cref="ImportAsync"/>, or while versioning
    /// was disabled) are what <see cref="UpdateAsync"/>'s backfill exists to recover from.
    /// </remarks>
    Task<Secret> CreateAsync(Secret secret, SecretAccessPoliciesUpdates accessPoliciesUpdates,
        SecretVersion initialVersion = null);

    /// <summary>
    /// Updates a secret, and when <paramref name="newVersion"/> is supplied writes it in the same
    /// transaction. Pass null when the value did not change and no snapshot is wanted.
    /// <para>
    /// When <paramref name="newVersion"/> is supplied and the secret has no version history yet,
    /// a snapshot of the pre-update value is written first, with no editor attributed. This keeps
    /// the overwritten value recoverable for secrets stored before versioning existed.
    /// </para>
    /// </summary>
    Task<Secret> UpdateAsync(Secret secret, SecretAccessPoliciesUpdates accessPoliciesUpdates = null,
        SecretVersion newVersion = null);
    /// <summary>
    /// Makes the secret's access policies match <paramref name="requestedPolicies"/>, diffing against the state
    /// committed after the secret's row lock is taken. Throws <see cref="Bit.Core.Exceptions.ConflictException"/> if that
    /// diff creates a grant outside <paramref name="authorizedUpdates"/>. The secret's own fields, projects and
    /// version history are unchanged. Throws <see cref="Bit.Core.Exceptions.NotFoundException"/> if the secret does not
    /// exist or is in the trash.
    /// </summary>
    /// <returns>The changes that were applied, which can differ from <paramref name="authorizedUpdates"/> if another
    /// request changed the policies first.</returns>
    Task<SecretAccessPoliciesUpdates> UpdateAccessPoliciesAsync(SecretAccessPoliciesUpdates authorizedUpdates,
        SecretAccessPolicies requestedPolicies);
    Task SoftDeleteManyByIdAsync(IEnumerable<Guid> ids);
    Task HardDeleteManyByIdAsync(IEnumerable<Guid> ids);
    Task RestoreManyByIdAsync(IEnumerable<Guid> ids);
    Task<IEnumerable<Secret>> ImportAsync(IEnumerable<Secret> secrets);
    Task<(bool Read, bool Write)> AccessToSecretAsync(Guid id, Guid userId, AccessClientType accessType);
    Task<Dictionary<Guid, (bool Read, bool Write)>> AccessToSecretsAsync(IEnumerable<Guid> ids, Guid userId, AccessClientType accessType);
    Task EmptyTrash(DateTime nowTime, uint deleteAfterThisNumberOfDays);
    Task<int> GetSecretsCountByOrganizationIdAsync(Guid organizationId);
    Task<int> GetSecretsCountByOrganizationIdAsync(Guid organizationId, Guid userId, AccessClientType accessType);
}
