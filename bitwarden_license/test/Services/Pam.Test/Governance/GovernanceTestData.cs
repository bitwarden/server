using Bit.Pam.Models;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Test.Governance;

/// <summary>Hand-built governance inputs, so the logic tests read as scenarios.</summary>
internal static class GovernanceTestData
{
    public static Guid Id(byte n) => new(n, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public static AccessRuleDetails Rule(byte id, bool enabled, params byte[] collections) => new()
    {
        Id = Id(id),
        Name = $"rule-{id}",
        Enabled = enabled,
        CollectionIds = collections.Select(Id).ToList(),
    };

    /// <summary>
    /// An inventory over the given shared collections. <paramref name="ciphers"/> maps an item id to the collection ids
    /// it sits in, which may include collections that are not shared, such as default user collections.
    /// </summary>
    public static GovernanceInventory Inventory(
        IEnumerable<AccessRuleDetails> rules,
        IEnumerable<byte> sharedCollections,
        Dictionary<byte, byte[]> ciphers) =>
        new(
            sharedCollections.Select(Id).ToHashSet(),
            rules.ToList(),
            ciphers.ToDictionary(c => Id(c.Key), c => (IReadOnlyList<Guid>)c.Value.Select(Id).ToList()));
}
