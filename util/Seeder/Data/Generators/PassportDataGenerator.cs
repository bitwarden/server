using Bit.Seeder.Data.Enums;
using Bit.Seeder.Data.Static;
using Bit.Seeder.Models;
using Bogus;

namespace Bit.Seeder.Data.Generators;

internal sealed class PassportDataGenerator(int seed, GeographicRegion region = GeographicRegion.Global)
{
    private const int _validityYears = 10;

    private readonly ThreadLocal<Faker[]> _threadFakers =
        new(() => [.. region.ItemLocales.Select(locale => new Faker(locale))]);

    private readonly IReadOnlyList<string> _countries = region.ItemCountries;

    /// <summary>
    /// Generates a deterministic passport based on index.
    /// </summary>
    internal PassportViewDto GenerateByIndex(int index)
    {
        var random = new Randomizer(ItemSeedMixer.Mix(seed, index));
        var faker = random.ArrayElement(_threadFakers.Value!);
        faker.Random = random;
        var countryName = Countries.Names[_countries[index % _countries.Count]];

        var givenName = faker.Name.FirstName();
        var surname = faker.Name.LastName();
        var (dateOfBirth, issueDate, expirationDate) = DocumentDates.Generate(faker.Random, _validityYears);

        return new PassportViewDto
        {
            Surname = surname,
            GivenName = givenName,
            DateOfBirth = dateOfBirth,
            BirthPlace = faker.Address.City(),
            Nationality = countryName,
            PassportNumber = $"{faker.Random.Replace("??")}{faker.Random.String2(9, "123456789")}{faker.Random.Replace("?")}",
            PassportType = "P",
            IssuingCountry = countryName,
            IssueDate = issueDate,
            ExpirationDate = expirationDate
        };
    }
}
