using System.ComponentModel.DataAnnotations;
using Bit.Core.Repositories;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Repositories;
using Bit.Seeder.Enums;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Services;

namespace Bit.Seeder.Scenes;

public class OrganizationDriversLicenseCipherScene(
    IOrganizationRepository organizationRepository,
    ICipherRepository cipherRepository,
    ICollectionRepository collectionRepository,
    IManglerService manglerService)
    : IScene<OrganizationDriversLicenseCipherScene.Request, OrganizationDriversLicenseCipherScene.Result>
{
    public class Request
    {
        [Required]
        public required Guid OrganizationId { get; set; }
        [Required]
        public required string OrganizationKeyB64 { get; set; }
        [Required]
        public required IEnumerable<Guid> CollectionIds { get; set; }
        [Required]
        public required string Name { get; set; }
        public string? FirstName { get; set; }
        public string? MiddleName { get; set; }
        public string? LastName { get; set; }
        public DateOnly? DateOfBirth { get; set; }
        public string? LicenseNumber { get; set; }
        public string? IssuingCountry { get; set; }
        public string? IssuingState { get; set; }
        public DateOnly? IssueDate { get; set; }
        public string? IssuingAuthority { get; set; }
        public DateOnly? ExpirationDate { get; set; }
        public string? LicenseClass { get; set; }
        public string? Notes { get; set; }
        public bool Reprompt { get; set; }
        /// <inheritdoc cref="LoginCipherScene{TRequest}.LoginCipherRequest.UseCipherKey"/>
        public bool UseCipherKey { get; set; } = true;
    }

    public class Result
    {
        public required Guid CipherId { get; init; }
    }

    public async Task<SceneResult<Result>> SeedAsync(Request request)
    {
        var collectionIds = await organizationRepository.GetDistinctCollectionIdsOrThrowAsync(
            collectionRepository, request.OrganizationId, request.CollectionIds);

        var driversLicense = new DriversLicenseViewDto
        {
            FirstName = request.FirstName,
            MiddleName = request.MiddleName,
            LastName = request.LastName,
            DateOfBirth = request.DateOfBirth,
            LicenseNumber = request.LicenseNumber,
            IssuingCountry = request.IssuingCountry,
            IssuingState = request.IssuingState,
            IssueDate = request.IssueDate,
            IssuingAuthority = request.IssuingAuthority,
            ExpirationDate = request.ExpirationDate,
            LicenseClass = request.LicenseClass
        };
        using var vaultCryptoClient = await organizationRepository.CreateVaultCryptoClientOrThrowAsync(
            request.OrganizationId, request.OrganizationKeyB64);
        var cipher = DriversLicenseCipherSeeder.Create(vaultCryptoClient, new CipherSeed
        {
            Type = CipherType.DriversLicense,
            Name = request.Name,
            CipherEncryption = CipherEncryptionTypes.For(request.UseCipherKey),
            Notes = request.Notes,
            Reprompt = request.Reprompt ? CipherRepromptType.Password : CipherRepromptType.None,
            OrganizationId = request.OrganizationId,
            UserId = null,
            DriversLicense = driversLicense
        });

        await cipherRepository.CreateAsync(cipher, collectionIds);

        return new SceneResult<Result>(
            result: new Result
            {
                CipherId = cipher.Id
            },
            mangleMap: manglerService.GetMangleMap());
    }
}
