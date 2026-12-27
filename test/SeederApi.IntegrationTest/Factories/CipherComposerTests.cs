using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Models.Data;
using Bit.Seeder.Data;
using Bit.Seeder.Data.Distributions;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Data.Generators;
using Bit.Seeder.Data.Static;
using Bit.Seeder.Factories;
using Bit.Seeder.Options;
using Bit.Seeder.Sdk;
using Bit.SeederApi.IntegrationTest.Crypto;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Factories;

public class CipherComposerTests
{
    [Fact]
    public void BuildPasswordHistory_IsDeterministic()
    {
        var first = CipherComposer.BuildPasswordHistory(42, 3, 1000, PasswordDistributions.Realistic);
        var second = CipherComposer.BuildPasswordHistory(42, 3, 1000, PasswordDistributions.Realistic);

        Assert.Equal(first.Count, second.Count);
        for (var i = 0; i < first.Count; i++)
        {
            Assert.Equal(first[i].Password, second[i].Password);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void BuildPasswordHistory_ReturnsRequestedEntryCount(int entryCount)
    {
        var history = CipherComposer.BuildPasswordHistory(10, entryCount, 1000, PasswordDistributions.Realistic);

        Assert.Equal(entryCount, history.Count);
    }

    [Fact]
    public void BuildPasswordHistory_EntriesWithinSameHistoryVary()
    {
        // Multiple entries on the same cipher should walk to different pool positions so the history is not
        // a string of identical passwords.
        var history = CipherComposer.BuildPasswordHistory(7, 3, 1000, PasswordDistributions.Realistic);

        Assert.Equal(3, history.Select(e => e.Password).Distinct().Count());
    }

    [Fact]
    public void BuildPasswordHistory_HistoricalPasswordsAreMostlyDistinctFromCurrent()
    {
        // The offset is designed to walk away from the current password's pool position. Within the same strength
        // bucket, modular collisions are still possible (priorIndex % poolSize == index % poolSize)
        const int total = 1000;
        const int entryCount = 3;
        var collisions = 0;
        var totalChecks = 0;

        for (var index = 0; index < total; index++)
        {
            var currentPassword = Passwords.GetPassword(index, total, PasswordDistributions.Realistic);
            var history = CipherComposer.BuildPasswordHistory(index, entryCount, total, PasswordDistributions.Realistic);
            foreach (var entry in history)
            {
                totalChecks++;
                if (entry.Password == currentPassword)
                {
                    collisions++;
                }
            }
        }

        Assert.True(collisions < totalChecks * 0.05,
            $"Expected fewer than 5% historical-vs-current collisions; got {collisions}/{totalChecks}.");
    }

    [Fact]
    public void BuildPasswordHistory_RespectsDistribution()
    {
        // priorIndex is constrained to [0, total), so historicals should span all five strength buckets
        const int total = 1000;
        const int entryCount = 3;
        var bucketsSeen = new HashSet<PasswordStrength>();

        for (var index = 0; index < total; index++)
        {
            var history = CipherComposer.BuildPasswordHistory(index, entryCount, total, PasswordDistributions.Realistic);
            foreach (var entry in history)
            {
                bucketsSeen.Add(ClassifyStrength(entry.Password));
            }
        }

        Assert.Equal(5, bucketsSeen.Count);
    }

    [Fact]
    public void BuildPasswordHistory_ZeroEntryCount_ReturnsEmptyList()
    {
        var history = CipherComposer.BuildPasswordHistory(10, 0, 1000, PasswordDistributions.Realistic);

        Assert.Empty(history);
    }

    [Fact]
    public void BuildPasswordHistory_ZeroTotal_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CipherComposer.BuildPasswordHistory(0, 1, 0, PasswordDistributions.Realistic));
    }

    [Fact]
    public void CountLogins_RealisticMix_ReturnsLoginShareOfTotal()
    {
        Assert.Equal(60, CipherComposer.CountLogins(CipherTypeDistributions.Realistic, 100));
    }

    [Fact]
    public void CountLogins_MixWithoutLogins_ReturnsOne()
    {
        var withoutLogins = new Distribution<CipherType>((CipherType.Card, 0.50), (CipherType.SecureNote, 0.50));

        Assert.Equal(1, CipherComposer.CountLogins(withoutLogins, 100));
    }

