using System.Text.Json.Serialization;

namespace Bit.Seeder.Models;

/// <summary>
/// The plaintext cipher in the JSON format of the SDK <c>CipherView</c>, which rejects unknown properties.
/// </summary>
public class CipherViewDto
{
    [JsonPropertyName("id")]
    public Guid? Id { get; set; }

    [JsonPropertyName("organizationId")]
    public Guid? OrganizationId { get; set; }

    [JsonPropertyName("folderId")]
    public Guid? FolderId { get; set; }

    [JsonPropertyName("collectionIds")]
    public List<Guid> CollectionIds { get; set; } = [];

    [JsonPropertyName("key")]
    public string? Key { get; set; }

    [JsonPropertyName("name")]
    public required string Name { get; set; }

    [JsonPropertyName("notes")]
    public string? Notes { get; set; }

    [JsonPropertyName("type")]
    public int Type { get; set; }

    [JsonPropertyName("login")]
    public LoginViewDto? Login { get; set; }

    [JsonPropertyName("identity")]
    public IdentityViewDto? Identity { get; set; }

    [JsonPropertyName("card")]
    public CardViewDto? Card { get; set; }

    [JsonPropertyName("secureNote")]
    public SecureNoteViewDto? SecureNote { get; set; }

    [JsonPropertyName("sshKey")]
    public SshKeyViewDto? SshKey { get; set; }

    [JsonPropertyName("bankAccount")]
    public BankAccountViewDto? BankAccount { get; set; }

    [JsonPropertyName("driversLicense")]
    public DriversLicenseViewDto? DriversLicense { get; set; }

    [JsonPropertyName("passport")]
    public PassportViewDto? Passport { get; set; }

    [JsonPropertyName("passwordHistory")]
    public List<PasswordHistoryViewDto>? PasswordHistory { get; set; }

    [JsonPropertyName("favorite")]
    public bool Favorite { get; set; }

    [JsonPropertyName("reprompt")]
    public int Reprompt { get; set; }

    [JsonPropertyName("organizationUseTotp")]
    public bool OrganizationUseTotp { get; set; }

    [JsonPropertyName("edit")]
    public bool Edit { get; set; } = true;

    [JsonPropertyName("viewPassword")]
    public bool ViewPassword { get; set; } = true;

    [JsonPropertyName("fields")]
    public List<FieldViewDto>? Fields { get; set; }

    [JsonPropertyName("creationDate")]
    public DateTime CreationDate { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("deletedDate")]
    public DateTime? DeletedDate { get; set; }

    [JsonPropertyName("revisionDate")]
    public DateTime RevisionDate { get; set; } = DateTime.UtcNow;
}

public class LoginViewDto
{
    [JsonPropertyName("username")]
    public string? Username { get; set; }

    [JsonPropertyName("password")]
    public string? Password { get; set; }

    [JsonPropertyName("passwordRevisionDate")]
    public DateTime? PasswordRevisionDate { get; set; }

    [JsonPropertyName("uris")]
    public List<LoginUriViewDto>? Uris { get; set; }

    [JsonPropertyName("totp")]
    public string? Totp { get; set; }

    [JsonPropertyName("fido2Credentials")]
    public List<Fido2CredentialViewDto>? Fido2Credentials { get; set; }
}

public class PasswordHistoryViewDto
{
    [JsonPropertyName("password")]
    public required string Password { get; set; }

    [JsonPropertyName("lastUsedDate")]
    public DateTime LastUsedDate { get; set; } = DateTime.UtcNow;
}

