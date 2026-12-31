using System.ComponentModel.DataAnnotations;
using AutoMapper;
using Bit.Core.Billing.Services;
using Bit.Core.Entities;
using Bit.Core.KeyManagement.Kdf;
using Bit.Core.Services;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Seeder.Models;
using Bit.Seeder.Options;
using Bit.Seeder.Recipes;
using Bit.Seeder.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bit.Seeder.Scenes;

public struct PresetSceneResult
{
    public Guid? OrganizationId { get; init; }

    public Guid? UserId { get; init; }

    public Guid? ProviderId { get; init; }

    public string? OwnerEmail { get; init; }

    public int? UsersCount { get; init; }

    public int? GroupsCount { get; init; }

    public int? CollectionsCount { get; init; }

    public int? CiphersCount { get; init; }

    public int? FoldersCount { get; init; }

    public SeedCredentials Credentials { get; init; }
}

/// <summary>
/// Seeds one embedded preset, which can be an organization, individual-user or provider preset, and returns the
/// identifiers, entity counts, login credentials and decrypted keys of what it created.
/// </summary>
/// <remarks>
/// Inside a play, it also writes a <see cref="PlayItem"/> for the provider, for each organization and for every seeded
/// user, including Invited and Staged members, so that deleting the play removes them.
/// </remarks>
public class PresetScene(
    DatabaseContext db,
    IMapper mapper,
    IPasswordHasher<User> passwordHasher,
    Func<ILicensingService> licensingServiceFactory,
    IAttachmentStorageService attachmentStorageService,
    ISeederLicenseSigner licenseSigner,
    IPlayIdService playIdService,
    ILoggerFactory loggerFactory,
    IServiceProvider services) : IScene<PresetScene.Request, PresetSceneResult>
{
    public class Request
    {
        [Required]
        public required string PresetName { get; set; }

        public string? Password { get; set; }

        public bool Mangle { get; set; } = true;

        public int? KdfIterations { get; set; }
    }

    private const int _minKdfIterations = 5_000;

    public async Task<SceneResult<PresetSceneResult>> SeedAsync(Request request)
    {
        if (request.KdfIterations is { } kdfIterations &&
            (kdfIterations < _minKdfIterations || kdfIterations > KdfConstants.PBKDF2_ITERATIONS.Max))
        {
            throw new ArgumentOutOfRangeException(nameof(request.KdfIterations), kdfIterations,
                $"KdfIterations must be between {_minKdfIterations:N0} and {KdfConstants.PBKDF2_ITERATIONS.Max:N0}.");
        }

        // Not the host's mangler: that one is a no-op unless Play ID tracking is on, which would let host config
        // override the request. An unmangled preset seeds once per database; the commit rejects a repeat before
        // its first insert.
        IManglerService mangler = request.Mangle ? new ManglerService() : new NoOpManglerService();
        var deps = new SeederDependencies(
            db,
            mapper,
            passwordHasher,
            mangler,
            licensingServiceFactory,
            attachmentStorageService,
            licenseSigner,
            loggerFactory)
        {
            PlayId = playIdService.InPlay(out var playId) ? playId : null
        };

        var result = await (PresetCatalogService.GetKind(request.PresetName) switch
        {
            PresetKind.Organization => SeedOrganizationAsync(deps, request),
            PresetKind.Individual => SeedIndividualAsync(deps, request),
            PresetKind.Provider => SeedProviderAsync(deps, request)
        });

        return new SceneResult<PresetSceneResult>(result, mangler.GetMangleMap());
    }

    private static async Task<PresetSceneResult> SeedIndividualAsync(SeederDependencies deps, Request request)
    {
        var seeded = await new IndividualUserRecipe(deps)
            .SeedAsync(request.PresetName, request.Password, request.KdfIterations);

        return new PresetSceneResult
        {
            UserId = seeded.UserId,
            OwnerEmail = seeded.Email,
            CiphersCount = seeded.CiphersCount,
            FoldersCount = seeded.FoldersCount,
            Credentials = seeded.Credentials
        };
    }

    private static async Task<PresetSceneResult> SeedOrganizationAsync(SeederDependencies deps, Request request)
    {
        var seeded = await new OrganizationRecipe(deps)
            .SeedAsync(request.PresetName, request.Password, request.KdfIterations);

        return new PresetSceneResult
        {
            OrganizationId = seeded.OrganizationId,
            OwnerEmail = seeded.OwnerEmail,
            UsersCount = seeded.UsersCount,
            GroupsCount = seeded.GroupsCount,
            CollectionsCount = seeded.CollectionsCount,
            CiphersCount = seeded.CiphersCount,
            Credentials = seeded.Credentials
        };
    }

    private async Task<PresetSceneResult> SeedProviderAsync(SeederDependencies deps, Request request)
    {
        var seeded = await ActivatorUtilities.CreateInstance<ProviderRecipe>(services, deps)
            .SeedAsync(request.PresetName, request.Password, request.KdfIterations);

        return new PresetSceneResult
        {
            ProviderId = seeded.ProviderId,
            Credentials = seeded.Credentials
        };
    }
}