    [Fact]
    public void BuildArchivesJson_ProducesExpectedShape()
    {
        // Uses a lowercase GUID with hex letters (not just digits) so the assertion actually
        // exercises ToUpperInvariant() rather than passing regardless of casing.
        var userId = Guid.Parse("aabbccdd-eeff-1122-3344-5566778899aa");
        var archivedDate = new DateTime(2026, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc);

        var json = CipherComposer.BuildArchivesJson(userId, archivedDate);

        Assert.Equal(
            "{\"AABBCCDD-EEFF-1122-3344-5566778899AA\":\"2026-01-02T03:04:05.678Z\"}",
            json);
    }

    [Theory]
    [InlineData(7, 14)]
    [InlineData(15, 90)]
    public void DaysAgo_AlwaysWithinRequestedRange(int minDaysAgo, int maxDaysAgo)
    {
        var now = DateTime.UtcNow;

        for (var index = 0; index < 200; index++)
        {
            var result = CipherComposer.DaysAgo(index, minDaysAgo, maxDaysAgo);
            var daysAgo = (now - result).TotalDays;

            Assert.True(daysAgo >= minDaysAgo - 0.01 && daysAgo <= maxDaysAgo + 0.01,
                $"index {index}: expected {minDaysAgo}-{maxDaysAgo} days ago, got {daysAgo:F2}.");
        }
    }

    [Fact]
    public void DaysAgo_ArchivedOnlyRangeNeverOverlapsDeletedRange()
    {
        // The 15-90 (archived-only) and 7-14 (deleted) windows must never overlap, so an archived
        // date is always chronologically before a deleted date for the same index — required for
        // "both" ciphers where DeletedDate must postdate the Archives timestamp.
        for (var index = 0; index < 200; index++)
        {
            var archivedDate = CipherComposer.DaysAgo(index, 15, 90);
            var deletedDate = CipherComposer.DaysAgo(index, 7, 14);

            Assert.True(archivedDate < deletedDate,
                $"index {index}: archivedDate ({archivedDate:o}) must be before deletedDate ({deletedDate:o}).");
        }
    }

    [Fact]
    public void AssignArchiveOrDeleteState_IsBoth_SetsAllFourFields_ArchivedDateBeforeDeletedDate()
    {
        var cipher = new Cipher { CreationDate = DateTime.UtcNow };
        var ownerId = Guid.NewGuid();
        var selection = new ArchiveDeleteSets(
            Archived: [3], Both: [3], DeletedOnly: [], ArchivedOrder: [3]);

        CipherComposer.AssignArchiveOrDeleteState(cipher, 3, selection, _ => ownerId);

        Assert.NotNull(cipher.Archives);
        Assert.NotNull(cipher.DeletedDate);
        Assert.Equal(cipher.DeletedDate, cipher.RevisionDate);
        Assert.True(cipher.CreationDate < cipher.DeletedDate);
        Assert.Contains(ownerId.ToString().ToUpperInvariant(), cipher.Archives);
    }

    [Fact]
    public void AssignArchiveOrDeleteState_ArchivedOnly_SetsArchivesButLeavesDeletedDateNull()
    {
        var cipher = new Cipher { CreationDate = DateTime.UtcNow };
        var ownerId = Guid.NewGuid();
        var selection = new ArchiveDeleteSets(
            Archived: [3], Both: [], DeletedOnly: [], ArchivedOrder: [3]);

        CipherComposer.AssignArchiveOrDeleteState(cipher, 3, selection, _ => ownerId);

        Assert.NotNull(cipher.Archives);
        Assert.Null(cipher.DeletedDate);
        Assert.Equal(cipher.CreationDate, cipher.RevisionDate);
    }

    [Fact]
    public void AssignArchiveOrDeleteState_DeletedOnly_SetsDeletedDateButLeavesArchivesNull()
    {
        var cipher = new Cipher { CreationDate = DateTime.UtcNow };
        var selection = new ArchiveDeleteSets(
            Archived: [], Both: [], DeletedOnly: [3], ArchivedOrder: []);

        CipherComposer.AssignArchiveOrDeleteState(
            cipher, 3, selection, _ => throw new InvalidOperationException("must not be called"));

        Assert.Null(cipher.Archives);
        Assert.NotNull(cipher.DeletedDate);
        Assert.Equal(cipher.DeletedDate, cipher.RevisionDate);
    }

