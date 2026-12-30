using Bit.Core.Entities;
using Bit.Core.KeyManagement.Models.Data;
using Microsoft.AspNetCore.Identity;

namespace Bit.Core.Auth.UserFeatures.Registration;

/// <summary>
/// Creates the user row for a registration flow. <see cref="IRegisterUserCommand"/> runs the registration checks and
/// the follow-up steps, such as the welcome email.
/// </summary>
public interface ICreateUserCommand
{
    /// <summary>
    /// Creates a user without a master password, for example an SSO auto-provisioned user.
    /// </summary>
    Task<IdentityResult> CreateAsync(User user);

    /// <summary>
    /// Creates a user with a master password and account keys.
    /// <para>
    /// For V2 account keys, the user row and the signature key pair are written in one transaction.
    /// </para>
    /// </summary>
    Task<IdentityResult> CreateAsync(User user, RegisterFinishData registerFinishData);
}
