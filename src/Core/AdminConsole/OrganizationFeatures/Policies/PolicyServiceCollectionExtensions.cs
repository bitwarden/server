using Bit.Core.AdminConsole.OrganizationFeatures.Policies.Enforcement.AutoConfirm;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.Implementations;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyEventHandlers;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyUpdateEvents;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyUpdateEvents.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PreAccess;
using Microsoft.Extensions.DependencyInjection;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Policies;

public static class PolicyServiceCollectionExtensions
{
    public static void AddPolicyServices(this IServiceCollection services)
    {
        services.AddScoped<ISavePolicyCommand, SavePolicyCommand>();
        services.AddScoped<IPolicyRequirementQuery, PolicyRequirementQuery>();
        services.AddScoped<IPolicyQuery, PolicyQuery>();
        services.AddScoped<IPreAccessEnforcerQuery, PreAccessEnforcerQuery>();
        services.AddScoped<IJoinOrganizationPolicyValidationService, JoinOrganizationPolicyValidationService>();
        services.AddScoped<IPolicyEventHandlerFactory, PolicyEventHandlerHandlerFactory>();

        services.AddScoped<IAutomaticUserConfirmationPolicyEnforcementHandler, AutomaticUserConfirmationPolicyEnforcementHandler>();
        services.AddScoped<IAutomaticUserConfirmationOrganizationPolicyComplianceHandler, AutomaticUserConfirmationOrganizationPolicyComplianceHandler>();

        services.AddPolicyRequirements();
        services.AddPolicyUpdateEvents();
    }

    private static void AddPolicyUpdateEvents(this IServiceCollection services)
    {
        services.AddScoped<IPolicyUpdateEvent, RequireSsoPolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, TwoFactorAuthenticationPolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, SingleOrgPolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, ResetPasswordPolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, MaximumVaultTimeoutPolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, FreeFamiliesForEnterprisePolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, OrganizationDataOwnershipPolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, UriMatchDefaultPolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, BlockClaimedDomainAccountCreationPolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, AutomaticUserConfirmationPolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, DisableSendSyncPolicyEvent>();
        services.AddScoped<IPolicyUpdateEvent, SendOptionsSyncPolicyEvent>();
        services.AddScoped<IPolicyUpdateEvent, SendControlsSyncPolicyEvent>();
        services.AddScoped<IPolicyUpdateEvent, OrganizationUserNotificationPolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, FillAssistPolicyEventHandler>();
        services.AddScoped<IPolicyUpdateEvent, AutotypeGaPolicyEventHandler>();
    }

    private static void AddPolicyRequirements(this IServiceCollection services)
    {
        services.AddScoped<IPolicyRequirementFactory<IPolicyRequirement>, DisableSendPolicyRequirementFactory>();
        services.AddScoped<IPolicyRequirementFactory<IPolicyRequirement>, SendOptionsPolicyRequirementFactory>();
        services.AddScoped<IPolicyRequirementFactory<IPolicyRequirement>, SendControlsPolicyRequirementFactory>();
        services.AddScoped<IPolicyRequirementFactory<IPolicyRequirement>, ResetPasswordPolicyRequirementFactory>();
        services.AddScoped<IPolicyRequirementFactory<IPolicyRequirement>, OrganizationDataOwnershipPolicyRequirementFactory>();
        services.AddScoped<IPolicyRequirementFactory<IPolicyRequirement>, RequireSsoPolicyRequirementFactory>();
        services.AddScoped<IPolicyRequirementFactory<IPolicyRequirement>, RequireTwoFactorPolicyRequirementFactory>();
        services.AddScoped<IPolicyRequirementFactory<IPolicyRequirement>, SingleOrganizationPolicyRequirementFactory>();
        services.AddScoped<IPolicyRequirementFactory<IPolicyRequirement>, AutomaticUserConfirmationPolicyRequirementFactory>();
        services.AddScoped<IPolicyRequirementFactory<IPolicyRequirement>, MasterPasswordPolicyRequirementFactory>();
    }
}
