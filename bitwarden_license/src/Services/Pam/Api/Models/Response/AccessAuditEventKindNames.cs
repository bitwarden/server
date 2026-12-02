using Bit.Pam.Enums;

namespace Bit.Services.Pam.Api.Models.Response;

/// <summary>
/// Maps <see cref="AccessAuditEventKind"/> to the string names used on the wire.
/// </summary>
public static class AccessAuditEventKindNames
{
    public const string RequestSubmitted = "requestSubmitted";
    public const string RequestApproved = "requestApproved";
    public const string RequestDenied = "requestDenied";
    public const string RequestCancelled = "requestCancelled";
    public const string RequestExpiredUnanswered = "requestExpiredUnanswered";
    public const string RequestExpiredUnactivated = "requestExpiredUnactivated";
    public const string RequestSubmissionRejected = "requestSubmissionRejected";
    public const string LeaseActivated = "leaseActivated";
    public const string LeaseActivationRejected = "leaseActivationRejected";
    public const string LeaseExtended = "leaseExtended";
    public const string LeaseRevoked = "leaseRevoked";
    public const string LeaseExpired = "leaseExpired";
    public const string LeaseEndedByRequestor = "leaseEndedByRequestor";
    public const string CredentialAccessed = "credentialAccessed";
    public const string CredentialAccessDenied = "credentialAccessDenied";
    public const string CredentialUngated = "credentialUngated";
    public const string VaultExported = "vaultExported";
    public const string RuleCreated = "ruleCreated";
    public const string RuleUpdated = "ruleUpdated";
    public const string RuleDeleted = "ruleDeleted";
    public const string LeasingKillSwitchTriggered = "leasingKillSwitchTriggered";
    public const string LeasingFreezeEnabled = "leasingFreezeEnabled";
    public const string LeasingFreezeLifted = "leasingFreezeLifted";
    public const string RotationConfigCreated = "rotationConfigCreated";
    public const string RotationSettingsUpdated = "rotationSettingsUpdated";
    public const string RotationAccountUpdated = "rotationAccountUpdated";
    public const string RotationPaused = "rotationPaused";
    public const string RotationResumed = "rotationResumed";
    public const string RotationConfigDeleted = "rotationConfigDeleted";
    public const string RotationOffered = "rotationOffered";
    public const string RotationDispatched = "rotationDispatched";
    public const string RotationSucceeded = "rotationSucceeded";
    public const string RotationAttemptFailed = "rotationAttemptFailed";
    public const string RotationFailed = "rotationFailed";
    public const string RotationJobReleased = "rotationJobReleased";
    public const string RotationJobTimedOut = "rotationJobTimedOut";
    public const string RotationCipherWriteRejected = "rotationCipherWriteRejected";
    public const string RotationReportRejected = "rotationReportRejected";
    public const string ManualRotationDue = "manualRotationDue";
    public const string ManualRotationRecorded = "manualRotationRecorded";
    public const string RotationConfigUpdated = "rotationConfigUpdated";
    public const string AccessConnectorRegistered = "accessConnectorRegistered";
    public const string AccessConnectorRevoked = "accessConnectorRevoked";
    public const string AccessConnectorDisabled = "accessConnectorDisabled";
    public const string AccessConnectorEnabled = "accessConnectorEnabled";
    public const string AccessConnectorDeleted = "accessConnectorDeleted";
    public const string AccessConnectorAssignedToTarget = "accessConnectorAssignedToTarget";
    public const string AccessConnectorUnassignedFromTarget = "accessConnectorUnassignedFromTarget";
    public const string TargetSystemRegistered = "targetSystemRegistered";
    public const string TargetSystemDisabled = "targetSystemDisabled";
    public const string TargetSystemEnabled = "targetSystemEnabled";
    public const string TargetSystemRenamed = "targetSystemRenamed";
    public const string TargetSystemPolicyUpdated = "targetSystemPolicyUpdated";
    public const string TargetSystemDeleted = "targetSystemDeleted";
    public const string TargetSystemUpdated = "targetSystemUpdated";

