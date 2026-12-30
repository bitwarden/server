using System.Text.Json;
using Bit.Core.AdminConsole.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;

namespace Bit.Seeder.Pipeline.Presets;

internal sealed class PoliciesRegistration : IPresetRegistration
{
    IEnumerable<string> IPresetRegistration.OrganizationOnlyFields(SeedPreset preset)
    {
        if (preset.Policies is not null)
        {
            yield return "policies";
        }
    }

    void IPresetRegistration.Validate(OrganizationPreset preset)
    {
        var policies = preset.Blocks.Policies;
        if (policies is null)
        {
            return;
        }

        if (policies.EnableAll is not null || policies.Except is not null)
        {
            throw preset.Rejected(
                "uses 'policies.enableAll'/'except', which are not supported. " +
                "List the policies in 'policies.enable' instead.");
        }

        var enabled = RequireDistinct(preset, preset.EnabledPolicies, "policies.enable");
        var disabled = RequireDistinct(preset, preset.ParsePolicyTypes(policies.Disable), "policies.disable");

        var both = enabled.Intersect(disabled).ToList();
        if (both.Count > 0)
        {
            throw preset.Rejected(
                $"lists {string.Join(", ", both)} in both 'policies.enable' and 'policies.disable'.");
        }

        var orphanData = preset.ParsePolicyTypes(policies.Data?.Keys).Except(enabled).Except(disabled).ToList();
        if (orphanData.Count > 0)
        {
            throw preset.Rejected(
                $"has 'policies.data' for {string.Join(", ", orphanData)}, " +
                "which is in neither 'policies.enable' nor 'policies.disable'.");
        }

        var missingSingleOrg = PolicyRules.FindMissingSingleOrg(enabled);
        if (missingSingleOrg.Count > 0)
        {
            throw preset.Rejected(
                $"enables {string.Join(", ", missingSingleOrg)} without singleOrg. " +
                "The server requires the Single Organization policy for these; add 'singleOrg' to 'policies.enable'.");
        }
    }

    /// <remarks>
    /// Data is re-serialized compact, as the server writes it. Keys stay camelCase because the server reads
    /// policy data with a camelCase, case-sensitive policy.
    /// </remarks>
    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        var policies = preset.Blocks.Policies;
        if (policies is null)
        {
            return;
        }

        var settings = policies.Data ?? [];
        var data = new Dictionary<PolicyType, string>();
        foreach (var (type, json) in preset.ParsePolicyTypes(settings.Keys).Zip(settings.Values))
        {
            data[type] = JsonSerializer.Serialize(json);
        }

        var rows = preset.EnabledPolicies.Select(type => (type, enabled: true))
            .Concat(preset.ParsePolicyTypes(policies.Disable).Select(type => (type, enabled: false)))
            .Select(p => (p.type, p.enabled, data.GetValueOrDefault(p.type)))
            .ToList();
        if (rows.Count > 0)
        {
            builder.AddPolicies(rows);
        }
    }

    /// <summary>
    /// A repeated policy would create two rows of one type and fail the (OrganizationId, Type) unique index at
    /// commit time.
    /// </summary>
    private static HashSet<PolicyType> RequireDistinct(
        OrganizationPreset preset, IReadOnlyList<PolicyType> types, string field)
    {
        var repeated = types.GroupBy(t => t).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (repeated.Count > 0)
        {
            throw preset.Rejected($"lists {string.Join(", ", repeated)} more than once in '{field}'.");
        }

        return types.ToHashSet();
    }
}
