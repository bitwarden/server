using System.Text.Json;
using System.Text.Json.Nodes;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Seeder.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Sdk;
using Bit.Seeder.Services;
using Bit.Seeder.Steps;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Crypto;

/// <summary>
/// Checks that a client with the keys of the account or organization decrypts the seeded vault data.
/// </summary>
public class VaultCryptoTests
{
    private static readonly JsonSerializerOptions _camelCase = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static TheoryData<CipherType, bool> CipherTypesAndEncryption()
    {
        var data = new TheoryData<CipherType, bool>();
        foreach (var type in Enum.GetValues<CipherType>())
        {
            data.Add(type, false);
            data.Add(type, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(CipherTypesAndEncryption))]
    public async Task Cipher_OfOrganization_DecryptsToTheSeededValues(CipherType type, bool useCipherKey)
    {
        var (organization, organizationKey) = TestKeys.NewOrganization();
        using var seederVaultCryptoClient = await VaultCryptoClientFactory.CreateForOrganizationAsync(organization, organizationKey);
        var seed = NewSeed(type) with
        {
            VaultCryptoClient = seederVaultCryptoClient,
            OrganizationId = organization.Id,
            CipherEncryption = useCipherKey ? CipherEncryptionType.CipherKey : CipherEncryptionType.UserKey
        };

        var cipher = Create(seed);

        Assert.Equal(type, cipher.Type);
        Assert.Equal(organization.Id, cipher.OrganizationId);
        Assert.Null(cipher.UserId);
        Assert.Equal(useCipherKey, cipher.Key is not null);
        Assert.DoesNotContain("plain", cipher.Data);

        using var clientVaultCryptoClient = await VaultCryptoClientFactory.CreateForOrganizationAsync(organization, organizationKey);
        var decrypted = Decrypt(clientVaultCryptoClient, cipher);
        Assert.Equal("plain name", (string?)decrypted["name"]);
        Assert.Equal("plain notes", (string?)decrypted["notes"]);
        var fields = decrypted["fields"]!.AsArray();
        Assert.Equal(seed.Fields!.Count, fields.Count);
        Assert.All(seed.Fields, (field, index) =>
            AssertContains(JsonSerializer.SerializeToNode(field)!.AsObject(), fields[index]!));
        AssertContains(TypeData(seed), decrypted[ServerResponses.TypeProperty(type)]!);
    }

    [Fact]
    public async Task Login_WithUriPasskeyAndPasswordHistory_DecryptsToTheSeededValues()
    {
        var (user, userKey) = TestKeys.NewUser();
        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(user, userKey);
        var passkey = LoginCipherSeeder.CreateFido2Credential("example.com", "Example", "user@example.com");
        var lastUsed = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var cipher = LoginCipherSeeder.Create(new CipherSeed
        {
            Type = CipherType.Login,
            Name = "Login",
            VaultCryptoClient = vaultCryptoClient,
            CipherEncryption = CipherEncryptionType.CipherKey,
            UserId = user.Id,
            Login = new LoginViewDto
            {
                Uris = [new LoginUriViewDto { Uri = "https://example.com", Match = 3 }],
                Fido2Credentials = [passkey]
            },
            PasswordHistory = [new PasswordHistoryViewDto { Password = "former password", LastUsedDate = lastUsed }]
        });

        Assert.Equal(user.Id, cipher.UserId);
        var decrypted = Decrypt(vaultCryptoClient, cipher);
        // The decryption removes URIs without a valid checksum.
        var uri = Assert.Single(decrypted["login"]!["uris"]!.AsArray())!;
        Assert.Equal("https://example.com", (string?)uri["uri"]);
        Assert.Equal(3, (int?)uri["match"]);
        AssertContains(JsonSerializer.SerializeToNode(passkey)!.AsObject(), decrypted["login"]!["fido2Credentials"]![0]!);
        var history = Assert.Single(decrypted["passwordHistory"]!.AsArray())!;
        Assert.Equal("former password", (string?)history["password"]);
        Assert.Equal(lastUsed, history["lastUsedDate"]!.GetValue<DateTime>().ToUniversalTime());
    }

    [Theory]
    [InlineData("autofill-testing")]
    [InlineData("blob-migration")]
    [InlineData("collection-permissions")]
    [InlineData("dev-playground")]
    [InlineData("encryption-modes")]
    [InlineData("enterprise-basic")]
    [InlineData("public-site-logins")]
    [InlineData("zero-knowledge-labs")]
    public async Task Fixture_EachCipher_DecryptsToItsName(string fixture)
    {
        var reader = new SeedReader();
        var services = new ServiceCollection();
        services.AddSingleton<ISeedReader>(reader);
        var context = new SeederContext(services.BuildServiceProvider());
        var user = TestKeys.NewUserDigest();
        context.Registry.UserDigests.Add(user);

        await CreateCiphersStep.ForPersonalVault(fixture).ExecuteAsync(context);

        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(user);
        var items = reader.Read<SeedFile>($"ciphers.{fixture}").Items;
        Assert.Equal(items.Select(i => i.Name), context.Ciphers.Select(c => (string?)Decrypt(vaultCryptoClient, c)["name"]));
    }

    [Theory]
    [InlineData("v0", false)]
    [InlineData("v1", false)]
    [InlineData("v2", true)]
    public async Task Attachment_EachScheme_DecryptsToTheFile(string version, bool useCipherKey)
    {
        var (user, userKey) = TestKeys.NewUser();
        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(user, userKey);
        var cipher = Create(NewSeed(CipherType.SecureNote) with
        {
            VaultCryptoClient = vaultCryptoClient,
            UserId = user.Id,
            CipherEncryption = useCipherKey ? CipherEncryptionType.CipherKey : CipherEncryptionType.UserKey
        });
        byte[] contents = [1, 2, 3];

        var (id, meta, blob) = AttachmentSeeder.Create(
            contents, vaultCryptoClient, organizationId: null, cipher.Key, "file.txt", AttachmentSeeder.ParseVersion("note", version));
        cipher.AddAttachment(id, meta);

        Assert.Equal(blob.Length, meta.Size);
        Assert.Equal(version == "v0", meta.Key is null);
        Assert.Equal("file.txt", (string?)Decrypt(vaultCryptoClient, cipher)["attachments"]![0]!["fileName"]);
        Assert.Equal(contents, vaultCryptoClient.DecryptAttachment(ServerResponses.ForCipher(cipher), id, blob));
    }

    [Fact]
    public async Task FolderAndCollection_DecryptToTheirNames()
    {
        var (user, userKey) = TestKeys.NewUser();
        var (organization, organizationKey) = TestKeys.NewOrganization();
        using var userVaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(user, userKey);
        using var organizationVaultCryptoClient = await VaultCryptoClientFactory.CreateForOrganizationAsync(organization, organizationKey);

        var folder = FolderSeeder.Create(user.Id, userVaultCryptoClient, "Folder");
        var collection = CollectionSeeder.Create(organization.Id, organizationVaultCryptoClient, "Collection");

        Assert.Equal("Folder", userVaultCryptoClient.DecryptFolder(JsonSerializer.Serialize(folder, _camelCase)).Name);
        Assert.Equal("Collection", organizationVaultCryptoClient.DecryptCollection(JsonSerializer.Serialize(new
        {
            id = collection.Id,
            organizationId = collection.OrganizationId,
            name = collection.Name,
            type = 0
        })).Name);
    }

    [Fact]
    public async Task CreateForUser_UnreadablePrivateKey_EncryptsWithTheUserKey()
    {
        var (user, userKey) = TestKeys.NewUser();
        var folderReader = await VaultCryptoClientFactory.CreateForUserAsync(user, userKey);
        user.PrivateKey = TestKeys.NewUser().User.PrivateKey;

        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(user, userKey);
        var folder = FolderSeeder.Create(user.Id, vaultCryptoClient, "Folder");

        using (folderReader)
        {
            Assert.Equal("Folder", folderReader.DecryptFolder(JsonSerializer.Serialize(folder, _camelCase)).Name);
        }
    }

    [Fact]
    public async Task CreateForOrganization_KeyOfAnotherOrganization_Throws()
    {
        var (organization, _) = TestKeys.NewOrganization();
        var (_, otherKey) = TestKeys.NewOrganization();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => VaultCryptoClientFactory.CreateForOrganizationAsync(organization, otherKey));

        Assert.Contains($"Could not load the keys of organization {organization.Id}", exception.Message);
    }

