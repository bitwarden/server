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

public class OrganizationPassportCipherScene(
    IOrganizationRepository organizationRepository,
    ICipherRepository cipherRepository,
    ICollectionRepository collectionRepository,
    IManglerService manglerService)
    : IScene<OrganizationPassportCipherScene.Request, OrganizationPassportCipherScene.Result>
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
        public string? Surname { get; set; }
        public string? GivenName { get; set; }
        public DateOnly? DateOfBirth { get; set; }
        public string? Sex { get; set; }
        public string? BirthPlace { get; set; }
        public string? Nationality { get; set; }
        public string? PassportNumber { get; set; }
        public string? PassportType { get; set; }
        public string? IssuingCountry { get; set; }
        public string? IssuingAuthority { get; set; }
        public DateOnly? IssueDate { get; set; }
        public DateOnly? ExpirationDate { get; set; }
        public string? NationalIdentificationNumber { get; set; }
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

        var passport = new PassportViewDto
        {
            Surname = request.Surname,
            GivenName = request.GivenName,
            DateOfBirth = request.DateOfBirth,
            Sex = request.Sex,
            BirthPlace = request.BirthPlace,
            Nationality = request.Nationality,
            PassportNumber = request.PassportNumber,
            PassportType = request.PassportType,
            IssuingCountry = request.IssuingCountry,
            IssuingAuthority = request.IssuingAuthority,
            IssueDate = request.IssueDate,
            ExpirationDate = request.ExpirationDate,
            NationalIdentificationNumber = request.NationalIdentificationNumber
        };
        using var vaultCryptoClient = await organizationRepository.CreateVaultCryptoClientOrThrowAsync(
            request.OrganizationId, request.OrganizationKeyB64);
        var cipher = PassportCipherSeeder.Create(vaultCryptoClient, new CipherSeed
        {
            Type = CipherType.Passport,
            Name = request.Name,
            CipherEncryption = CipherEncryptionTypes.For(request.UseCipherKey),
            Notes = request.Notes,
            Reprompt = request.Reprompt ? CipherRepromptType.Password : CipherRepromptType.None,
            OrganizationId = request.OrganizationId,
            UserId = null,
            Passport = passport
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
