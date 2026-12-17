using Bit.Core;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bitwarden.Server.Sdk.Features;

namespace Bit.Services.Pam.Governance.Services;

/// <inheritdoc cref="IGovernanceAuditReader"/>
public class GovernanceAuditReader : IGovernanceAuditReader
{
    public const int PageSize = 500;
    public const int MaxPages = 20;
    public const int MaxEvents = PageSize * MaxPages;

    private readonly IAccessAuditEventRepository _accessAuditEventRepository;
    private readonly IFeatureService _featureService;

    public GovernanceAuditReader(IAccessAuditEventRepository accessAuditEventRepository, IFeatureService featureService)
    {
        _accessAuditEventRepository = accessAuditEventRepository;
        _featureService = featureService;
    }

    public bool IsAvailable => !_featureService.IsEnabled(FeatureFlagKeys.PamDisableSqlAuditLogging);

    public async Task<GovernanceAuditWalk> ReadAsync(
        Guid organizationId, DateTime since, DateTime until, IReadOnlyCollection<AccessAuditEventKind> kinds)
    {
        var events = new List<AccessAuditEvent>();
        AccessAuditEventCursor? before = null;

        for (var page = 0; page < MaxPages; page++)
        {
            var rows = await _accessAuditEventRepository.GetPageByOrganizationIdAsync(organizationId,
                new AccessAuditTrailFilter
                {
                    Since = since,
                    Until = until,
                    PageSize = PageSize,
                    Kinds = kinds,
                    Before = before,
                });

            events.AddRange(rows);

            // A short page has reached the end of the range.
            if (rows.Count < PageSize)
            {
                return new GovernanceAuditWalk(events, Truncated: false);
            }

            var last = rows.Last();
            before = new AccessAuditEventCursor(last.OccurredDate, last.Id);
        }

        return new GovernanceAuditWalk(events, Truncated: true);
    }
}