    [Fact]
    public void AssignArchiveOrDeleteState_UntouchedIndex_MutatesNothing()
    {
        var originalCreationDate = DateTime.UtcNow;
        var cipher = new Cipher { CreationDate = originalCreationDate };
        var originalRevisionDate = cipher.RevisionDate;
        var selection = new ArchiveDeleteSets(
            Archived: [], Both: [], DeletedOnly: [], ArchivedOrder: []);

        CipherComposer.AssignArchiveOrDeleteState(
            cipher, 3, selection, _ => throw new InvalidOperationException("must not be called"));

        Assert.Equal(originalCreationDate, cipher.CreationDate);
        Assert.Equal(originalRevisionDate, cipher.RevisionDate);
        Assert.Null(cipher.Archives);
        Assert.Null(cipher.DeletedDate);
    }

    [Fact]
    public void Compose_Logins_ContentRatesMatchTheConstants()
    {
        // Every stride is coprime with 100 and the total is a multiple of 100, so each count is exact
        const int total = 1_000;
        var logins = ComposeItems(CipherType.Login, total, TestKeys.NewOrganization())
            .Select(cipher => JsonSerializer.Deserialize<CipherLoginData>(cipher.Data)!)
            .ToList();

        Assert.Equal(CipherComposer.PasskeysPer100Logins * total / 100, logins.Count(login => login.Fido2Credentials is { Length: > 0 }));
        Assert.Equal(CipherComposer.PasswordHistoryPer100Logins * total / 100, logins.Count(login => login.PasswordHistory?.Any() == true));
        Assert.Equal(CipherComposer.UriPer100Logins * total / 100, logins.Count(login => login.Uris?.Any() == true));
        Assert.Equal(CipherComposer.MultiUriPer100Logins * total / 100, logins.Count(login => login.Uris?.Count() == 2));
        Assert.Equal(CipherComposer.NotesPer100Logins * total / 100, logins.Count(login => login.Notes is not null));
        Assert.Equal(CipherComposer.FieldsPer100Logins * total / 100, logins.Count(login => login.Fields?.Any() == true));
        Assert.Equal(CipherComposer.TotpPer100Logins * total / 100, logins.Count(login => login.Totp is not null));
    }

    [Fact]
    public void Compose_Login_StoresUrisWithoutTheLegacyTopLevelUri()
    {
        var withUris = ComposeItems(CipherType.Login, 100, TestKeys.NewOrganization())
            .Select(cipher => JsonNode.Parse(cipher.Data)!.AsObject())
            .Where(data => data.ContainsKey(nameof(CipherLoginData.Uris)))
            .ToList();

        Assert.NotEmpty(withUris);
        Assert.All(withUris, data => Assert.False(data.ContainsKey(nameof(CipherLoginData.Uri))));
    }

    [Theory]
    [InlineData(CipherType.Login, 1_000)]
    [InlineData(CipherType.Card, 100)]
    [InlineData(CipherType.SSHKey, 100)]
    [InlineData(CipherType.BankAccount, 100)]
    [InlineData(CipherType.DriversLicense, 100)]
    [InlineData(CipherType.Passport, 100)]
    public void Compose_Items_ItemKeyShareMatchesTheConstant(CipherType cipherType, int total)
    {
        var items = ComposeItems(cipherType, total, TestKeys.NewOrganization());

        Assert.Equal(CipherComposer.ItemKeysPer100 * total / 100, items.Count(cipher => cipher.Key is not null));
    }

