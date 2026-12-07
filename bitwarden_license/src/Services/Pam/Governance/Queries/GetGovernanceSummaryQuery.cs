using Bit.Core;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Governance.Logic;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries.Interfaces;
using Bit.Services.Pam.Governance.Services;
using Bitwarden.Server.Sdk.Features;

namespace Bit.Services.Pam.Governance.Queries;

/// <inheritdoc cref="IGetGovernanceSummaryQuery"/>
public class GetGovernanceSummaryQuery : IGetGovernanceSummaryQuery
{
    private readonly IGovernanceInventoryLoader _inventoryLoader;
    private readonly IGovernanceSensitivityReader _sensitivityReader;
    private readonly IGovernanceRuleChangeReader _ruleChangeReader;
    private readonly IGovernanceAuditReader _auditReader;
    private readonly IAccessLeaseRepository _accessLeaseRepository;
    private readonly IAccessRequestRepository _accessRequestRepository;
    private readonly IPamRotationConfigRepository _rotationConfigRepository;
    private readonly IFeatureService _featureService;
    private readonly TimeProvider _timeProvider;

    public GetGovernanceSummaryQuery(
        IGovernanceInventoryLoader inventoryLoader,
        IGovernanceSensitivityReader sensitivityReader,
        IGovernanceRuleChangeReader ruleChangeReader,
        IGovernanceAuditReader auditReader,
        IAccessLeaseRepository accessLeaseRepository,
        IAccessRequestRepository accessRequestRepository,
        IPamRotationConfigRepository rotationConfigRepository,
        IFeatureService featureService,
        TimeProvider timeProvider)
    {
        _inventoryLoader = inventoryLoader;
        _sensitivityReader = sensitivityReader;
        _ruleChangeReader = ruleChangeReader;
        _auditReader = auditReader;
        _accessLeaseRepository = accessLeaseRepository;
        _accessRequestRepository = accessRequestRepository;
        _rotationConfigRepository = rotationConfigRepository;
        _featureService = featureService;
        _timeProvider = timeProvider;
    }

    public async Task<GovernanceSummary> GetAsync(Guid organizationId, DateTime? start, DateTime? end)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var (windowStart, windowEnd) = GovernanceWindow.Resolve(start, end, now);

        var inventory = await _inventoryLoader.LoadAsync(organizationId);

        var configsTask = _rotationConfigRepository.GetManyDetailsByOrganizationIdAsync(organizationId);
        var leasesTask = _accessLeaseRepository.GetManyActiveByCollectionIdsAsync(inventory.AllCollectionIds, now);
        var pendingTask = _accessRequestRepository.GetManyInboxPendingByCollectionIdsAsync(inventory.AllCollectionIds, now);
        var ruleChangesTask = ReadRuleChangesAsync(organizationId, windowStart, windowEnd);
        // The sensitivity read needs the configs, so it follows them rather than joining the fan-out.
        var configs = await configsTask;
        var sensitivityTask = _sensitivityReader.ReadAsync(organizationId, windowStart, windowEnd, configs);
        await Task.WhenAll(leasesTask, pendingTask, ruleChangesTask, sensitivityTask);

        var sensitive = sensitivityTask.Result;
        var coverage = GovernanceCoverageCalculator.Calculate(inventory, sensitive.CipherIds);

        return new GovernanceSummary(
            GeneratedDate: now,
            WindowStart: windowStart,
            WindowEnd: windowEnd,
            Coverage: coverage,
            CredentialAccessIncluded: sensitive.CredentialAccessIncluded,
            GatingGapCount: GatingGapFinder.Find(inventory).Count,
            Leases: SummarizeLeases(leasesTask.Result, now),
            Approvals: SummarizeApprovals(pendingTask.Result, now),
            // Rotation is entitled by the same flag that gates its endpoints.
            Rotation: _featureService.IsEnabled(FeatureFlagKeys.PamAccessConnector)
                ? GovernanceRotationCalculator.Calculate(configs, now)
                : null,
            RuleChanges: ruleChangesTask.Result is { } changes ? CountChanges(changes, windowStart, windowEnd) : null);
    }

    /// <summary>Null while the kill switch withdraws the trail the changes are read from.</summary>
    private async Task<GovernanceRuleChanges?> ReadRuleChangesAsync(Guid organizationId, DateTime since, DateTime until) =>
        _auditReader.IsAvailable ? await _ruleChangeReader.ReadAsync(organizationId, since, until) : null;

    private static GovernanceLeaseSummary SummarizeLeases(IEnumerable<AccessLease> leases, DateTime now)
    {
        var active = leases.Where(l => l.IsLive(now)).ToList();
        return new GovernanceLeaseSummary(
            active.Count,
            active.Count(l => l.NotAfter - now <= GovernanceThresholds.EndingSoon));
    }

    private static GovernanceApprovalSummary SummarizeApprovals(
        IEnumerable<AccessRequestDetails> pending, DateTime now)
    {
        // Extensions are applied on submission and are never awaiting an answer.
        var awaiting = pending.Where(r => r.ExtensionOfLeaseId is null).ToList();
        return new GovernanceApprovalSummary(
            awaiting.Count,
            awaiting.Count(r => now - r.CreationDate >= GovernanceThresholds.OverduePending),
            awaiting.Count == 0 ? null : awaiting.Min(r => r.CreationDate));
    }

    private static GovernanceRuleChangeCounts CountChanges(
        GovernanceRuleChanges changes, DateTime windowStart, DateTime windowEnd)
    {
        var inWindow = changes.All.Where(c => c.OccurredDate >= windowStart && c.OccurredDate <= windowEnd).ToList();
        return new GovernanceRuleChangeCounts(
            inWindow.Count(c => c.Kind == AccessAuditEventKind.RuleCreated),
            inWindow.Count(c => c.Kind == AccessAuditEventKind.RuleUpdated),
            inWindow.Count(c => c.Kind == AccessAuditEventKind.RuleDeleted),
            changes.Truncated);
    }
}
