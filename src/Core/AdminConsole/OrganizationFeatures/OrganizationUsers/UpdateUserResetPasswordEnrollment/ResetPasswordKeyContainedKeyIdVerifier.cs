using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Models.Data;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUserResetPasswordEnrollment;

/// <summary>
/// The server cannot read the key id from the encapsulated account recovery key, so it keeps the id the client sent
/// only when the id matches the user's current user key id.
/// </summary>
public static class ResetPasswordKeyContainedKeyIdVerifier
{
    /// <summary>
    /// Flows that write the membership before they enroll call this first, so a rejected enrollment leaves nothing
    /// written and the client can retry after a sync.
    /// </summary>
    /// <returns>
    /// The id to store. Null when the client did not send one, or when the user has no user key id to check it against.
    /// </returns>
    /// <exception cref="ConflictException">The id is not the user's current user key id.</exception>
    public static KeyId? Verify(User? user, KeyId? containedKeyId)
    {
        if (containedKeyId is null)
        {
            return null;
        }

        var currentUserKeyId = user?.GetUserKeyId();
        if (currentUserKeyId is null)
        {
            return null;
        }

        if (!currentUserKeyId.Equals(containedKeyId))
        {
            throw new ConflictException(
                "The account recovery key does not contain the current user key. Sync and try again.");
        }

        return containedKeyId;
    }
}