    [Fact]
    public async Task SshKey_WithoutKeyMaterial_StaysDecryptable()
    {
        var (user, userKey) = TestKeys.NewUser();
        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(user, userKey);

        var cipher = SshKeyCipherSeeder.Create(new CipherSeed
        {
            Type = CipherType.SSHKey,
            Name = "Empty key",
            VaultCryptoClient = vaultCryptoClient,
            UserId = user.Id,
            SshKey = new SshKeyViewDto()
        });

        Assert.Equal("", (string?)Decrypt(vaultCryptoClient, cipher)["sshKey"]!["privateKey"]);
    }

    private static JsonNode Decrypt(VaultCryptoClient vaultCryptoClient, Cipher cipher) =>
        JsonNode.Parse(vaultCryptoClient.DecryptCipher(ServerResponses.ForCipher(cipher)))!;

    /// <summary>
    /// The seeded data of the type. Every text and date property has a value, so a property that is lost fails the comparison.
    /// </summary>
    private static JsonObject TypeData(CipherSeed seed)
    {
        object data = seed.Type switch
        {
            CipherType.Login => seed.Login!,
            CipherType.SecureNote => seed.SecureNote!,
            CipherType.Card => seed.Card!,
            CipherType.Identity => seed.Identity!,
            CipherType.SSHKey => seed.SshKey!,
            CipherType.BankAccount => seed.BankAccount!,
            CipherType.DriversLicense => seed.DriversLicense!,
            CipherType.Passport => seed.Passport!,
            _ => throw new ArgumentOutOfRangeException(nameof(seed), seed.Type, null)
        };
        return JsonSerializer.SerializeToNode(data, data.GetType())!.AsObject();
    }

