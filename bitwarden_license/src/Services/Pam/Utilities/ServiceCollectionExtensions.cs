using Bit.Core.Pam.AccessConnector.Commands;
using Bit.Core.Pam.AccessConnector.Queries;
using Bit.Core.Pam.Services;
using Bit.HttpExtensions;
using Bit.Services.Pam.AccessConnector;
using Bit.Services.Pam.AccessConnector.Api.Endpoints.Filters;
using Bit.Services.Pam.AccessConnector.Api.Endpoints.Handlers;
using Bit.Services.Pam.AccessConnector.Commands;
using Bit.Services.Pam.AccessConnector.Commands.Interfaces;
using Bit.Services.Pam.AccessConnector.Queries;
using Bit.Services.Pam.AccessConnector.Queries.Interfaces;
using Bit.Services.Pam.AccessConnector.Rotation.Api.Endpoints.Handlers;
using Bit.Services.Pam.Api.Endpoints;
using Bit.Services.Pam.Api.Endpoints.Handlers;
using Bit.Services.Pam.Engine;
using Bit.Services.Pam.Governance.Api.Endpoints.Handlers;
using Bit.Services.Pam.Governance.Queries;
using Bit.Services.Pam.Governance.Queries.Interfaces;
using Bit.Services.Pam.Governance.Services;
using Bit.Services.Pam.OrganizationFeatures.Commands;
using Bit.Services.Pam.OrganizationFeatures.Commands.Interfaces;
using Bit.Services.Pam.OrganizationFeatures.Queries;
using Bit.Services.Pam.OrganizationFeatures.Queries.Interfaces;
using Bit.Services.Pam.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bit.Services.Pam.Utilities;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPamServices(this IServiceCollection services)
    {
        services.AddScoped<LeaseEndpointsHandler>();
        services.AddScoped<AccessRequestEndpointsHandler>();
        services.AddScoped<AccessRuleEndpointsHandler>();
        services.AddScoped<CipherLeaseEndpointsHandler>();
        services.AddScoped<AuditEndpointsHandler>();
        services.AddScoped<GovernanceEndpointsHandler>();
        services.AddScoped<AccessConnectorEndpointsHandler>();
        services.AddScoped<TargetSystemEndpointsHandler>();
        services.AddScoped<RotationConfigEndpointsHandler>();
        services.AddScoped<RotationJobEndpointsHandler>();
        services.AddScoped<RotationAttemptEndpointsHandler>();

        // Must stay AddScoped, not TryAdd, to override AddBaseServices' UnrestrictedCipherLeaseGate and
        // NoopLeasingBypassAudit.
        services.AddScoped<ICipherLeaseGate, CipherLeaseGate>();
        services.AddScoped<ILeasingBypassAudit, LeasingBypassAudit>();

        // Pure and stateless, so a singleton is safe.
        services.AddSingleton<IAccessRuleEngine, AccessRuleEngine>();

        services.AddScoped<IGoverningRuleResolver, GoverningRuleResolver>();
        services.AddScoped<IGatingCollectionResolver, GatingCollectionResolver>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IAccessRuleValidator, AccessRuleValidator>();
        services.AddScoped<IAccessRuleWriteValidator, AccessRuleWriteValidator>();
        services.AddScoped<ICreateAccessRuleCommand, CreateAccessRuleCommand>();
        services.AddScoped<IUpdateAccessRuleCommand, UpdateAccessRuleCommand>();
        services.AddScoped<IDeleteAccessRuleCommand, DeleteAccessRuleCommand>();

        services.AddScoped<IAccessPreCheckQuery, AccessPreCheckQuery>();
        services.AddScoped<IGetCipherAccessStateQuery, GetCipherAccessStateQuery>();
        services.AddScoped<IGetAccessRequestDetailsQuery, GetAccessRequestDetailsQuery>();
        services.AddScoped<IListInboxRequestsQuery, ListInboxRequestsQuery>();
        services.AddScoped<IListInboxHistoryQuery, ListInboxHistoryQuery>();
        services.AddScoped<IListMyAccessRequestsQuery, ListMyAccessRequestsQuery>();
        services.AddScoped<IListActiveLeasesQuery, ListActiveLeasesQuery>();
        services.AddScoped<IListAccessAuditTrailQuery, ListAccessAuditTrailQuery>();
        services.AddScoped<IListAccessAuditItemsQuery, ListAccessAuditItemsQuery>();

        services.AddScoped<ISubmitAccessRequestCommand, SubmitAccessRequestCommand>();
        services.AddScoped<IDecideAccessRequestCommand, DecideAccessRequestCommand>();
        services.AddScoped<IActivateAccessRequestCommand, ActivateAccessRequestCommand>();
        services.AddScoped<ICancelAccessRequestCommand, CancelAccessRequestCommand>();
        services.AddScoped<IRequestLeaseExtensionCommand, RequestLeaseExtensionCommand>();
        services.AddScoped<IRevokeAccessLeaseCommand, RevokeAccessLeaseCommand>();

        services.AddScoped<IApproverCollectionAccessQuery, ApproverCollectionAccessQuery>();

        // Side channels the commands emit through.
        services.AddScoped<IApproverInboxNotifier, ApproverInboxNotifier>();
        services.AddScoped<IRequesterNotifier, RequesterNotifier>();
        services.TryAddScoped<IRuleMemberSyncNotifier, RuleMemberSyncNotifier>();
        services.AddScoped<IAccessAuditEventEmitter, AccessAuditEventEmitter>();

        services.TryAddScoped<IAccessMailNotifier, AccessMailNotifier>();
        services.TryAddScoped<IApproverMailNotifier, ApproverMailNotifier>();
        services.TryAddScoped<IRequesterMailNotifier, RequesterMailNotifier>();
        services.TryAddScoped<ILeaseRevokedMailNotifier, LeaseRevokedMailNotifier>();

        services.AddScoped<AccessConnectorHeartbeatEndpointFilter>();

        services.AddPamGovernanceServices();
        services.AddPamRotationServices();
        services.AddPamOpenApiEndpointDataSource();

        return services;
    }

    /// <summary>Registers the governance dashboard's reads.</summary>
    private static IServiceCollection AddPamGovernanceServices(this IServiceCollection services)
    {
        services.TryAddScoped<IGovernanceInventoryLoader, GovernanceInventoryLoader>();
        services.TryAddScoped<IGovernanceAuditReader, GovernanceAuditReader>();
        services.TryAddScoped<IGovernanceSensitivityReader, GovernanceSensitivityReader>();
        services.TryAddScoped<IGovernanceRuleChangeReader, GovernanceRuleChangeReader>();

        services.TryAddScoped<IGetGovernanceSummaryQuery, GetGovernanceSummaryQuery>();
        services.TryAddScoped<IListGovernanceCoverageQuery, ListGovernanceCoverageQuery>();
        services.TryAddScoped<IListGatingGapsQuery, ListGatingGapsQuery>();
        services.TryAddScoped<IGetGovernanceActivityQuery, GetGovernanceActivityQuery>();
        services.TryAddScoped<IListGovernanceRuleChangesQuery, ListGovernanceRuleChangesQuery>();

        return services;
    }

    /// <summary>
    /// Registers credential rotation. The host registers the sweep jobs (<c>AddPamJobServices</c>) and the
    /// repositories, and binds <c>PamRotationOptions</c>.
    /// </summary>
    private static IServiceCollection AddPamRotationServices(this IServiceCollection services)
    {
        // Stateless, so a singleton is safe.
        services.AddSingleton<IRotationScheduleCalculator, RotationScheduleCalculator>();

        services.AddScoped<IRegisterAccessConnectorCommand, RegisterAccessConnectorCommand>();
        services.AddScoped<ISetAccessConnectorStatusCommand, SetAccessConnectorStatusCommand>();
        services.AddScoped<IDeleteAccessConnectorCommand, DeleteAccessConnectorCommand>();
        services.AddScoped<IAssignAccessConnectorToTargetCommand, AssignAccessConnectorToTargetCommand>();
        services.AddScoped<IUnassignAccessConnectorFromTargetCommand, UnassignAccessConnectorFromTargetCommand>();
        services.AddScoped<IRegisterTargetSystemCommand, RegisterTargetSystemCommand>();
        services.AddScoped<ISetTargetSystemStatusCommand, SetTargetSystemStatusCommand>();
        services.AddScoped<IUpdateTargetSystemCommand, UpdateTargetSystemCommand>();
        services.AddScoped<IDeleteTargetSystemCommand, DeleteTargetSystemCommand>();
        services.AddScoped<ICreateRotationConfigCommand, CreateRotationConfigCommand>();
        services.AddScoped<IUpdateRotationConfigCommand, UpdateRotationConfigCommand>();
        services.AddScoped<IPauseRotationCommand, PauseRotationCommand>();
        services.AddScoped<IResumeRotationCommand, ResumeRotationCommand>();
        services.AddScoped<IDeleteRotationConfigCommand, DeleteRotationConfigCommand>();
        services.AddScoped<ITriggerRotationCommand, TriggerRotationCommand>();
        services.AddScoped<IRecordManualRotationCommand, RecordManualRotationCommand>();

        services.AddScoped<IOfferRotationCommand, OfferRotationCommand>();
        services.AddScoped<IHandleAccessGrantEndedCommand, HandleAccessGrantEndedCommand>();
        services.AddScoped<IClaimRotationJobCommand, ClaimRotationJobCommand>();
        services.AddScoped<IReportRotationSucceededCommand, ReportRotationSucceededCommand>();
        services.AddScoped<IReportRotationFailedCommand, ReportRotationFailedCommand>();
        services.AddScoped<ISubmitCipherUpdateCommand, SubmitCipherUpdateCommand>();

        services.AddScoped<IGetRotationConfigDetailsQuery, GetRotationConfigDetailsQuery>();
        services.AddScoped<IListAccessConnectorsQuery, ListAccessConnectorsQuery>();
        services.AddScoped<IGetAccessConnectorDetailsQuery, GetAccessConnectorDetailsQuery>();
        services.AddScoped<IGetRotationCipherQuery, GetRotationCipherQuery>();
        services.AddScoped<ICanEditRotationCiphersQuery, CanEditRotationCiphersQuery>();

        return services;
    }

    /// <summary>
    /// Exposes the PAM endpoints to the offline OpenAPI generator (<c>dotnet swagger tofile</c>), which never runs the
    /// <c>Configure</c> pipeline that maps them.
    /// </summary>
    private static IServiceCollection AddPamOpenApiEndpointDataSource(this IServiceCollection services)
        => services.AddOpenApiEndpointDataSource(endpoints => endpoints.MapPamEndpoints());
}
