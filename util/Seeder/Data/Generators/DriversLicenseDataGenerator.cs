using Bit.Seeder.Data.Enums;
using Bit.Seeder.Data.Static;
using Bit.Seeder.Models;
using Bogus;

namespace Bit.Seeder.Data.Generators;

internal sealed class DriversLicenseDataGenerator(int seed, GeographicRegion region = GeographicRegion.Global)
{
    private const int _validityYears = 8;

    private readonly ThreadLocal<Faker[]> _threadFakers =
        new(() => [.. region.ItemLocales.Select(locale => new Faker(locale))]);

    private readonly IReadOnlyList<string> _countries = region.ItemCountries;

    /// <summary>
    /// Generates a deterministic driver's license based on index.
    /// </summary>
    internal DriversLicenseViewDto GenerateByIndex(int index)
    {
        var random = new Randomizer(ItemSeedMixer.Mix(seed, index));
        var faker = random.ArrayElement(_threadFakers.Value!);
        faker.Random = random;
        var countryName = Countries.Names[_countries[index % _countries.Count]];

        var firstName = faker.Name.FirstName();
        var middleName = index % 3 == 0 ? faker.Name.FirstName() : null;
        var lastName = faker.Name.LastName();
        var (dateOfBirth, issueDate, expirationDate) = DocumentDates.Generate(faker.Random, _validityYears);

        return new DriversLicenseViewDto
        {
            FirstName = firstName,
            MiddleName = middleName,
            LastName = lastName,
            DateOfBirth = dateOfBirth,
            LicenseNumber = $"{faker.Random.Replace("?")}{faker.Random.ReplaceNumbers(new string('#', faker.Random.Int(9, 11)))}",
            IssuingCountry = countryName,
            IssueDate = issueDate,
            ExpirationDate = expirationDate
        };
    }
}
