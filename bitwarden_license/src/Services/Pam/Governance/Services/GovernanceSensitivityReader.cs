using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Services;

/// <inheritdoc cref="IGovernanceSensitivityReader"/>
/// <remarks>
/// The rotation half is exact. The credential-access half comes from the audit trail, so it is omitted while the kill
/// switch is on and is partial when the walk hits its cap; either way
/// <see cref="GovernanceSensitiveItems.CredentialAccessIncluded"/> is false and sensitivity is understated.
/// </remarks>
public class GovernanceSensitivityReader : IGovernanceSensitivityReader
{
    private static readonly AccessAuditEventKind[] _credentialAccessKinds = [AccessAuditEventKind.CredentialAccessed];

    private readonly IGovernanceAuditReader _auditReader;

    public GovernanceSensitivityReader(IGovernanceAuditReader auditReader)
    {
        _auditReader = auditReader;
    }

    public async Task<GovernanceSensitiveItems> ReadAsync(
        Guid organizationId, DateTime windowStart, DateTime windowEnd,
        IEnumerable<PamRotationConfigDetails> rotationConfigs)
    {
        var cipherIds = rotationConfigs.Select(c => c.CipherId).ToHashSet();

        if (!_auditReader.IsAvailable)
        {
            return new GovernanceSensitiveItems(cipherIds, CredentialAccessIncluded: false);
        }

        var walk = await _auditReader.ReadAsync(organizationId, windowStart, windowEnd, _credentialAccessKinds);
        foreach (var auditEvent in walk.Events)
        {
            if (auditEvent.CipherId is { } cipherId)
            {
                cipherIds.Add(cipherId);
            }
        }

        return new GovernanceSensitiveItems(cipherIds, CredentialAccessIncluded: !walk.Truncated);
    }
}
