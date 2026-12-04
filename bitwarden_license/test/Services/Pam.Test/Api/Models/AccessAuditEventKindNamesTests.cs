using Bit.Pam.Enums;
using Bit.Services.Pam.Api.Models.Response;
using Xunit;

namespace Bit.Services.Pam.Test.Api.Models;

/// <summary>
/// The wire names are a contract with the web client's copy in
/// <c>bitwarden_license/bit-web/src/app/pam/access-audit/responses/access-audit-event.response.ts</c>. Changing them
/// means updating that enum, its label map and <c>messages.json</c>.
/// </summary>
public class AccessAuditEventKindNamesTests
{
    private static readonly string[] _vocabulary =
    [
        "requestSubmitted",
        "requestApproved",
        "requestDenied",
        "requestCancelled",
        "requestExpiredUnanswered",
        "requestExpiredUnactivated",
        "requestSubmissionRejected",
        "leaseActivated",
        "leaseActivationRejected",
        "leaseExtended",
        "leaseRevoked",
        "leaseExpired",
        "leaseEndedByRequestor",
        "credentialAccessed",
        "credentialAccessDenied",
        "credentialUngated",
        "vaultExported",
        "ruleCreated",
        "ruleUpdated",
        "ruleDeleted",
        "leasingKillSwitchTriggered",
        "leasingFreezeEnabled",
        "leasingFreezeLifted",
        "rotationConfigCreated",
        "rotationSettingsUpdated",
        "rotationAccountUpdated",
        "rotationPaused",
        "rotationResumed",
        "rotationConfigDeleted",
        "rotationOffered",
        "rotationDispatched",
        "rotationSucceeded",
        "rotationAttemptFailed",
        "rotationFailed",
        "rotationJobReleased",
        "rotationJobTimedOut",
        "rotationCipherWriteRejected",
        "rotationReportRejected",
        "manualRotationDue",
        "manualRotationRecorded",
        "rotationConfigUpdated",
        "accessConnectorRegistered",
        "accessConnectorRevoked",
        "accessConnectorDisabled",
        "accessConnectorEnabled",
        "accessConnectorDeleted",
        "accessConnectorAssignedToTarget",
        "accessConnectorUnassignedFromTarget",
        "targetSystemRegistered",
        "targetSystemDisabled",
        "targetSystemEnabled",
        "targetSystemRenamed",
        "targetSystemPolicyUpdated",
        "targetSystemDeleted",
        "targetSystemUpdated",
    ];

    [Fact]
    public void From_ReportsExactlyThePinnedVocabulary()
    {
        var reported = Enum.GetValues<AccessAuditEventKind>().Select(AccessAuditEventKindNames.From).Order();

        Assert.Equal(_vocabulary.Order(), reported);
    }

    [Fact]
    public void From_NamesEveryKindDistinctly()
    {
        var kinds = Enum.GetValues<AccessAuditEventKind>();

        Assert.Equal(kinds.Length, kinds.Select(AccessAuditEventKindNames.From).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void TryParse_ReadsBackEveryNameFromReports()
    {
        foreach (var kind in Enum.GetValues<AccessAuditEventKind>())
        {
            Assert.True(AccessAuditEventKindNames.TryParse(AccessAuditEventKindNames.From(kind), out var parsed));
            Assert.Equal(kind, parsed);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("RequestSubmitted")]
    [InlineData("somethingAddedLater")]
    public void TryParse_RefusesANameItDoesNotReport(string name)
    {
        Assert.False(AccessAuditEventKindNames.TryParse(name, out _));
    }

    /// <summary>
    /// Stale web bundles still post the pre-rename fleet names in the kind filter, and an unknown name fails the whole
    /// read.
    /// </summary>
    [Theory]
    [InlineData("daemonRegistered", AccessAuditEventKind.AccessConnectorRegistered)]
    [InlineData("daemonRevoked", AccessAuditEventKind.AccessConnectorRevoked)]
    [InlineData("daemonDisabled", AccessAuditEventKind.AccessConnectorDisabled)]
    [InlineData("daemonEnabled", AccessAuditEventKind.AccessConnectorEnabled)]
    [InlineData("daemonDeleted", AccessAuditEventKind.AccessConnectorDeleted)]
    [InlineData("daemonAssignedToTarget", AccessAuditEventKind.AccessConnectorAssignedToTarget)]
    [InlineData("daemonUnassignedFromTarget", AccessAuditEventKind.AccessConnectorUnassignedFromTarget)]
    public void TryParse_StillReadsThePreRenameFleetNames(string name, AccessAuditEventKind expected)
    {
        Assert.True(AccessAuditEventKindNames.TryParse(name, out var parsed));
        Assert.Equal(expected, parsed);
        Assert.DoesNotContain(name, _vocabulary);
        Assert.NotEqual(name, AccessAuditEventKindNames.From(expected));
    }
}
