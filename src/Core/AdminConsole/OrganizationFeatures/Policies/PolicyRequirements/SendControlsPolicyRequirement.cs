using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.Tools.Enums;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;

/// <summary>
/// Policy requirements for the Send Controls policy.
/// Supersedes DisableSend and SendOptions
/// </summary>
public class SendControlsPolicyRequirement : IPolicyRequirement
{
    /// <summary>
    /// Indicates whether Send is disabled for the user. If true, the user should not be able to create or edit Sends.
    /// They may still delete existing Sends.
    /// </summary>
    public bool DisableSend { get; init; }

    /// <summary>
    /// Indicates whether the user is prohibited from hiding their email from the recipient of a Send.
    /// </summary>
    public bool DisableHideEmail { get; init; }

    /// <summary>
    /// Indicates the access control that a user must specify on their Sends.
    /// Across multiple organizations, the most restrictive value applies
    /// (<see cref="SendWhoCanAccessType.SpecificPeople"/> &gt; <see cref="SendWhoCanAccessType.PasswordProtected"/>
    /// &gt; <see cref="SendWhoCanAccessType.Any"/>). Null if no policy specifies it.
    /// </summary>
    public SendWhoCanAccessType? WhoCanAccess { get; init; }

    /// <summary>
    /// Indicates the domains the emails of an email-protected Send must use, as a comma-separated list.
    /// Across multiple organizations, this is the union of all specified domains: trimmed, lowercased,
    /// de-duplicated and sorted. Null if no policy specifies any domains.
    /// </summary>
    public string? AllowedDomains { get; init; }

    /// <summary>
    /// Indicates the types of Send that can be created: the intersection of the allowed types of every
    /// applicable policy. Null means no restriction. Empty means no type is allowed (and
    /// <see cref="DisableSend"/> is true).
    /// </summary>
    public SendType[]? AllowedSendTypes { get; init; }

    /// <summary>
    /// Indicates the maximum deletion date interval, in hours, that Sends must use.
    /// Across multiple organizations, the smallest specified value applies. Null if no policy specifies it.
    /// </summary>
    public int? DeletionHours { get; init; }
}

public class SendControlsPolicyRequirementFactory : BasePolicyRequirementFactory<SendControlsPolicyRequirement>
{
    public override PolicyType PolicyType => PolicyType.SendControls;

    public override SendControlsPolicyRequirement Create(IEnumerable<PolicyDetails> policyDetails)
    {
        return policyDetails
            .Select(p => p.GetDataModel<SendControlsPolicyData>())
            .Aggregate(
                new SendControlsPolicyRequirement(),
                (result, data) =>
                {
                    var allowedSendTypes = IntersectAllowedSendTypes(result.AllowedSendTypes, data.AllowedSendTypes);
                    return new SendControlsPolicyRequirement
                    {
                        // If the organizations' allowed Send types do not overlap, no Send type can be
                        // created, so Send is effectively disabled for the user.
                        DisableSend = result.DisableSend || data.DisableSend || allowedSendTypes is { Length: 0 },
                        DisableHideEmail = result.DisableHideEmail || data.DisableHideEmail,
                        WhoCanAccess = MostRestrictive(result.WhoCanAccess, data.WhoCanAccess),
                        AllowedDomains = UnionDomains(result.AllowedDomains, data.AllowedDomains),
                        AllowedSendTypes = allowedSendTypes,
                        DeletionHours = Minimum(result.DeletionHours, data.DeletionHours),
                    };
                });
    }

    // Relies on SendWhoCanAccessType being declared from least to most restrictive.
    private static SendWhoCanAccessType? MostRestrictive(SendWhoCanAccessType? a, SendWhoCanAccessType? b)
        => a.HasValue && b.HasValue ? (a.Value > b.Value ? a : b) : a ?? b;

    private static int? Minimum(int? a, int? b)
        => a.HasValue && b.HasValue ? Math.Min(a.Value, b.Value) : a ?? b;

    // Lowercased so the result is independent of policy order when organizations differ only in casing.
    private static string? UnionDomains(string? a, string? b)
    {
        var domains = new[] { a, b }
            .SelectMany(d => (d ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Select(d => d.ToLowerInvariant())
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();

        return domains.Length == 0 ? null : string.Join(", ", domains);
    }

    /// <summary>
    /// Combines two allowed Send type restrictions so that only types permitted by both remain.
    /// A null value means the policy does not restrict Send types and is ignored.
    /// An empty result means no Send type is permitted.
    /// </summary>
    private static SendType[]? IntersectAllowedSendTypes(SendType[]? current, SendType[]? next)
    {
        if (next == null)
        {
            return current;
        }

        var combined = current == null ? next.Distinct() : current.Intersect(next);
        return combined.Order().ToArray();
    }
}