public class Fido2CredentialViewDto
{
    [JsonPropertyName("creationDate")]
    public DateTime CreationDate { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("discoverable")]
    public required string Discoverable { get; set; }
    [JsonPropertyName("credentialId")]
    public required string CredentialId { get; set; }
    [JsonPropertyName("keyType")]
    public string KeyType { get; } = "public-key";
    [JsonPropertyName("keyAlgorithm")]
    public string KeyAlgorithm { get; } = "ECDSA";
    [JsonPropertyName("keyCurve")]
    public string KeyCurve { get; } = "P-256";
    [JsonPropertyName("keyValue")]
    public required string KeyValue { get; set; }
    [JsonPropertyName("counter")]
    public required string Counter { get; set; }
    [JsonPropertyName("rpId")]
    public required string RpId { get; set; }
    [JsonPropertyName("rpName")]
    public required string RpName { get; set; }
    [JsonPropertyName("userHandle")]
    public required string UserHandle { get; set; }
    [JsonPropertyName("userName")]
    public required string UserName { get; set; }
    [JsonPropertyName("userDisplayName")]
    public required string UserDisplayName { get; set; }
}

public class LoginUriViewDto
{
    [JsonPropertyName("uri")]
    public string? Uri { get; set; }

    [JsonPropertyName("match")]
    public int? Match { get; set; }

    [JsonPropertyName("uriChecksum")]
    public string? UriChecksum { get; set; }
}

public class FieldViewDto
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("value")]
    public string? Value { get; set; }

    [JsonPropertyName("type")]
    public int Type { get; set; }

    [JsonPropertyName("linkedId")]
    public int? LinkedId { get; set; }
}

public static class CipherTypes
{
    public const int Login = 1;
    public const int SecureNote = 2;
    public const int Card = 3;
    public const int Identity = 4;
    public const int SshKey = 5;
    public const int BankAccount = 6;
    public const int DriversLicense = 7;
    public const int Passport = 8;
}

public static class RepromptTypes
{
    public const int None = 0;
    public const int Password = 1;
}

/// <summary>
/// Card cipher data. Uses record for composition via `with` expressions.
/// </summary>
public record CardViewDto
{
    [JsonPropertyName("cardholderName")]
    public string? CardholderName { get; init; }

    [JsonPropertyName("brand")]
    public string? Brand { get; init; }

    [JsonPropertyName("number")]
    public string? Number { get; init; }

    [JsonPropertyName("expMonth")]
    public string? ExpMonth { get; init; }

    [JsonPropertyName("expYear")]
    public string? ExpYear { get; init; }

    [JsonPropertyName("code")]
    public string? Code { get; init; }
}

/// <summary>
/// Identity cipher data. Uses record for composition via `with` expressions.
/// </summary>
public record IdentityViewDto
{
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    [JsonPropertyName("firstName")]
    public string? FirstName { get; init; }

    [JsonPropertyName("middleName")]
    public string? MiddleName { get; init; }

    [JsonPropertyName("lastName")]
    public string? LastName { get; init; }

    [JsonPropertyName("address1")]
    public string? Address1 { get; init; }

    [JsonPropertyName("address2")]
    public string? Address2 { get; init; }

    [JsonPropertyName("address3")]
    public string? Address3 { get; init; }

    [JsonPropertyName("city")]
    public string? City { get; init; }

    [JsonPropertyName("state")]
    public string? State { get; init; }

    [JsonPropertyName("postalCode")]
    public string? PostalCode { get; init; }

    [JsonPropertyName("country")]
    public string? Country { get; init; }

    [JsonPropertyName("company")]
    public string? Company { get; init; }

    [JsonPropertyName("email")]
    public string? Email { get; init; }

    [JsonPropertyName("phone")]
    public string? Phone { get; init; }

    [JsonPropertyName("ssn")]
    public string? SSN { get; init; }

    [JsonPropertyName("username")]
    public string? Username { get; init; }

    [JsonPropertyName("passportNumber")]
    public string? PassportNumber { get; init; }

    [JsonPropertyName("licenseNumber")]
    public string? LicenseNumber { get; init; }
}

/// <summary>
/// SecureNote cipher data. Minimal structure - content is in cipher.Notes.
/// </summary>
public record SecureNoteViewDto
{
    [JsonPropertyName("type")]
    public int Type { get; init; } = 0; // Generic = 0
}

