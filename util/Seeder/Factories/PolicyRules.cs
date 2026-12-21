using Bit.Core.AdminConsole.Enums;

namespace Bit.Seeder.Factories;

/// <summary>
/// Policy name parsing and the Single Organization dependency, shared by presets, scenes and the CLI.
/// </summary>
public static class PolicyRules
{
    /// <summary>
    /// Policies whose server event handlers list Single Organization in
    /// <c>IEnforceDependentPoliciesEvent.RequiredPolicies</c>.
    /// </summary>
    internal static IReadOnlySet<PolicyType> RequiresSingleOrg { get; } = new HashSet<PolicyType>
    {
        PolicyType.RequireSso,
        PolicyType.ResetPassword,
        PolicyType.MaximumVaultTimeout,
        PolicyType.UriMatchDefaults,
        PolicyType.AutomaticUserConfirmation,
        PolicyType.OrganizationUserNotification,
        PolicyType.FillAssist,
        PolicyType.AutotypeGaPolicy,
    };

    public static IReadOnlyList<string> ValidNames { get; } = Enum.GetNames<PolicyType>();

    /// <summary>
    /// Matches the name case-insensitively against <see cref="PolicyType"/> member names only, so a numeric
    /// string such as "5" is rejected rather than parsed as a raw value.
    /// </summary>
    public static bool TryParseName(string name, out PolicyType type)
    {
        type = default;
        var match = ValidNames.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        return match is not null && Enum.TryParse(match, out type);
    }

    /// <summary>
    /// Returns the enabled policies that need Single Organization when it is not enabled with them.
    /// </summary>
    public static IReadOnlyList<PolicyType> FindMissingSingleOrg(IReadOnlyCollection<PolicyType> enabled) =>
        enabled.Contains(PolicyType.SingleOrg) ? [] : enabled.Where(RequiresSingleOrg.Contains).ToList();
}
