using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Models.Api.Request;

namespace Bit.Core.KeyManagement.Models.Data;

/// <summary>
/// Use this datatype when interfacing with commands, queries, services to create a separation of concern.
/// See <see cref="MasterPasswordUnlockDataRequestModel"/> to use for requests.
/// </summary>
public class MasterPasswordUnlockData
{
    public required KdfSettings Kdf { get; init; }
    public required string MasterKeyWrappedUserKey { get; init; }
    public required string Salt { get; init; }
    // Key ID of the contained user-key.
    public KeyId? ContainedKeyId { get; init; }

    public void ValidateSaltUnchangedForUser(User user)
    {
        if (user.GetMasterPasswordSalt() != Salt)
        {
            throw new UnprocessableEntityException("Invalid master password salt.");
        }
    }

    public void ValidateKeyIdUnchangedForUser(User user)
    {
        if (!IsKeyIdUnchangedForUser(user))
        {
            throw new UnprocessableEntityException("Invalid user key sent in master-password unlock data.");
        }
    }

    /// <summary>
    /// False only when the user has a user key id and <see cref="ContainedKeyId"/> is a different id.
    /// </summary>
    public bool IsKeyIdUnchangedForUser(User user)
    {
        var currentUserKeyId = user.GetUserKeyId();
        if (currentUserKeyId is null)
        {
            // no key to validate against, so do not validate
            return true;
        }

        if (this.ContainedKeyId is null)
        {
            // no key sent, this is an old client, and we do not currently validate
            return true;
        }

        return currentUserKeyId.Equals(this.ContainedKeyId);
    }

    public void ValidateKeyIdMatchesNewUserKeyId(KeyId? newUserKeyId)
    {
        if (ContainedKeyId is null && newUserKeyId is null)
        {
            // No key ids sent, this is an old client, and we do not currently validate.
            return;
        }

        if (ContainedKeyId is null || newUserKeyId is null || !ContainedKeyId.Equals(newUserKeyId))
        {
            throw new BadRequestException("Invalid user key sent in master-password unlock data.");
        }
    }

    public override bool Equals(object? obj)
    {
        if (obj is not MasterPasswordUnlockData other)
        {
            return false;
        }

        return Kdf.Equals(other.Kdf) &&
               MasterKeyWrappedUserKey == other.MasterKeyWrappedUserKey &&
               Salt == other.Salt
                && Equals(ContainedKeyId, other.ContainedKeyId);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Kdf, MasterKeyWrappedUserKey, Salt, ContainedKeyId);
    }
}