    [Fact]
    public void Compose_SshKeys_EachHasItsOwnEd25519Key()
    {
        var owner = TestKeys.NewOrganization();
        using var vaultCryptoClient = CreateVaultCryptoClient(owner);

        var sshKeys = ComposeItems(CipherType.SSHKey, 10, owner)
            .Select(cipher => vaultCryptoClient.Decrypt(cipher)["sshKey"]!)
            .ToList();

        Assert.All(sshKeys, sshKey =>
        {
            Assert.StartsWith("-----BEGIN OPENSSH PRIVATE KEY-----", (string?)sshKey["privateKey"]);
            var publicKey = ((string)sshKey["publicKey"]!).Split(' ');
            Assert.Equal("ssh-ed25519", publicKey[0]);
            var publicKeyHash = SHA256.HashData(Convert.FromBase64String(publicKey[1]));
            Assert.Equal($"SHA256:{Convert.ToBase64String(publicKeyHash).TrimEnd('=')}", (string?)sshKey["fingerprint"]);
        });
        Assert.Equal(sshKeys.Count, sshKeys.Select(sshKey => (string?)sshKey["fingerprint"]).Distinct().Count());
    }

    [Theory]
    [InlineData(CipherType.Login)]
    [InlineData(CipherType.Card)]
    [InlineData(CipherType.Identity)]
    [InlineData(CipherType.SecureNote)]
    [InlineData(CipherType.SSHKey)]
    [InlineData(CipherType.BankAccount)]
    [InlineData(CipherType.DriversLicense)]
    [InlineData(CipherType.Passport)]
    public void Compose_EachType_ReturnsACipherOfThatType(CipherType cipherType)
    {
        var cipher = Assert.Single(ComposeItems(cipherType, 1, TestKeys.NewOrganization()));

        Assert.Equal(cipherType, cipher.Type);
    }

    [Fact]
    public void SiteDomain_SmallVault_KeepsCompanyDomains()
    {
        var total = OnePassLoginLimit;
        var companies = Companies.All;

        Assert.All(Enumerable.Range(0, total), index =>
        {
            var company = companies[index % companies.Length];
            Assert.Equal(company.Domain, CipherComposer.SiteDomain(company, index, total, companies.Length));
        });
    }

    [Fact]
    public void SiteDomain_VaultPastOnePass_GivesSecondPassItsOwnDomains()
    {
        var companies = Companies.All;
        var company = companies[0];

        var domain = CipherComposer.SiteDomain(company, companies.Length, OnePassLoginLimit + 1, companies.Length);

        Assert.Equal($"{company.Domain.Split('.')[0]}-1.example", domain);
    }

    [Fact]
    public void Compose_OnePassVault_GivesEveryCompanyAUriBearingLogin()
    {
        // Logins pick their company by index % companies.Length, so the URI-bearing indices name the companies covered
        var total = OnePassLoginLimit;
        var companies = Companies.All;

        var companiesWithUris = ComposeItems(CipherType.Login, total, TestKeys.NewOrganization())
            .Select((cipher, index) => (cipher, index))
            .Where(login => JsonNode.Parse(login.cipher.Data)!.AsObject().ContainsKey(nameof(CipherLoginData.Uris)))
            .Select(login => login.index % companies.Length)
            .Distinct()
            .Count();

        Assert.Equal(companies.Length, companiesWithUris);
    }

    [Fact]
    public void Compose_LargeVault_SpreadsLoginsOverMoreSitesThanTheCompanyList()
    {
        const int total = 20_000;
        var organization = TestKeys.NewOrganization();
        using var vaultCryptoClient = CreateVaultCryptoClient(organization);

        var hosts = ComposeItems(CipherType.Login, total, organization)
            .Select(cipher => (string?)vaultCryptoClient.Decrypt(cipher)["login"]!["uris"]?.AsArray().FirstOrDefault()?["uri"])
            .OfType<string>()
            .Select(uri => new Uri(uri).Host)
            .Distinct()
            .Count();

        Assert.True(hosts > Companies.All.Length * 3, $"Expected more than {Companies.All.Length * 3} distinct sites; got {hosts}.");
    }

    [Fact]
    public void Compose_Logins_VeryWeakAndWeakDrawsUseThePool()
    {
        var passwords = DecryptPasswordsByDrawnStrength(1_000)
            .Where(login => login.Strength is PasswordStrength.VeryWeak or PasswordStrength.Weak)
            .ToList();

        Assert.NotEmpty(passwords);
        Assert.All(passwords, login => Assert.Contains(login.Password, Passwords.GetByStrength(login.Strength)));
    }

