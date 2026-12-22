using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.Utilities;

namespace Bit.Seeder.Factories;

internal static class PolicySeeder
{
    /// <summary>
    /// Creates a policy row. Null <paramref name="data"/> uses <see cref="DefaultData"/>.
    /// </summary>
    internal static Policy Create(Guid organizationId, PolicyType type, bool enabled, string? data = null) => new()
    {
        Id = CombGuid.Generate(),
        OrganizationId = organizationId,
        Type = type,
        Enabled = enabled,
        Data = data ?? DefaultData(type)
    };

    // Clients only run the personal-item transfer when enableIndividualItemsTransfer is true.
    internal static string? DefaultData(PolicyType type) => type switch
    {
        PolicyType.OrganizationDataOwnership => """{"enableIndividualItemsTransfer":true}""",
        _ => null,
    };
}
