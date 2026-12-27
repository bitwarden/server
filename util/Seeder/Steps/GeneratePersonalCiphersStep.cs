using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Seeder.Data.Distributions;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Data.Static;
using Bit.Seeder.Factories;
using Bit.Seeder.Options;
using Bit.Seeder.Pipeline;

namespace Bit.Seeder.Steps;

/// <summary>
/// Creates personal cipher entities per user, encrypted with each user's symmetric key.
/// </summary>
/// <remarks>
/// Iterates over <see cref="EntityRegistry.UserDigests"/> and creates ciphers with
/// <c>UserId</c> set and <c>OrganizationId</c> null. Personal ciphers are not assigned
/// to collections. When a <see cref="DensityProfile.PersonalCipherDistribution"/> is set,
/// each user's count varies according to the distribution instead of using a flat count.
/// Cipher types come from <c>typeDist</c>, then <see cref="DensityProfile.CipherTypeDistribution"/>,
/// then <see cref="CipherTypeDistributions.Realistic"/>.
/// </remarks>
internal sealed class GeneratePersonalCiphersStep(
    int countPerUser,
    Distribution<CipherType>? typeDist = null,
    Distribution<PasswordStrength>? pwDist = null,
    DensityProfile? density = null,
    int repromptEveryNthCipher = 0) : IStep
{
    public void Execute(SeederContext context)
    {
        if (countPerUser == 0 && density?.PersonalCipherDistribution is null)
        {
            return;
        }

        var generator = context.RequireGenerator();
        var progress = context.Progress;

        var userDigests = context.Registry.UserDigests;
        var typeDistribution = typeDist ?? density?.CipherTypeDistribution ?? CipherTypeDistributions.Realistic;
        var passwordDistribution = pwDist ?? PasswordDistributions.Realistic;
        var companies = Companies.All;
        var personalDist = density?.PersonalCipherDistribution;
        var userFolderIds = context.Registry.UserFolderIds;

        // Force lazy generator init before parallel loop (prevents ??= data race)
        generator.InitializeGenerators();

        // Pre-compute per-user counts and globalIndex offsets
        var userCounts = ComputeUserCounts(personalDist, countPerUser, userDigests.Count);
        var offsets = new int[userDigests.Count];
        var runningOffset = 0;

        for (var u = 0; u < userDigests.Count; u++)
        {
            offsets[u] = runningOffset;
            runningOffset += userCounts[u];
        }

        // Guarantee the Owner (always userDigests[0]) has at least one personal cipher to archive
        // for manual QA. Distribution.Select always assigns index 0 to the first (sparsest) bucket,
        // and 0 % range always lands on the low end — without this, the Owner would get zero
        // personal ciphers whenever archiving is configured, regardless of seed.
        if (userDigests.Count > 0 && userCounts[0] == 0 && density is { ArchivedCipherRate: > 0 })
        {
            userCounts[0] = 1;
            for (var u = 1; u < userDigests.Count; u++)
            {
                offsets[u]++;
            }
            runningOffset++;
        }

        var expectedTotal = Math.Max(runningOffset, 1);

        // Archive and delete targets/ceilings are computed independently of GenerateCiphersStep's
        // org-cipher pool — each pool enforces its own MaxArchivedCiphers/MaxDeletedCiphers cap
        // rather than sharing one combined budget across steps. bothTarget is clamped by
        // MaxDeletedCiphers too (not just archivedTarget) since it counts toward the delete ceiling
        // as well as the archive ceiling.
        var (archivedTarget, _, bothTarget, deletedOnlyTarget) = ArchiveDeleteDistribution.ComputeTargets(
            expectedTotal,
            density?.ArchivedCipherRate ?? 0, density?.DeletedCipherRate ?? 0, density?.ArchivedAndDeletedOverlapRate ?? 0,
            density?.MaxArchivedCiphers ?? 0, density?.MaxDeletedCiphers ?? 0);

        // globalIndex spans the whole personal-cipher pool (not just this user's block), so the
        // selection is computed once against expectedTotal and shared read-only across the parallel
        // per-user loop.
        var selection = ArchiveDeleteDistribution.Select(expectedTotal, archivedTarget, bothTarget, deletedOnlyTarget);

        var loginCount = CipherComposer.CountLogins(typeDistribution, expectedTotal);

        var userCiphers = new Cipher[userDigests.Count][];

        progress?.Report(new PhaseStarted(SeederPhases.CreatingPersonalCiphers, expectedTotal));
        var batchSize = Math.Max(1, expectedTotal / 100);

        Parallel.For(
            0,
            userDigests.Count,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            localInit: () => 0,
            body: (u, _, localTicked) =>
            {
                var userDigest = userDigests[u];
                var localCount = userCounts[u];
                var baseOffset = offsets[u];
                var localCiphers = new Cipher[localCount];

                // Each user has their own keys. Parallel.For has no async body, so the load blocks.
                using var vaultCryptoClient = VaultCryptoClientFactory.CreateForUserAsync(userDigest).GetAwaiter().GetResult();

                for (var i = 0; i < localCount; i++)
                {
                    var globalIndex = baseOffset + i;
                    var cipherType = typeDistribution.Select(globalIndex, expectedTotal);
                    var reprompt = repromptEveryNthCipher > 0 && globalIndex % repromptEveryNthCipher == 0
                        ? CipherRepromptType.Password
                        : CipherRepromptType.None;
                    var cipher = CipherComposer.Compose(globalIndex, loginCount, cipherType, vaultCryptoClient, companies, generator, passwordDistribution, userId: userDigest.UserId, reprompt: reprompt);

                    CipherComposer.AssignFolder(cipher, userDigest.UserId, i, userFolderIds);

                    CipherComposer.AssignArchiveOrDeleteState(cipher, globalIndex, selection, _ => userDigest.UserId);

                    localCiphers[i] = cipher;
                }

                userCiphers[u] = localCiphers;

                localTicked += localCount;
                if (progress is not null && localTicked >= batchSize)
                {
                    progress.Report(new PhaseAdvanced(SeederPhases.CreatingPersonalCiphers, localTicked));
                    localTicked = 0;
                }
                return localTicked;
            },
            localFinally: localTicked =>
            {
                if (progress is not null && localTicked > 0)
                {
                    progress.Report(new PhaseAdvanced(SeederPhases.CreatingPersonalCiphers, localTicked));
                }
            });

        // Flatten jagged array into context lists
        var ciphers = new List<Cipher>(expectedTotal);
        var cipherIds = new List<Guid>(expectedTotal);

        for (var u = 0; u < userDigests.Count; u++)
        {
            var localCiphers = userCiphers[u];
            foreach (var t in localCiphers)
            {
                ciphers.Add(t);
                cipherIds.Add(t.Id);
            }
        }

        context.Ciphers.AddRange(ciphers);
        context.Registry.CipherIds.AddRange(cipherIds);

        progress?.Report(new PhaseCompleted(SeederPhases.CreatingPersonalCiphers));
    }

    /// <summary>
    /// Computes each user's personal cipher count: the flat <paramref name="countPerUser"/>, or with a
    /// distribution, the user's bucket minimum plus <c>u</c> modulo the bucket width.
    /// </summary>
    internal static int[] ComputeUserCounts(Distribution<(int Min, int Max)>? distribution, int countPerUser, int userCount)
    {
        var userCounts = new int[userCount];

        for (var u = 0; u < userCount; u++)
        {
            var count = countPerUser;
            if (distribution is not null)
            {
                var range = distribution.Select(u, userCount);
                count = range.Min + (u % Math.Max(range.Max - range.Min + 1, 1));
            }

            userCounts[u] = count;
        }

        return userCounts;
    }
}
