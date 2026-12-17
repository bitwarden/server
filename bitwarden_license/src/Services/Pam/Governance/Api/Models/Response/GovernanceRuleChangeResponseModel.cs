using Bit.HttpExtensions;
using Bit.Services.Pam.Api.Models.Response;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Api.Models.Response;

/// <summary>A rule created, updated or deleted. Ids, kind and date only; never who made the change.</summary>
public class GovernanceRuleChangeResponseModel : ResponseModel
{
    public GovernanceRuleChangeResponseModel(GovernanceRuleChange change)
        : base("governanceRuleChange")
    {
        ArgumentNullException.ThrowIfNull(change);

        RuleId = change.RuleId;
        Kind = AccessAuditEventKindNames.From(change.Kind);
        Date = change.OccurredDate.AsUtc();
    }

    public Guid RuleId { get; }

    /// <summary>One of <c>ruleCreated</c>, <c>ruleUpdated</c>, <c>ruleDeleted</c>.</summary>
    public string Kind { get; }

    public DateTime Date { get; }
}

/// <summary>The rule-change list, with whether the audit read was cut short.</summary>
public class GovernanceRuleChangeListResponseModel : GovernanceListResponseModel<GovernanceRuleChangeResponseModel>
{
    public GovernanceRuleChangeListResponseModel(
        IEnumerable<GovernanceRuleChangeResponseModel> data, int totalCount, string? continuationToken, bool truncated)
        : base(data, totalCount, continuationToken)
    {
        Truncated = truncated;
    }

    /// <summary>True when the audit read hit its cap, so older changes in the range are missing.</summary>
    public bool Truncated { get; }
}
