using Bit.Core.AdminConsole.Enums.Provider;

namespace Bit.Seeder.Options;

/// <summary>
/// Parses the provider type names that the provider command and provider presets accept.
/// </summary>
public static class ProviderTypeParser
{
    /// <exception cref="ArgumentException">The name is not msp, business-unit or reseller.</exception>
    public static ProviderType Parse(string type) => type.ToLowerInvariant() switch
    {
        "msp" => ProviderType.Msp,
        "business-unit" => ProviderType.BusinessUnit,
        "reseller" => ProviderType.Reseller,
        _ => throw new ArgumentException($"Unknown provider type '{type}'. Use: msp, business-unit, or reseller")
    };
}