    private static void AssertContains(JsonObject expected, JsonNode actual)
    {
        foreach (var (name, value) in expected.Where(property => property.Value is not null && property.Key != "creationDate"))
        {
            Assert.Equal((name, value!.ToJsonString()), (name, actual[name]?.ToJsonString()));
        }
    }

    private static CipherSeed NewSeed(CipherType type) => new()
    {
        Type = type,
        Name = "plain name",
        Notes = "plain notes",
        Fields =
        [
            new FieldViewDto { Name = "plain field", Value = "plain value", Type = 1 },
            new FieldViewDto { Name = "plain linked field", Type = 3, LinkedId = 100 }
        ],
        Login = Fill<LoginViewDto>(),
        SecureNote = new SecureNoteViewDto(),
        Card = Fill<CardViewDto>(),
        Identity = Fill<IdentityViewDto>(),
        SshKey = Fill<SshKeyViewDto>(),
        BankAccount = Fill<BankAccountViewDto>(),
        DriversLicense = Fill<DriversLicenseViewDto>(),
        Passport = Fill<PassportViewDto>()
    };

    private static T Fill<T>() where T : new()
    {
        var instance = new T();
        foreach (var property in typeof(T).GetProperties().Where(p => p.PropertyType == typeof(string)))
        {
            property.SetValue(instance, $"plain {property.Name}");
        }

        // Each date differs, so swapped dates fail the comparison.
        var date = new DateOnly(2030, 1, 31);
        foreach (var property in typeof(T).GetProperties().Where(p => p.PropertyType == typeof(DateOnly?)))
        {
            property.SetValue(instance, date);
            date = date.AddDays(1);
        }

        return instance;
    }

    private static Cipher Create(CipherSeed seed) => seed.Type switch
    {
        CipherType.Login => LoginCipherSeeder.Create(seed),
        CipherType.SecureNote => SecureNoteCipherSeeder.Create(seed),
        CipherType.Card => CardCipherSeeder.Create(seed),
        CipherType.Identity => IdentityCipherSeeder.Create(seed),
        CipherType.SSHKey => SshKeyCipherSeeder.Create(seed),
        CipherType.BankAccount => BankAccountCipherSeeder.Create(seed),
        CipherType.DriversLicense => DriversLicenseCipherSeeder.Create(seed),
        CipherType.Passport => PassportCipherSeeder.Create(seed),
        _ => throw new ArgumentOutOfRangeException(nameof(seed), seed.Type, null)
    };
}
