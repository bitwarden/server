using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Seeder.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Sdk;
using Bit.Seeder.Services;

namespace Bit.Seeder.Scenes;

/// <summary>
/// Base scene for seeding a login cipher. Builds and persists the cipher from the shared
/// <see cref="LoginCipherRequest"/> fields, deferring the owner-specific bits (key resolution,
/// owner-only customizations, and the save call) to the derived scene.
/// </summary>
public abstract class LoginCipherScene<TRequest>(IManglerService manglerService)
    : IScene<TRequest, LoginCipherScene<TRequest>.Result>
    where TRequest : LoginCipherScene<TRequest>.LoginCipherRequest
{
    public abstract class LoginCipherRequest
    {
        [Required]
        public required Guid UserId { get; set; }
        [Required]
        public required string Name { get; set; }
        public string? Username { get; set; }
        public string? Password { get; set; }
        public string? Totp { get; set; }
        public string? Uri { get; set; }
        public string? Notes { get; set; }
        public bool Reprompt { get; set; }
        public bool Deleted { get; set; }
        public bool Archived { get; set; }
        public bool Favorite { get; set; }
        /// <summary>
        /// Gives the cipher its own key (<c>Cipher.Key</c>) and encrypts its fields with it, as clients do. False seeds an
        /// older cipher, which <c>v0</c> and <c>v1</c> attachments need.
        /// </summary>
        public bool UseCipherKey { get; set; } = true;
        public Guid? FolderId { get; set; }
        public IEnumerable<FieldRequest>? Fields { get; set; }
        public IEnumerable<PasskeyRequest>? Passkeys { get; set; }

        public class FieldRequest
        {
            public required string Name { get; set; }
            public required string Value { get; set; }
            public required int Type { get; set; }
        }

        public class PasskeyRequest
        {
            public required string RpId { get; set; }
            public required string RpName { get; set; }
            public required string UserName { get; set; }
            public string? CredentialId { get; set; }
            public string? KeyValue { get; set; }
            public string? UserHandle { get; set; }
            public string? UserDisplayName { get; set; }
        }
    }

    public class Result
    {
        public required Guid CipherId { get; init; }
    }

    /// <summary>Owner resolution result: which client encrypts the cipher and which owner id it carries.</summary>
    private protected record CipherOwner(VaultCryptoClient VaultCryptoClient, Guid? OrganizationId, Guid? UserId);

    /// <summary>Look up + validate the owner, returning the client with its keys and the owner ids.</summary>
    private protected abstract Task<CipherOwner> ResolveOwnerAsync(TRequest request);

    /// <summary>Persist the cipher (with or without collection links).</summary>
    protected abstract Task PersistAsync(Cipher cipher, TRequest request);

    public async Task<SceneResult<Result>> SeedAsync(TRequest request)
    {
        var owner = await ResolveOwnerAsync(request);
        using var vaultCryptoClient = owner.VaultCryptoClient;

        var cipher = LoginCipherSeeder.Create(vaultCryptoClient, new CipherSeed
        {
            Type = CipherType.Login,
            Name = request.Name,
            Notes = request.Notes,
            CipherEncryption = CipherEncryptionTypes.For(request.UseCipherKey),
            OrganizationId = owner.OrganizationId,
            UserId = owner.UserId,
            Login = new LoginViewDto
            {
                Username = request.Username,
                Password = request.Password,
                Totp = request.Totp,
                Uris = string.IsNullOrEmpty(request.Uri) ? null : [new LoginUriViewDto { Uri = request.Uri }],
                Fido2Credentials = request.Passkeys?
                    .Select(p => LoginCipherSeeder.CreateFido2Credential(
                        p.RpId, p.RpName, p.UserName,
                        credentialId: p.CredentialId,
                        keyValue: p.KeyValue,
                        userHandle: p.UserHandle,
                        userDisplayName: p.UserDisplayName))
                    .ToList()
            },
            Fields = request.Fields?.Select(f => new FieldViewDto
            {
                Name = f.Name,
                Value = f.Value,
                Type = f.Type
            }).ToList()
        });

        if (request.Reprompt)
        {
            cipher.Reprompt = CipherRepromptType.Password;
        }
        if (request.Deleted)
        {
            cipher.DeletedDate = DateTime.UtcNow.AddDays(-1);
        }
        if (request.Archived)
        {
            cipher.Archives = CipherComposer.BuildArchivesJson(request.UserId, DateTime.UtcNow.AddDays(-1));
        }
        if (request.Favorite)
        {
            cipher.Favorites = JsonSerializer.Serialize(new Dictionary<string, bool>
            {
                { request.UserId.ToString().ToUpperInvariant(), true }
            });
        }
        if (request.FolderId.HasValue)
        {
            cipher.Folders = CipherComposer.BuildFoldersJson(new Dictionary<Guid, Guid>
            {
                { request.UserId, request.FolderId.Value }
            });
        }

        await PersistAsync(cipher, request);

        return new SceneResult<Result>(
            result: new Result { CipherId = cipher.Id },
            mangleMap: manglerService.GetMangleMap());
    }
}