    [Fact]
    public void Compose_Logins_MostFairOrStrongerPasswordsAreUnique()
    {
        var passwords = DecryptPasswordsByDrawnStrength(1_000)
            .Where(login => login.Strength is not (PasswordStrength.VeryWeak or PasswordStrength.Weak))
            .Select(login => login.Password)
            .ToList();

        var generated = passwords.Where(password => !Passwords.All.Contains(password)).ToList();

        Assert.InRange(
            generated.Count,
            passwords.Count * (CipherComposer.UniquePasswordsPer100FairOrStronger - 10) / 100,
            passwords.Count * (CipherComposer.UniquePasswordsPer100FairOrStronger + 10) / 100);
        Assert.Equal(generated.Count, generated.Distinct().Count());
    }

    [Theory]
    [InlineData(PasswordStrength.Fair)]
    [InlineData(PasswordStrength.Strong)]
    [InlineData(PasswordStrength.VeryStrong)]
    public void UniquePasswordGenerator_SameSeedIndexAndTier_GivesSamePassword(PasswordStrength strength)
    {
        var first = new UniquePasswordGenerator(42);
        var second = new UniquePasswordGenerator(42);

        Assert.All(Enumerable.Range(0, 1_000), index =>
            Assert.Equal(first.GenerateByIndex(index, strength), second.GenerateByIndex(index, strength)));
    }

    [Theory]
    [InlineData(PasswordStrength.Fair)]
    [InlineData(PasswordStrength.Strong)]
    [InlineData(PasswordStrength.VeryStrong)]
    public void UniquePasswordGenerator_DifferentIndices_RarelyRepeat(PasswordStrength strength)
    {
        var generator = new UniquePasswordGenerator(42);
        var passwords = Enumerable.Range(0, 20_000).Select(index => generator.GenerateByIndex(index, strength));

        Assert.True(passwords.Distinct().Count() >= 19_900);
    }

    [Theory]
    [InlineData(PasswordStrength.Fair)]
    [InlineData(PasswordStrength.Strong)]
    [InlineData(PasswordStrength.VeryStrong)]
    public void UniquePasswordGenerator_DifferentSeeds_GiveDifferentPasswords(PasswordStrength strength)
    {
        var first = new UniquePasswordGenerator(1);
        var second = new UniquePasswordGenerator(2);

        var shared = Enumerable.Range(0, 1_000)
            .Count(index => first.GenerateByIndex(index, strength) == second.GenerateByIndex(index, strength));

        Assert.True(shared <= 10, $"Expected different orgs to get different passwords; {shared} of 1,000 matched.");
    }

    [Theory]
    [InlineData(PasswordStrength.Strong, 16, 3, 3)]
    [InlineData(PasswordStrength.VeryStrong, 22, 4, 5)]
    public void UniquePasswordGenerator_StrongAndVeryStrong_HalfArePassphrases(
        PasswordStrength strength, int randomLength, int minWords, int maxWords)
    {
        const string separators = "-.#@$";
        var generator = new UniquePasswordGenerator(42);
        var passwords = Enumerable.Range(0, 2_000).Select(index => generator.GenerateByIndex(index, strength)).ToList();

        var passphrases = passwords.Where(password => password.All(character => char.IsAsciiLetterLower(character) || separators.Contains(character))).ToList();
        var random = passwords.Except(passphrases).ToList();

        Assert.InRange(passphrases.Count, 900, 1_100);
        Assert.All(random, password => Assert.Equal(randomLength, password.Length));
        Assert.All(passphrases, password =>
        {
            var words = password.Split(separators.ToCharArray());
            Assert.InRange(words.Length, minWords, maxWords);
            Assert.All(words, word => Assert.Contains(word, PasswordWords.All));
            Assert.Single(password.Where(separators.Contains).Distinct());
        });
    }

    [Fact]
    public void PasswordWords_All_AreDistinctLowercaseLetters()
    {
        Assert.Equal(256, PasswordWords.All.Length);
        Assert.Equal(PasswordWords.All.Length, PasswordWords.All.Distinct().Count());
        Assert.All(PasswordWords.All, word => Assert.True(word.All(char.IsAsciiLetterLower), word));
    }

