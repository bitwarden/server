using Bit.Core.Entities;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.KeyManagement.Repositories;
using Bit.Core.Repositories;
using Microsoft.AspNetCore.Identity;

namespace Bit.Core.Auth.UserFeatures.Registration.Implementations;

public class CreateUserCommand(
    UserManager<User> userManager,
    IPasswordHasher<User> passwordHasher,
    IUserRepository userRepository,
    IUserSignatureKeyPairRepository userSignatureKeyPairRepository)
    : ICreateUserCommand
{
    public Task<IdentityResult> CreateAsync(User user) => userManager.CreateAsync(user);

    public async Task<IdentityResult> CreateAsync(User user, RegisterFinishData registerFinishData)
    {
        // TODO remove logic below after a compatibility period - once V2 accounts are fully supported
        // https://bitwarden.atlassian.net/browse/PM-27326
        if (!registerFinishData.IsV2Encryption())
        {
            return await userManager.CreateAsync(user, registerFinishData.MasterPasswordAuthenticationHash);
        }

        user.SetNewId();
        user.Email = userManager.NormalizeEmail(user.Email);

        var passwordValidationResult =
            await ValidatePasswordAsync(user, registerFinishData.MasterPasswordAuthenticationHash);
        if (!passwordValidationResult.Succeeded)
        {
            return passwordValidationResult;
        }

        var userValidationResult = await ValidateUserAsync(user);
        if (!userValidationResult.Succeeded)
        {
            return userValidationResult;
        }

        user.MasterPassword = passwordHasher.HashPassword(user, registerFinishData.MasterPasswordAuthenticationHash);
        user.SecurityStamp = Guid.NewGuid().ToString();
        user.Key = registerFinishData.MasterKeyWrappedUserKey;
        user.Kdf = registerFinishData.Kdf.KdfType;
        user.KdfIterations = registerFinishData.Kdf.Iterations;
        user.KdfMemory = registerFinishData.Kdf.Memory;
        user.KdfParallelism = registerFinishData.Kdf.Parallelism;
        user.MasterPasswordSalt = registerFinishData.Salt;

        var accountKeys = registerFinishData.UserAccountKeysData;
        user.PublicKey = accountKeys.PublicKeyEncryptionKeyPairData.PublicKey;
        user.PrivateKey = accountKeys.PublicKeyEncryptionKeyPairData.WrappedPrivateKey;
        user.SignedPublicKey = accountKeys.PublicKeyEncryptionKeyPairData.SignedPublicKey;
        user.SecurityState = accountKeys.SecurityStateData!.SecurityState;
        user.SecurityVersion = accountKeys.SecurityStateData.SecurityVersion;
        user.UserKeyId = registerFinishData.UserKeyId?.ToString();

        await userRepository.ExecuteInTransactionAsync([
            userRepository.CreateUser(user),
            userSignatureKeyPairRepository.SetUserSignatureKeyPair(user.Id, accountKeys.SignatureKeyPairData!),
        ]);

        return IdentityResult.Success;
    }

    /// <summary>
    /// Runs the Identity password validators, which check the password policy, such as the minimum length.
    /// </summary>
    private async Task<IdentityResult> ValidatePasswordAsync(User user, string password)
    {
        var errors = new List<IdentityError>();
        foreach (var validator in userManager.PasswordValidators)
        {
            var result = await validator.ValidateAsync(userManager, user, password);
            errors.AddRange(result.Errors);
        }

        return errors.Count > 0 ? IdentityResult.Failed([.. errors]) : IdentityResult.Success;
    }

    /// <summary>
    /// Runs the Identity user validators, which check that the email is valid and not taken.
    /// </summary>
    private async Task<IdentityResult> ValidateUserAsync(User user)
    {
        var errors = new List<IdentityError>();
        foreach (var validator in userManager.UserValidators)
        {
            var result = await validator.ValidateAsync(userManager, user);
            errors.AddRange(result.Errors);
        }

        return errors.Count > 0 ? IdentityResult.Failed([.. errors]) : IdentityResult.Success;
    }
}
