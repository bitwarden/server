using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyUpdateEvents.Interfaces;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyEventHandlers;

/// <summary>
/// Requires the Single organization policy for the Desktop app autofill policy, so only one
/// organization governs a member's desktop autofill settings (e.g. "Always ask before filling").
/// </summary>
public class AutotypeGaPolicyEventHandler : IEnforceDependentPoliciesEvent
{
    public PolicyType Type => PolicyType.AutotypeGaPolicy;
    public IEnumerable<PolicyType> RequiredPolicies => [PolicyType.SingleOrg];
}
