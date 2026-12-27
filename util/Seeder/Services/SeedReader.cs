using System.Reflection;
using System.Text.Json;

namespace Bit.Seeder.Services;

/// <summary>
/// Reads seed data from embedded JSON resources shipped with the Seeder library.
/// </summary>
public sealed class SeedReader : ISeedReader
{
    private const string _resourcePrefix = "Bit.Seeder.Seeds.fixtures.";
    private const string _resourceSuffix = ".json";
    private const string _samplePrefix = "Bit.Seeder.Seeds.attachments.";

    private static readonly Assembly _assembly = typeof(SeedReader).Assembly;

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public T Read<T>(string seedName)
    {
        var resourceName = $"{_resourcePrefix}{seedName}{_resourceSuffix}";
        using var stream = _assembly.GetManifestResourceStream(resourceName);

        if (stream is null)
        {
            var available = string.Join(", ", ListAvailable());
            var message = $"Seed file '{seedName}' not found. Available seeds: {available}";
#if OSS
            message += ". The OSS build has no Secrets Manager projects and secrets.";
#endif
            throw new InvalidOperationException(message);
        }

        try
        {
            var result = JsonSerializer.Deserialize<T>(stream, _jsonOptions);

            if (result is null)
            {
                throw new InvalidOperationException(
                    $"Seed file '{seedName}' deserialized to null. The JSON may be empty or incompatible with type {typeof(T).Name}.");
            }

            return result;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"Failed to deserialize seed file '{seedName}' as {typeof(T).Name}: {ex.Message}", ex);
        }
    }

    public IReadOnlyList<string> ListAvailable()
    {
        return _assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(_resourcePrefix) && n.EndsWith(_resourceSuffix))
            .Select(n => n[_resourcePrefix.Length..^_resourceSuffix.Length])
            .OrderBy(n => n)
            .ToList();
    }

    public byte[] ReadBytes(string fileName)
    {
        var resourceName = $"{_samplePrefix}{fileName}";
        using var stream = _assembly.GetManifestResourceStream(resourceName);

        if (stream is null)
        {
            var available = string.Join(", ", ListAvailableSamples());
            throw new InvalidOperationException(
                $"Sample file '{fileName}' not found. Available samples: {available}");
        }

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private IReadOnlyList<string> ListAvailableSamples()
    {
        return _assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(_samplePrefix))
            .Select(n => n[_samplePrefix.Length..])
            .OrderBy(n => n)
            .ToList();
    }
}
