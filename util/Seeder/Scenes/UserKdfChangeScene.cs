using System.ComponentModel.DataAnnotations;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.Core.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.Sdk;
using Bit.Seeder.Services;
using Microsoft.AspNetCore.Identity;

namespace Bit.Seeder.Scenes;

/// <summary>
/// Changes an existing user's PBKDF2 iterations while keeping the same user key.
/// </summary>
public class UserKdfChangeScene(
    IUserRepository userRepository,
    IPasswordHasher<User> passwordHasher,
    IManglerService manglerService) : IScene<UserKdfChangeScene.Request, UserKdfChangeScene.Result>
{
    private const int MinPbkdf2Iterations = 5_000;

    public class Request
    {
        [Required]
        public required Guid UserId { get; set; }
        [Required]
        public required string Password { get; set; }
        [Required]
        public required int KdfIterations { get; set; }
    }

    public class Result
    {
        public required Guid UserId { get; init; }
        public required int KdfIterations { get; init; }
        public required bool NeedsKdfUpdate { get; init; }
    }

    public async Task<SceneResult<Result>> SeedAsync(Request request)
    {
        if (request.KdfIterations < MinPbkdf2Iterations || request.KdfIterations > KdfConstants.PBKDF2_ITERATIONS.Max)
        {
            throw new ArgumentOutOfRangeException(nameof(request.KdfIterations), request.KdfIterations,
                $"KdfIterations must be between {MinPbkdf2Iterations:N0} and {KdfConstants.PBKDF2_ITERATIONS.Max:N0}.");
        }

        var user = await userRepository.GetUserOrThrowAsync(request.UserId);
        if (!user.HasMasterPassword() || string.IsNullOrEmpty(user.Key))
        {
            throw new InvalidOperationException(
                $"User {request.UserId} has no master password, so it has no master password KDF to change.");
        }

        var salt = user.GetMasterPasswordSalt();
        using var client = new SeederClient();
        using var masterPassword = client.MasterPassword();
        KdfChangeResponse changed;
        try
        {
            changed = masterPassword.ChangeKdf(
                request.Password,
                new MasterPasswordUnlockData(GetKdf(user), user.Key, salt, ContainedKeyId: null),
                new Kdf.Pbkdf2((uint)request.KdfIterations));
        }
        catch (KdfChangeException.UserKeyUnwrapFailed)
        {
            throw new InvalidOperationException(
                $"Could not unwrap the user key of user {request.UserId}. Check that Password is the user's " +
                "current master password.");
        }

        var now = DateTime.UtcNow;
        user.Kdf = KdfType.PBKDF2_SHA256;
        user.KdfIterations = request.KdfIterations;
        user.KdfMemory = null;
        user.KdfParallelism = null;
        user.Key = changed.MasterPasswordUnlock.MasterKeyWrappedUserKey;
        user.MasterPassword = passwordHasher.HashPassword(
            user, changed.MasterPasswordAuthentication.MasterPasswordAuthenticationHash);
        user.LastKdfChangeDate = now;
        user.RevisionDate = now;
        user.AccountRevisionDate = now;
        await userRepository.ReplaceAsync(user);

        return new SceneResult<Result>(
            result: new Result
            {
                UserId = user.Id,
                KdfIterations = user.KdfIterations,
                NeedsKdfUpdate = user.NeedsKdfUpdate()
            },
            mangleMap: manglerService.GetMangleMap());
    }

    private static Kdf GetKdf(User user) =>
        user.Kdf == KdfType.Argon2id
            ? new Kdf.Argon2id((uint)user.KdfIterations, (uint)user.KdfMemory!.Value, (uint)user.KdfParallelism!.Value)
            : new Kdf.Pbkdf2((uint)user.KdfIterations);
}
