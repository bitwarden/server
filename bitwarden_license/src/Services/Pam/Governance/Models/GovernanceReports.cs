using Bit.Pam.Enums;

namespace Bit.Services.Pam.Governance.Models;

public record GovernanceRuleChange(Guid RuleId, AccessAuditEventKind Kind, DateTime OccurredDate);

public record GovernanceRuleChanges(IReadOnlyList<GovernanceRuleChange> All, bool Truncated);