    [Fact]
    public void PasswordWords_All_CannotSpellAPooledPassphrase()
    {
        // A passphrase has at least 3 words, so single-word pool entries such as "monkey" cannot collide
        var spellable = Passwords.All
            .Select(password => (password, parts: password.Split('-', '.', '#', '@', '$')))
            .Where(entry => entry.parts.Length >= 3 && entry.parts.All(part => PasswordWords.All.Contains(part.ToLowerInvariant())))
            .Select(entry => entry.password);

        Assert.Empty(spellable);
    }

    [Fact]
    public void LoginNotesGenerator_NoteLengths_KeepTheirTierShares()
    {
        const int noteCount = CipherComposer.NotesPer100Logins;
        var generator = new LoginNotesGenerator(42);

        var lengths = Enumerable.Range(0, noteCount)
            .Select(rank => generator.GenerateByIndex(rank, rank, noteCount, "Engineering").Length)
            .ToList();

        // One note is 100 / noteCount points of share, so rounding to whole notes moves a share by at most half that
        var tolerance = 50.0 / noteCount;
        Assert.InRange(lengths.Count(length => length < 200) * 100.0 / noteCount, 70 - tolerance, 70 + tolerance);
        Assert.InRange(lengths.Count(length => length is >= 200 and < 1_800) * 100.0 / noteCount, 25 - tolerance, 25 + tolerance);
        Assert.InRange(lengths.Count(length => length >= 1_800) * 100.0 / noteCount, 5 - tolerance, 5 + tolerance);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void LoginNotesGenerator_NonPositiveRankCount_Throws(int rankCount)
    {
        var generator = new LoginNotesGenerator(42);

        Assert.Throws<ArgumentOutOfRangeException>(() => generator.GenerateByIndex(0, 0, rankCount, "Engineering"));
    }

    // The largest login count whose site target, total * AppsPer100Logins / 100 rounded down, still fits in one pass
    private static int OnePassLoginLimit => ((Companies.All.Length + 1) * 100 - 1) / CipherComposer.AppsPer100Logins;

    private static List<(PasswordStrength Strength, string Password)> DecryptPasswordsByDrawnStrength(int total)
    {
        var organization = TestKeys.NewOrganization();
        using var vaultCryptoClient = CreateVaultCryptoClient(organization);
        return ComposeItems(CipherType.Login, total, organization)
            .Select((cipher, index) => (cipher, index))
            .Select(login => (
                PasswordDistributions.Realistic.Select(login.index, total),
                (string)vaultCryptoClient.Decrypt(login.cipher)["login"]!["password"]!))
            .ToList();
    }

    private static VaultCryptoClient CreateVaultCryptoClient((Organization Organization, string OrganizationKey) owner) =>
        VaultCryptoClientFactory.CreateForOrganizationAsync(owner.Organization, owner.OrganizationKey).GetAwaiter().GetResult();

    private static List<Cipher> ComposeItems(
        CipherType cipherType, int total, (Organization Organization, string OrganizationKey) owner)
    {
        var generator = GeneratorContext.FromOptions(new OrganizationVaultOptions
        {
            Name = "Composer Test",
            Domain = "composer.example",
            Users = 0
        });
        using var vaultCryptoClient = CreateVaultCryptoClient(owner);

        return Enumerable.Range(0, total)
            .Select(index => CipherComposer.Compose(
                index, total, cipherType, vaultCryptoClient, Companies.All, generator, PasswordDistributions.Realistic,
                organizationId: owner.Organization.Id))
            .ToList();
    }

    private static PasswordStrength ClassifyStrength(string password)
    {
        if (Array.IndexOf(Passwords.VeryWeak, password) >= 0) return PasswordStrength.VeryWeak;
        if (Array.IndexOf(Passwords.Weak, password) >= 0) return PasswordStrength.Weak;
        if (Array.IndexOf(Passwords.Fair, password) >= 0) return PasswordStrength.Fair;
        if (Array.IndexOf(Passwords.Strong, password) >= 0) return PasswordStrength.Strong;
        if (Array.IndexOf(Passwords.VeryStrong, password) >= 0) return PasswordStrength.VeryStrong;
        throw new InvalidOperationException($"Password '{password}' not found in any strength bucket.");
    }
}
