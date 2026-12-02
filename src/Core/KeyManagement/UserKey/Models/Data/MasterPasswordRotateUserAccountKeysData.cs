using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Exceptions;
using Bit.Core.KeyManagement.Models.Data;

namespace Bit.Core.KeyManagement.UserKey.Models.Data;

public class MasterPasswordRotateUserAccountKeysData
{
    public required MasterPasswordUnlockData MasterPasswordUnlockData { get; init; }
    public required BaseRotateUserAccountKeysData BaseData { get; init; }

    public void ValidateForUser(User user)
    {
        var isMasterPasswordUser = user is { Key: not null, MasterPassword: not null };
        if (!isMasterPasswordUser)
        {
            throw new AccountKeyRotationException(
                AccountKeyRotationFailureReason.InvalidUserStateForMasterPasswordRotation,
                "User is in an invalid state for master password key rotation.");
        }

        try
        {
            MasterPasswordUnlockData.ValidateSaltUnchangedForUser(user);
            MasterPasswordUnlockData.Kdf.ValidateUnchangedForUser(user);
        }
        catch (Exception exception) when (exception is BadRequestException or ArgumentException)
        {
            throw new AccountKeyRotationException(AccountKeyRotationFailureReason.MasterPasswordSaltOrKdfChanged,
                "The provided master password unlock data is not valid for this user.");
        }

        try
        {
            MasterPasswordUnlockData.ValidateKeyIdMatchesNewUserKeyId(BaseData.NewUserKeyId);
        }
        catch (BadRequestException)
        {
            throw new AccountKeyRotationException(AccountKeyRotationFailureReason.UnlockKeyIdMismatch,
                "Invalid user key sent in master-password unlock data.");
        }
    }
}
