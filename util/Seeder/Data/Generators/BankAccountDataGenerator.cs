using System.Globalization;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Models;
using Bogus;

namespace Bit.Seeder.Data.Generators;

internal sealed class BankAccountDataGenerator(int seed, GeographicRegion region = GeographicRegion.Global)
{
    private readonly ThreadLocal<Faker[]> _threadFakers =
        new(() => [.. region.ItemLocales.Select(locale => new Faker(locale))]);

    private readonly IReadOnlyList<string> _countries = region.ItemCountries;

    private static readonly string[] _accountTypes =
        ["checking", "savings", "certificateOfDeposit", "lineOfCredit", "investmentBrokerage", "moneyMarket", "other"];

    // Sixteenths add up to exactly 1 in float, so the last bucket is always reachable
    private static readonly float[] _accountTypeWeights = [0.375f, 0.3125f, 0.0625f, 0.0625f, 0.0625f, 0.0625f, 0.0625f];

    private static readonly Dictionary<string, string[]> _bankNames = new()
    {
        ["US"] = ["Cedar Valley Bank", "Harborline Savings", "Prairie Union Trust"],
        ["GB"] = ["Thamesgate Bank", "Wexmoor Savings"],
        ["DE"] = ["Rheinwald Bank", "Nordheide Kreditbank"],
        ["FR"] = ["Banque Montclaire", "Caisse Valombre"],
        ["ES"] = ["Banco Arenoso", "Caja Mirasierra"],
        ["IT"] = ["Banca Valmonte", "Cassa di Risparmio di Pietralba"],
        ["NL"] = ["Polderbank", "Zeeveld Bank"],
        ["AU"] = ["Wattle Coast Bank", "Southern Gum Credit Union"],
        ["IN"] = ["Deccan Plateau Bank", "Kaveri Cooperative Bank"],
        ["BR"] = ["Banco Serra Azul", "Banco Ipê Verde"],
        ["AE"] = ["Dune Crest Bank", "Creekside Emirates Bank"],
        ["SA"] = ["Najd Heritage Bank", "Red Sea Trust Bank"],
        ["EG"] = ["Nile Delta Bank", "Faiyum Commercial Bank"]
    };

    /// <summary>
    /// Generates a deterministic bank account based on index.
    /// </summary>
    internal BankAccountViewDto GenerateByIndex(int index)
    {
        var random = new Randomizer(ItemSeedMixer.Mix(seed, index));
        var faker = random.ArrayElement(_threadFakers.Value!);
        faker.Random = random;
        var country = _countries[index % _countries.Count];

        var bankName = faker.PickRandom(_bankNames[country]);
        var nameOnAccount = faker.Random.Bool() ? faker.Company.CompanyName() : faker.Name.FullName();
        var accountType = faker.Random.WeightedRandom(_accountTypes, _accountTypeWeights);
        var numbers = DrawNumbers(country, faker);

        return new BankAccountViewDto
        {
            BankName = bankName,
            NameOnAccount = nameOnAccount,
            AccountType = accountType,
            AccountNumber = numbers.AccountNumber,
            RoutingNumber = numbers.RoutingNumber,
            BranchNumber = numbers.BranchNumber,
            Iban = numbers.Iban,
            SwiftCode = $"{faker.Random.Replace("????")}{country}{faker.Random.Replace("?")}0",
            Pin = faker.Random.ReplaceNumbers("####"),
            BankContactPhone = faker.Phone.PhoneNumber()
        };
    }

    /// <summary>
    /// Draws the bank account numbers for the specified country using the provided faker.
    /// </summary>
    /// <remarks>
    /// IBAN countries fill the registry's BBAN pattern and slice the other fields out of it, so they always match the
    /// IBAN. Alphanumeric BBAN positions get digits.
    /// </remarks>
    private static BankNumbers DrawNumbers(string country, Faker faker)
    {
        switch (country)
        {
            case "US":
                return new BankNumbers(faker.Finance.RoutingNumber(), null, faker.Random.ReplaceNumbers("##########"), null);
            case "GB":
                {
                    var bban = faker.Random.Replace("????##############");
                    return FromBban(country, bban, account: 10..18) with { RoutingNumber = $"{bban[4..6]}-{bban[6..8]}-{bban[8..10]}" };
                }
            case "DE":
                return FromBban(country, faker.Random.Replace("##################"), account: 8..18);
            case "FR":
                return FromBban(country, faker.Random.Replace("#######################"), account: 10..21, branch: 5..10);
            case "ES":
                return FromBban(country, faker.Random.Replace("####################"), account: 10..20, branch: 4..8);
            case "IT":
                return FromBban(country, faker.Random.Replace("?######################"), account: 11..23, branch: 6..11);
            case "NL":
                return FromBban(country, faker.Random.Replace("????##########"), account: 4..14);
            case "AU":
                return new BankNumbers(faker.Random.ReplaceNumbers("###-###"), null, faker.Random.ReplaceNumbers("#########"), null);
            case "IN":
                return new BankNumbers(faker.Random.Replace("????0######"), null, faker.Random.ReplaceNumbers("############"), null);
            case "BR":
                return FromBban(country, faker.Random.Replace("#######################?#"), account: 13..23, branch: 8..13);
            case "AE":
                return FromBban(country, faker.Random.Replace("###################"), account: 3..19);
            case "SA":
                return FromBban(country, faker.Random.Replace("####################"), account: 2..20);
            case "EG":
                return FromBban(country, faker.Random.Replace("#########################"), account: 8..25, branch: 4..8);
            default:
                throw new ArgumentOutOfRangeException(nameof(country), country, null);
        }
    }

    private static BankNumbers FromBban(string country, string bban, Range account, Range? branch = null) =>
        new(null, branch is { } branchRange ? bban[branchRange] : null, bban[account], Iban(country, bban));

    private static string Iban(string country, string bban)
    {
        var remainder = 0;
        foreach (var character in $"{bban}{country}00")
        {
            var value = char.IsAsciiDigit(character) ? character - '0' : character - 'A' + 10;
            remainder = (remainder * (value < 10 ? 10 : 100) + value) % 97;
        }

        return $"{country}{(98 - remainder).ToString("D2", CultureInfo.InvariantCulture)}{bban}";
    }

    private readonly record struct BankNumbers(string? RoutingNumber, string? BranchNumber, string AccountNumber, string? Iban);
}