/// <summary>
/// SSH Key cipher data. Uses record for composition via `with` expressions.
/// </summary>
public record SshKeyViewDto
{
    [JsonPropertyName("privateKey")]
    public string? PrivateKey { get; init; }

    [JsonPropertyName("publicKey")]
    public string? PublicKey { get; init; }

    [JsonPropertyName("fingerprint")]
    public string? Fingerprint { get; init; }
}

/// <summary>
/// Bank Account cipher data for SDK encryption. Uses record for composition via `with` expressions.
/// </summary>
public record BankAccountViewDto
{
    [JsonPropertyName("bankName")]
    public string? BankName { get; init; }

    [JsonPropertyName("nameOnAccount")]
    public string? NameOnAccount { get; init; }

    [JsonPropertyName("accountType")]
    public string? AccountType { get; init; }

    [JsonPropertyName("accountNumber")]
    public string? AccountNumber { get; init; }

    [JsonPropertyName("routingNumber")]
    public string? RoutingNumber { get; init; }

    [JsonPropertyName("branchNumber")]
    public string? BranchNumber { get; init; }

    [JsonPropertyName("pin")]
    public string? Pin { get; init; }

    [JsonPropertyName("swiftCode")]
    public string? SwiftCode { get; init; }

    [JsonPropertyName("iban")]
    public string? Iban { get; init; }

    [JsonPropertyName("bankContactPhone")]
    public string? BankContactPhone { get; init; }
}

/// <summary>
/// Drivers License cipher data. Uses record for composition via `with` expressions.
/// </summary>
public record DriversLicenseViewDto
{
    [JsonPropertyName("firstName")]
    public string? FirstName { get; init; }

    [JsonPropertyName("middleName")]
    public string? MiddleName { get; init; }

    [JsonPropertyName("lastName")]
    public string? LastName { get; init; }

    [JsonPropertyName("dateOfBirth")]
    public DateOnly? DateOfBirth { get; init; }

    [JsonPropertyName("licenseNumber")]
    public string? LicenseNumber { get; init; }

    [JsonPropertyName("issuingCountry")]
    public string? IssuingCountry { get; init; }

    [JsonPropertyName("issuingState")]
    public string? IssuingState { get; init; }

    [JsonPropertyName("issueDate")]
    public DateOnly? IssueDate { get; init; }

    [JsonPropertyName("issuingAuthority")]
    public string? IssuingAuthority { get; init; }

    [JsonPropertyName("expirationDate")]
    public DateOnly? ExpirationDate { get; init; }

    [JsonPropertyName("licenseClass")]
    public string? LicenseClass { get; init; }
}

/// <summary>
/// Passport cipher data. Uses record for composition via `with` expressions.
/// </summary>
public record PassportViewDto
{
    [JsonPropertyName("surname")]
    public string? Surname { get; init; }

    [JsonPropertyName("givenName")]
    public string? GivenName { get; init; }

    [JsonPropertyName("dateOfBirth")]
    public DateOnly? DateOfBirth { get; init; }

    [JsonPropertyName("sex")]
    public string? Sex { get; init; }

    [JsonPropertyName("birthPlace")]
    public string? BirthPlace { get; init; }

    [JsonPropertyName("nationality")]
    public string? Nationality { get; init; }

    [JsonPropertyName("passportNumber")]
    public string? PassportNumber { get; init; }

    [JsonPropertyName("passportType")]
    public string? PassportType { get; init; }

    [JsonPropertyName("issuingCountry")]
    public string? IssuingCountry { get; init; }

    [JsonPropertyName("issuingAuthority")]
    public string? IssuingAuthority { get; init; }

    [JsonPropertyName("issueDate")]
    public DateOnly? IssueDate { get; init; }

    [JsonPropertyName("expirationDate")]
    public DateOnly? ExpirationDate { get; init; }

    [JsonPropertyName("nationalIdentificationNumber")]
    public string? NationalIdentificationNumber { get; init; }
}