    public static string From(AccessAuditEventKind kind) => kind switch
    {
        AccessAuditEventKind.RequestSubmitted => RequestSubmitted,
        AccessAuditEventKind.RequestApproved => RequestApproved,
        AccessAuditEventKind.RequestDenied => RequestDenied,
        AccessAuditEventKind.RequestCancelled => RequestCancelled,
        AccessAuditEventKind.RequestExpiredUnanswered => RequestExpiredUnanswered,
        AccessAuditEventKind.RequestExpiredUnactivated => RequestExpiredUnactivated,
        AccessAuditEventKind.RequestSubmissionRejected => RequestSubmissionRejected,
        AccessAuditEventKind.LeaseActivated => LeaseActivated,
        AccessAuditEventKind.LeaseActivationRejected => LeaseActivationRejected,
        AccessAuditEventKind.LeaseExtended => LeaseExtended,
        AccessAuditEventKind.LeaseRevoked => LeaseRevoked,
        AccessAuditEventKind.LeaseExpired => LeaseExpired,
        AccessAuditEventKind.LeaseEndedByRequestor => LeaseEndedByRequestor,
        AccessAuditEventKind.CredentialAccessed => CredentialAccessed,
        AccessAuditEventKind.CredentialAccessDenied => CredentialAccessDenied,
        AccessAuditEventKind.CredentialUngated => CredentialUngated,
        AccessAuditEventKind.VaultExported => VaultExported,
        AccessAuditEventKind.RuleCreated => RuleCreated,
        AccessAuditEventKind.RuleUpdated => RuleUpdated,
        AccessAuditEventKind.RuleDeleted => RuleDeleted,
        AccessAuditEventKind.LeasingKillSwitchTriggered => LeasingKillSwitchTriggered,
        AccessAuditEventKind.LeasingFreezeEnabled => LeasingFreezeEnabled,
        AccessAuditEventKind.LeasingFreezeLifted => LeasingFreezeLifted,
        AccessAuditEventKind.RotationConfigCreated => RotationConfigCreated,
        AccessAuditEventKind.RotationSettingsUpdated => RotationSettingsUpdated,
        AccessAuditEventKind.RotationAccountUpdated => RotationAccountUpdated,
        AccessAuditEventKind.RotationPaused => RotationPaused,
        AccessAuditEventKind.RotationResumed => RotationResumed,
        AccessAuditEventKind.RotationConfigDeleted => RotationConfigDeleted,
        AccessAuditEventKind.RotationOffered => RotationOffered,
        AccessAuditEventKind.RotationDispatched => RotationDispatched,
        AccessAuditEventKind.RotationSucceeded => RotationSucceeded,
        AccessAuditEventKind.RotationAttemptFailed => RotationAttemptFailed,
        AccessAuditEventKind.RotationFailed => RotationFailed,
        AccessAuditEventKind.RotationJobReleased => RotationJobReleased,
        AccessAuditEventKind.RotationJobTimedOut => RotationJobTimedOut,
        AccessAuditEventKind.RotationCipherWriteRejected => RotationCipherWriteRejected,
        AccessAuditEventKind.RotationReportRejected => RotationReportRejected,
        AccessAuditEventKind.ManualRotationDue => ManualRotationDue,
        AccessAuditEventKind.ManualRotationRecorded => ManualRotationRecorded,
        AccessAuditEventKind.RotationConfigUpdated => RotationConfigUpdated,
        AccessAuditEventKind.AccessConnectorRegistered => AccessConnectorRegistered,
        AccessAuditEventKind.AccessConnectorRevoked => AccessConnectorRevoked,
        AccessAuditEventKind.AccessConnectorDisabled => AccessConnectorDisabled,
        AccessAuditEventKind.AccessConnectorEnabled => AccessConnectorEnabled,
        AccessAuditEventKind.AccessConnectorDeleted => AccessConnectorDeleted,
        AccessAuditEventKind.AccessConnectorAssignedToTarget => AccessConnectorAssignedToTarget,
        AccessAuditEventKind.AccessConnectorUnassignedFromTarget => AccessConnectorUnassignedFromTarget,
        AccessAuditEventKind.TargetSystemRegistered => TargetSystemRegistered,
        AccessAuditEventKind.TargetSystemDisabled => TargetSystemDisabled,
        AccessAuditEventKind.TargetSystemEnabled => TargetSystemEnabled,
        AccessAuditEventKind.TargetSystemRenamed => TargetSystemRenamed,
        AccessAuditEventKind.TargetSystemPolicyUpdated => TargetSystemPolicyUpdated,
        AccessAuditEventKind.TargetSystemDeleted => TargetSystemDeleted,
        AccessAuditEventKind.TargetSystemUpdated => TargetSystemUpdated,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>
    /// The inverse of <see cref="From"/>, built from it over every declared kind.
    /// </summary>
    private static readonly Dictionary<string, AccessAuditEventKind> _byName =
        Enum.GetValues<AccessAuditEventKind>().ToDictionary(From, kind => kind, StringComparer.Ordinal);

    /// <summary>
    /// Names that older web bundles still post in the kind filter. Parse-only; drop once no such bundle can be open.
    /// </summary>
    private static readonly Dictionary<string, AccessAuditEventKind> _preRenameFleetNames = new(StringComparer.Ordinal)
    {
        ["daemonRegistered"] = AccessAuditEventKind.AccessConnectorRegistered,
        ["daemonRevoked"] = AccessAuditEventKind.AccessConnectorRevoked,
        ["daemonDisabled"] = AccessAuditEventKind.AccessConnectorDisabled,
        ["daemonEnabled"] = AccessAuditEventKind.AccessConnectorEnabled,
        ["daemonDeleted"] = AccessAuditEventKind.AccessConnectorDeleted,
        ["daemonAssignedToTarget"] = AccessAuditEventKind.AccessConnectorAssignedToTarget,
        ["daemonUnassignedFromTarget"] = AccessAuditEventKind.AccessConnectorUnassignedFromTarget,
    };

    /// <summary>
    /// Reads a wire name, or a name in <see cref="_preRenameFleetNames"/>, back into its kind. False for an unknown
    /// name.
    /// </summary>
    public static bool TryParse(string name, out AccessAuditEventKind kind) =>
        _byName.TryGetValue(name, out kind) || _preRenameFleetNames.TryGetValue(name, out kind);
}
