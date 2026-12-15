using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Data.Generators;
using Bit.Seeder.Models;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Data;

public class BankAccountDataGeneratorTests
{
    private const int _seed = 42;

    // IBAN lengths from the IBAN formats by country table on Wikipedia's International Bank Account Number page
    private static readonly Dictionary<string, int> _ibanLengths = new()
    {
        ["GB"] = 22,
        ["DE"] = 22,
        ["FR"] = 27,
        ["ES"] = 24,
        ["IT"] = 27,
        ["NL"] = 18,
        ["BR"] = 29,
        ["AE"] = 23,
        ["SA"] = 24,
        ["EG"] = 29
    };

    // Positions of the account number and branch code within the IBAN, from the same table's IBAN fields column
    private static readonly Dictionary<string, (Range Account, Range? Branch)> _ibanOffsets = new()
    {
        ["GB"] = (14..22, null),
        ["DE"] = (12..22, null),
        ["FR"] = (14..25, 9..14),
        ["ES"] = (14..24, 8..12),
        ["IT"] = (15..27, 10..15),
        ["NL"] = (8..18, null),
        ["BR"] = (17..27, 12..17),
        ["AE"] = (7..23, null),
        ["SA"] = (6..24, null),
        ["EG"] = (12..29, 8..12)
    };

    private static readonly string[] _globalCountries =
        ["US", "GB", "AU", "US", "DE", "IN", "US", "FR", "BR", "US", "ES", "AE", "US", "IT", "SA", "US", "NL", "EG"];

    [Fact]
    public void GenerateByIndex_IbanCountries_IbanHasRegistryLengthAndPassesMod97()
    {
        var ibans = Generate(GeographicRegion.Global, 180).Select(account => account.Iban).OfType<string>().ToList();

        Assert.Equal(_ibanLengths.Keys.Order(), ibans.Select(iban => iban[..2]).Distinct().Order());
        Assert.All(ibans, iban =>
        {
            Assert.Equal(_ibanLengths[iban[..2]], iban.Length);
            Assert.Equal(1, Mod97(iban));
        });
    }

    [Fact]
    public void GenerateByIndex_IbanCountries_AccountAndBranchSitAtRegistryOffsets()
    {
        var accounts = Generate(GeographicRegion.Global, 180).Where(account => account.Iban is not null).ToList();

        Assert.All(accounts, account =>
        {
            var (accountRange, branchRange) = _ibanOffsets[account.Iban![..2]];
            Assert.Equal(account.Iban[accountRange], account.AccountNumber);
            Assert.Equal(branchRange is { } range ? account.Iban[range] : null, account.BranchNumber);
        });
    }

    [Fact]
    public void GenerateByIndex_NorthAmerica_GivesAbaRoutingNumberAndNoIban()
    {
        var accounts = Generate(GeographicRegion.NorthAmerica, 100);

        Assert.All(accounts, account =>
        {
            Assert.Matches("^[0-9]{9}$", account.RoutingNumber);
            Assert.Equal(0, AbaChecksum(account.RoutingNumber!) % 10);
            Assert.Null(account.Iban);
        });
    }

    [Theory]
    [InlineData(GeographicRegion.NorthAmerica, "US")]
    [InlineData(GeographicRegion.Europe, "DE ES FR GB IT NL")]
    [InlineData(GeographicRegion.AsiaPacific, "AU IN")]
    [InlineData(GeographicRegion.LatinAmerica, "BR")]
    [InlineData(GeographicRegion.MiddleEast, "AE SA")]
    [InlineData(GeographicRegion.Africa, "EG")]
    [InlineData(GeographicRegion.Global, "AE AU BR DE EG ES FR GB IN IT NL SA US")]
    public void GenerateByIndex_Region_GivesOnlyItsOwnCountries(GeographicRegion region, string expectedCountries)
    {
        var countries = Generate(region, 36).Select(account => account.SwiftCode![4..6]).Distinct().Order();

        Assert.Equal(expectedCountries, string.Join(' ', countries));
    }

    [Fact]
    public void GenerateByIndex_AccountType_CoversExactlyTheSevenClientValues()
    {
        var accountTypes = Generate(GeographicRegion.Global, 500).Select(account => account.AccountType).Distinct().Order();

        Assert.Equal(
            "certificateOfDeposit checking investmentBrokerage lineOfCredit moneyMarket other savings",
            string.Join(' ', accountTypes));
    }

    [Fact]
    public void GenerateByIndex_SwiftCode_IsATestBicForTheAccountCountry()
    {
        var accounts = Generate(GeographicRegion.Global, _globalCountries.Length);

        Assert.All(accounts.Zip(_globalCountries), pair =>
            Assert.Matches($"^[A-Z]{{4}}{pair.Second}[A-Z]0$", pair.First.SwiftCode));
    }

    [Fact]
    public void GenerateByIndex_Global_GivesArabicAndCjkNamesOnAccount()
    {
        var names = Generate(GeographicRegion.Global, 200).Select(account => account.NameOnAccount!).ToList();

        Assert.Contains(names, name => Regex.IsMatch(name, @"[\u0600-\u06FF]"));
        Assert.Contains(names, name => Regex.IsMatch(name, @"[\p{IsCJKUnifiedIdeographs}\p{IsHangulSyllables}\p{IsHiragana}\p{IsKatakana}]"));
    }

    private static List<BankAccountViewDto> Generate(GeographicRegion region, int count)
    {
        var generator = new BankAccountDataGenerator(_seed, region);
        return Enumerable.Range(0, count).Select(generator.GenerateByIndex).ToList();
    }

    // Moves the first four characters to the end, replaces each letter with its number (A = 10 ... Z = 35) and reads
    // the result as one integer
    private static int Mod97(string iban)
    {
        var digits = string.Concat((iban[4..] + iban[..4]).Select(character => char.IsAsciiDigit(character)
            ? character.ToString()
            : (character - 'A' + 10).ToString(CultureInfo.InvariantCulture)));

        return (int)(BigInteger.Parse(digits, CultureInfo.InvariantCulture) % 97);
    }

    private static int AbaChecksum(string routingNumber)
    {
        int[] weights = [3, 7, 1, 3, 7, 1, 3, 7, 1];
        return routingNumber.Select((digit, position) => (digit - '0') * weights[position]).Sum();
    }
}
