using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUserResetPasswordEnrollment;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Models.Data;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUserResetPasswordEnrollment;

public class ResetPasswordKeyContainedKeyIdVerifierTests
{
    private const string _userKeyId = "0123456789abcdef0123456789abcdef";
    private const string _otherKeyId = "fedcba9876543210fedcba9876543210";

    [Fact]
    public void Verify_WithContainedKeyIdMatchingUserKeyId_ReturnsContainedKeyId()
    {
        var user = CreateUser(_userKeyId);

        var verified = ResetPasswordKeyContainedKeyIdVerifier.Verify(user, KeyId.FromHexEncodedString(_userKeyId));

        Assert.Equal(KeyId.FromHexEncodedString(_userKeyId), verified);
    }

    [Fact]
    public void Verify_WithContainedKeyIdNotMatchingUserKeyId_ThrowsConflict()
    {
        var user = CreateUser(_otherKeyId);

        Assert.Throws<ConflictException>(() =>
            ResetPasswordKeyContainedKeyIdVerifier.Verify(user, KeyId.FromHexEncodedString(_userKeyId)));
    }

    [Fact]
    public void Verify_WithoutContainedKeyId_ReturnsNull()
    {
        var user = CreateUser(_userKeyId);

        Assert.Null(ResetPasswordKeyContainedKeyIdVerifier.Verify(user, null));
    }

    [Fact]
    public void Verify_WithUserWithoutUserKeyId_ReturnsNull()
    {
        var user = CreateUser(userKeyId: null);

        Assert.Null(ResetPasswordKeyContainedKeyIdVerifier.Verify(user, KeyId.FromHexEncodedString(_userKeyId)));
    }

    private static User CreateUser(string? userKeyId)
    {
        var user = new User();
        user.SetUserKeyId(KeyId.FromHexEncodedString(userKeyId));
        return user;
    }
}
