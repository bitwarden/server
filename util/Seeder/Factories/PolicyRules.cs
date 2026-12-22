using Bit.Core.AdminConsole.Entities;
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

    /// <summary>
    /// Returns the policies in an order they can be turned on. Single Organization comes first when one of
    /// them needs it, and is added if it is not listed.
    /// </summary>
    internal static IReadOnlyList<PolicyType> WithSingleOrg(IReadOnlyCollection<PolicyType> types) =>
        types.Any(RequiresSingleOrg.Contains)
            ? [PolicyType.SingleOrg, .. types.Where(t => t != PolicyType.SingleOrg)]
            : [.. types];

    /// <summary>
    /// Throws when setting the policy would leave a policy that needs Single Organization enabled without it.
    /// </summary>
    /// <param name="type">The policy to set</param>
    /// <param name="enabled">Whether the policy is being turned on or off</param>
    /// <param name="existing">The organization's current policies</param>
    /// <exception cref="InvalidOperationException">Thrown when the type is undefined or the dependency is not met</exception>
    internal static void EnsureCanSet(PolicyType type, bool enabled, IReadOnlyCollection<Policy> existing)
    {
        if (!Enum.IsDefined(type))
        {
            throw new InvalidOperationException($"{type} is not a PolicyType value.");
        }

        var enabledTypes = existing.Where(p => p.Enabled).Select(p => p.Type).ToHashSet();

        if (enabled && RequiresSingleOrg.Contains(type) && !enabledTypes.Contains(PolicyType.SingleOrg))
        {
            throw new InvalidOperationException(
                $"Policy {type} requires the SingleOrg policy. Turn on SingleOrg first.");
        }

        if (!enabled && type == PolicyType.SingleOrg)
        {
            var dependents = enabledTypes.Where(RequiresSingleOrg.Contains).ToList();
            if (dependents.Count > 0)
            {
                throw new InvalidOperationException(
                    $"SingleOrg is required by {string.Join(", ", dependents)}. Turn those policies off first.");
            }
        }
    }
}
