using Bit.Pam.Models;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Services;

/// <summary>
/// Which items are sensitive: those with a rotation configuration, or with a credential-accessed audit event in the
/// window.
/// </summary>
public interface IGovernanceSensitivityReader
{
    Task<GovernanceSensitiveItems> ReadAsync(
        Guid organizationId, DateTime windowStart, DateTime windowEnd,
        IEnumerable<PamRotationConfigDetails> rotationConfigs);
}
