using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Pam.Repositories;

[Collection(PamRepositoryTestCollection.Name)]
public class AccessAuditEventRepositoryTests
{
    // The store is append-only, so both halves persist and the read collapses them.
    [DatabaseTheory, DatabaseData]
    public async Task Create_ThenRead_CollapsesTheBeforeAfterPairToItsOutcome(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var actorId = Guid.NewGuid();
        var requesterId = Guid.NewGuid();
        var requestId = Guid.NewGuid();

        var attempt = BuildEvent(organization.Id, AccessAuditEventKind.RequestApproved, AccessAuditEventPhase.Attempt, now)
            with
        { ActorId = actorId, RequesterId = requesterId, AccessRequestId = requestId, Detail = "looks good" };
        await accessAuditEventRepository.CreateAsync(attempt);
        await accessAuditEventRepository.CreateAsync(attempt with { Phase = AccessAuditEventPhase.Outcome });

        var events = await ReadAllAsync(accessAuditEventRepository, organization.Id, now);

        var row = Assert.Single(events, e => e.AccessRequestId == requestId);
        Assert.Equal(AccessAuditEventPhase.Outcome, row.Phase);
        Assert.Equal(actorId, row.ActorId);
        Assert.Equal(requesterId, row.RequesterId);
        Assert.Equal("looks good", row.Detail);
    }

    // The collapse must not mistake this for an Outcome on the next page.
    [DatabaseTheory, DatabaseData]
    public async Task Read_AnActionWithNoOutcome_ComesBackAsItsAttempt(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var leaseId = Guid.NewGuid();

        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.LeaseActivated, AccessAuditEventPhase.Attempt, now)
                with
            { AccessLeaseId = leaseId });

        var events = await ReadAllAsync(accessAuditEventRepository, organization.Id, now);

        var row = Assert.Single(events, e => e.AccessLeaseId == leaseId);
        Assert.Equal(AccessAuditEventPhase.Attempt, row.Phase);
    }

    // The collapse runs before the page is cut.
    [DatabaseTheory, DatabaseData]
    public async Task Read_APairSpanningAPageBoundary_StillCollapsesToOneRow(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        // Read one row at a time, so every boundary that could split a pair does.
        var older = BuildEvent(organization.Id, AccessAuditEventKind.RequestSubmitted, AccessAuditEventPhase.Attempt,
            now.AddMinutes(-5)) with
        { AccessRequestId = first };
        var newer = BuildEvent(organization.Id, AccessAuditEventKind.RequestApproved, AccessAuditEventPhase.Attempt,
            now) with
        { AccessRequestId = second };
        await accessAuditEventRepository.CreateAsync(older);
        await accessAuditEventRepository.CreateAsync(older with { Phase = AccessAuditEventPhase.Outcome });
        await accessAuditEventRepository.CreateAsync(newer);
        await accessAuditEventRepository.CreateAsync(newer with { Phase = AccessAuditEventPhase.Outcome });

        var events = await ReadAllAsync(accessAuditEventRepository, organization.Id, now, pageSize: 1);

        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal(AccessAuditEventPhase.Outcome, e.Phase));
        Assert.Equal([second, first], events.Select(e => e.AccessRequestId!.Value)); // newest first
    }

    // Ties are ordinary, since an action's two halves are written at the same instant.
    [DatabaseTheory, DatabaseData]
    public async Task Read_EventsSharingAnInstant_ArePagedWithoutSkippingOrRepeating(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var requestIds = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();

        foreach (var requestId in requestIds)
        {
            await accessAuditEventRepository.CreateAsync(
                BuildEvent(organization.Id, AccessAuditEventKind.CredentialAccessed, AccessAuditEventPhase.Outcome, now)
                    with
                { AccessRequestId = requestId });
        }

        var events = await ReadAllAsync(accessAuditEventRepository, organization.Id, now, pageSize: 2);

        var returned = events.Select(e => e.AccessRequestId!.Value).ToList();
        Assert.Equal(requestIds.Count, returned.Count);
        Assert.Equal(requestIds.Count, returned.Distinct().Count());
        Assert.Equal(requestIds.Order(), returned.Order());
    }

    // An append between pages would shift an offset window and re-serve a row; a cursor anchored to a row does not.
    [DatabaseTheory, DatabaseData]
    public async Task Read_EventAppendedBetweenPages_DoesNotReserveRows(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var requestIds = new List<Guid>();

        // Distinct timestamps, so the only thing under test is the cursor.
        for (var i = 0; i < 4; i++)
        {
            var requestId = Guid.NewGuid();
            requestIds.Add(requestId);
            await CreateAtAsync(accessAuditEventRepository, organization.Id, now.AddMinutes(-i), requestId);
        }

        // Until reaches past the appended event, so only the cursor keeps it off the second page.
        var since = now.AddDays(-1);
        var until = now.AddMinutes(5);

        var firstPage = await accessAuditEventRepository.GetPageByOrganizationIdAsync(
            organization.Id, new AccessAuditTrailFilter { Since = since, Until = until, PageSize = 2 });
        var firstPageIds = firstPage.Select(e => e.AccessRequestId!.Value).ToList();

        var appendedId = Guid.NewGuid();
        await CreateAtAsync(accessAuditEventRepository, organization.Id, now.AddMinutes(1), appendedId);

        var last = firstPage.Last();
        var secondPage = await accessAuditEventRepository.GetPageByOrganizationIdAsync(
            organization.Id, new AccessAuditTrailFilter
            {
                Since = since,
                Until = until,
                PageSize = 2,
                Before = new AccessAuditEventCursor(last.OccurredDate, last.Id),
            });
        var secondPageIds = secondPage.Select(e => e.AccessRequestId!.Value).ToList();

        Assert.Empty(firstPageIds.Intersect(secondPageIds));
        Assert.DoesNotContain(appendedId, secondPageIds);
        Assert.Equal(requestIds, firstPageIds.Concat(secondPageIds));
    }

    [DatabaseTheory, DatabaseData]
    public async Task Read_ScopesToOrganization(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var otherOrganization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var visibleRequestId = Guid.NewGuid();
        var hiddenRequestId = Guid.NewGuid();

        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, visibleRequestId);
        await CreateAtAsync(accessAuditEventRepository, otherOrganization.Id, now, hiddenRequestId);

        var events = await ReadAllAsync(accessAuditEventRepository, organization.Id, now);

        Assert.Contains(events, e => e.AccessRequestId == visibleRequestId);
        Assert.DoesNotContain(events, e => e.AccessRequestId == hiddenRequestId);
        Assert.All(events, e => Assert.Equal(organization.Id, e.OrganizationId));
    }

    [DatabaseTheory, DatabaseData]
    public async Task Read_FiltersByRange_AndOrdersNewestFirst(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var tooOldId = Guid.NewGuid();
        var recentId = Guid.NewGuid();
        var newestId = Guid.NewGuid();
        var tooNewId = Guid.NewGuid();

        await CreateAtAsync(accessAuditEventRepository, organization.Id, now.AddDays(-10), tooOldId);
        await CreateAtAsync(accessAuditEventRepository, organization.Id, now.AddHours(-2), recentId);
        await CreateAtAsync(accessAuditEventRepository, organization.Id, now.AddMinutes(-1), newestId);
        await CreateAtAsync(accessAuditEventRepository, organization.Id, now.AddHours(1), tooNewId);

        var events = await accessAuditEventRepository.GetPageByOrganizationIdAsync(organization.Id, new AccessAuditTrailFilter
        {
            Since = now.AddDays(-1),
            Until = now,
            PageSize = 50,
        });

        Assert.DoesNotContain(events, e => e.AccessRequestId == tooOldId);
        Assert.DoesNotContain(events, e => e.AccessRequestId == tooNewId);
        Assert.Equal([newestId, recentId], events.Select(e => e.AccessRequestId!.Value));
    }

    [DatabaseTheory, DatabaseData]
    public async Task Read_ReturnsNoMoreThanThePageSize(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;

        for (var i = 0; i < 5; i++)
        {
            await CreateAtAsync(accessAuditEventRepository, organization.Id, now.AddMinutes(-i), Guid.NewGuid());
        }

        var events = await accessAuditEventRepository.GetPageByOrganizationIdAsync(organization.Id, new AccessAuditTrailFilter
        {
            Since = now.AddDays(-1),
            Until = now,
            PageSize = 3,
        });

        Assert.Equal(3, events.Count);
    }

    // A refused activation pairs a LeaseActivated Attempt with a LeaseActivationRejected Outcome, so filtering before
    // the collapse would list it as activated.
    [DatabaseTheory, DatabaseData]
    public async Task Read_FiltersByKind_OnTheCollapsedRowRatherThanEitherHalf(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var refusedId = Guid.NewGuid();

        var attempt = BuildEvent(organization.Id, AccessAuditEventKind.LeaseActivated, AccessAuditEventPhase.Attempt, now)
            with
        { AccessRequestId = refusedId };
        await accessAuditEventRepository.CreateAsync(attempt);
        await accessAuditEventRepository.CreateAsync(attempt with
        {
            Kind = AccessAuditEventKind.LeaseActivationRejected,
            Phase = AccessAuditEventPhase.Outcome,
        });

        var activated = await ReadAllAsync(accessAuditEventRepository, organization.Id, now,
            kinds: [AccessAuditEventKind.LeaseActivated]);
        var rejected = await ReadAllAsync(accessAuditEventRepository, organization.Id, now,
            kinds: [AccessAuditEventKind.LeaseActivationRejected]);

        Assert.DoesNotContain(activated, e => e.AccessRequestId == refusedId);
        Assert.Contains(rejected, e => e.AccessRequestId == refusedId);
    }

    // Values within one dimension are OR-ed, because the chips driving them are multi-select.
    [DatabaseTheory, DatabaseData]
    public async Task Read_FiltersByKind_SelectsEveryChosenKind(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var submitted = Guid.NewGuid();
        var approved = Guid.NewGuid();
        var revoked = Guid.NewGuid();

        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, submitted,
            kind: AccessAuditEventKind.RequestSubmitted);
        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, approved,
            kind: AccessAuditEventKind.RequestApproved);
        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, revoked,
            kind: AccessAuditEventKind.LeaseRevoked);

        var events = await ReadAllAsync(accessAuditEventRepository, organization.Id, now,
            kinds: [AccessAuditEventKind.RequestSubmitted, AccessAuditEventKind.LeaseRevoked]);

        Assert.Equal(new[] { submitted, revoked }.Order(), events.Select(e => e.AccessRequestId!.Value).Order());
        Assert.DoesNotContain(events, e => e.AccessRequestId == approved);
    }

    // The automatic bucket has no actor id of its own, hence the separate flag.
    [DatabaseTheory, DatabaseData]
    public async Task Read_FiltersByActor_AndUnionsTheAutomaticBucket(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var actorId = Guid.NewGuid();
        var otherActorId = Guid.NewGuid();
        var byActor = Guid.NewGuid();
        var byOther = Guid.NewGuid();
        var automatic = Guid.NewGuid();

        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, byActor, actorId: actorId);
        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, byOther, actorId: otherActorId);
        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, automatic, actorId: null);

        var actorOnly = await ReadAllAsync(accessAuditEventRepository, organization.Id, now, actorIds: [actorId]);
        var automaticOnly = await ReadAllAsync(accessAuditEventRepository, organization.Id, now,
            includeAutomatedActor: true);
        var both = await ReadAllAsync(accessAuditEventRepository, organization.Id, now, actorIds: [actorId],
            includeAutomatedActor: true);

        Assert.Equal([byActor], actorOnly.Select(e => e.AccessRequestId!.Value));
        Assert.Equal([automatic], automaticOnly.Select(e => e.AccessRequestId!.Value));
        Assert.Equal(new[] { byActor, automatic }.Order(), both.Select(e => e.AccessRequestId!.Value).Order());
        Assert.DoesNotContain(both, e => e.AccessRequestId == byOther);
    }

    [DatabaseTheory, DatabaseData]
    public async Task Read_FiltersByRequesterAndCipher(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var requesterId = Guid.NewGuid();
        var cipherId = Guid.NewGuid();
        var wanted = Guid.NewGuid();
        var wrongRequester = Guid.NewGuid();
        var wrongCipher = Guid.NewGuid();

        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, wanted,
            requesterId: requesterId, cipherId: cipherId);
        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, wrongRequester,
            requesterId: Guid.NewGuid(), cipherId: cipherId);
        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, wrongCipher,
            requesterId: requesterId, cipherId: Guid.NewGuid());

        var byRequester = await ReadAllAsync(accessAuditEventRepository, organization.Id, now,
            requesterIds: [requesterId]);
        var byBoth = await ReadAllAsync(accessAuditEventRepository, organization.Id, now,
            requesterIds: [requesterId], cipherIds: [cipherId]);

        Assert.DoesNotContain(byRequester, e => e.AccessRequestId == wrongRequester);
        // Dimensions are AND-ed.
        Assert.Equal([wanted], byBoth.Select(e => e.AccessRequestId!.Value));
    }

    // Unlike other dimensions, the two Item columns union, since a rule-administration event names no cipher.
    [DatabaseTheory, DatabaseData]
    public async Task Read_FiltersByItem_UnioningCiphersWithRules(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var cipherId = Guid.NewGuid();
        var ruleId = Guid.NewGuid();
        var onCipher = Guid.NewGuid();
        var onRule = Guid.NewGuid();
        var onNeither = Guid.NewGuid();

        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, onCipher, cipherId: cipherId);
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.RuleCreated, AccessAuditEventPhase.Outcome, now) with
            { AccessRequestId = onRule, AccessRuleId = ruleId, RuleName = "Production database" });
        await CreateAtAsync(accessAuditEventRepository, organization.Id, now, onNeither);

        var byCipher = await ReadAllAsync(accessAuditEventRepository, organization.Id, now, cipherIds: [cipherId]);
        var byRule = await ReadAllAsync(accessAuditEventRepository, organization.Id, now, ruleIds: [ruleId]);
        var byEither = await ReadAllAsync(accessAuditEventRepository, organization.Id, now,
            cipherIds: [cipherId], ruleIds: [ruleId]);

        Assert.Equal([onCipher], byCipher.Select(e => e.AccessRequestId!.Value));
        Assert.Equal([onRule], byRule.Select(e => e.AccessRequestId!.Value));
        Assert.Equal(new[] { onCipher, onRule }.Order(), byEither.Select(e => e.AccessRequestId!.Value).Order());
        Assert.DoesNotContain(byEither, e => e.AccessRequestId == onNeither);
    }

    // The rotation columns are orthogonal to Kind, so any kind can carry them.
    [DatabaseTheory, DatabaseData]
    public async Task Create_ThenRead_RoundTripsRotationContext(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var targetSystemId = Guid.NewGuid();
        var accessConnectorId = Guid.NewGuid();
        var rotationConfigId = Guid.NewGuid();
        var rotationJobId = Guid.NewGuid();

        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.RequestSubmitted, AccessAuditEventPhase.Outcome, now)
                with
            {
                TargetSystemId = targetSystemId,
                TargetSystemName = "target-system-name",
                AccessConnectorId = accessConnectorId,
                AccessConnectorName = "access-connector-name",
                RotationConfigId = rotationConfigId,
                RotationJobId = rotationJobId,
                RotationSource = PamRotationSource.OnDemand,
                SyncState = PamRotationSyncState.TargetUpdated,
            });

        var events = await ReadAllAsync(accessAuditEventRepository, organization.Id, now);

        var stored = Assert.Single(events, e => e.RotationJobId == rotationJobId);
        Assert.Equal(targetSystemId, stored.TargetSystemId);
        Assert.Equal("target-system-name", stored.TargetSystemName);
        Assert.Equal(accessConnectorId, stored.AccessConnectorId);
        Assert.Equal("access-connector-name", stored.AccessConnectorName);
        Assert.Equal(rotationConfigId, stored.RotationConfigId);
        Assert.Equal(PamRotationSource.OnDemand, stored.RotationSource);
        Assert.Equal(PamRotationSyncState.TargetUpdated, stored.SyncState);
    }

    [DatabaseTheory, DatabaseData]
    public async Task Create_ThenRead_RoundTripsTheRequestSource(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var fromARequest = Guid.NewGuid();
        var fromAJob = Guid.NewGuid();

        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.RequestApproved, AccessAuditEventPhase.Outcome, now) with
            {
                AccessRequestId = fromARequest,
                IpAddress = "2001:db8:85a3::8a2e:370:7334",
                DeviceType = DeviceType.ChromeExtension,
            });
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.LeaseExpired, AccessAuditEventPhase.Outcome, now) with
            {
                AccessRequestId = fromAJob,
            });

        var events = await ReadAllAsync(accessAuditEventRepository, organization.Id, now);

        var requested = Assert.Single(events, e => e.AccessRequestId == fromARequest);
        Assert.Equal("2001:db8:85a3::8a2e:370:7334", requested.IpAddress);
        Assert.Equal(DeviceType.ChromeExtension, requested.DeviceType);
        var swept = Assert.Single(events, e => e.AccessRequestId == fromAJob);
        Assert.Null(swept.IpAddress);
        Assert.Null(swept.DeviceType);
    }

    [DatabaseTheory, DatabaseData]
    public async Task ReadItems_ReturnsOneRowPerSubjectTheTrailNames(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var cipherId = Guid.NewGuid();
        var collectionId = Guid.NewGuid();
        var ruleId = Guid.NewGuid();

        // The same cipher twice, so a duplicate would show as two Item filter options.
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.LeaseActivated, AccessAuditEventPhase.Outcome, now.AddMinutes(-5))
                with
            { CipherId = cipherId, CollectionId = collectionId });
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.LeaseRevoked, AccessAuditEventPhase.Outcome, now)
                with
            { CipherId = cipherId, CollectionId = collectionId });
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.RuleCreated, AccessAuditEventPhase.Outcome, now) with
            { AccessRuleId = ruleId, RuleName = "Production database" });

        var items = await accessAuditEventRepository.GetItemsByOrganizationIdAsync(
            organization.Id, now.AddDays(-1), now.AddMinutes(1));

        var cipher = Assert.Single(items, item => item.CipherId == cipherId);
        Assert.Equal(collectionId, cipher.CollectionId);
        Assert.Null(cipher.RuleId);
        var rule = Assert.Single(items, item => item.RuleId == ruleId);
        Assert.Equal("Production database", rule.RuleName);
        Assert.Null(rule.CipherId);
    }

    // Names are snapshotted per event, so a renamed rule has several; the menu labels it with the latest.
    [DatabaseTheory, DatabaseData]
    public async Task ReadItems_TakesARenamedRulesMostRecentName(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var ruleId = Guid.NewGuid();

        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.RuleCreated, AccessAuditEventPhase.Outcome, now.AddHours(-2))
                with
            { AccessRuleId = ruleId, RuleName = "Production database" });
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.RuleUpdated, AccessAuditEventPhase.Outcome, now) with
            { AccessRuleId = ruleId, RuleName = "Production database (paused)" });

        var items = await accessAuditEventRepository.GetItemsByOrganizationIdAsync(
            organization.Id, now.AddDays(-1), now.AddMinutes(1));

        Assert.Equal("Production database (paused)", Assert.Single(items, i => i.RuleId == ruleId).RuleName);
    }

    // Scoped to the same range the page read uses, so the menu cannot offer an option the page can never match.
    [DatabaseTheory, DatabaseData]
    public async Task ReadItems_FollowsTheRange(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var recentCipherId = Guid.NewGuid();
        var oldCipherId = Guid.NewGuid();

        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.LeaseActivated, AccessAuditEventPhase.Outcome, now)
                with
            { CipherId = recentCipherId });
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.LeaseActivated, AccessAuditEventPhase.Outcome, now.AddDays(-10))
                with
            { CipherId = oldCipherId });

        var items = await accessAuditEventRepository.GetItemsByOrganizationIdAsync(
            organization.Id, now.AddDays(-1), now.AddMinutes(1));

        Assert.Contains(items, item => item.CipherId == recentCipherId);
        Assert.DoesNotContain(items, item => item.CipherId == oldCipherId);
    }

    // A subject's context comes from its latest event inside the range, not its latest event overall.
    [DatabaseTheory, DatabaseData]
    public async Task ReadItems_TakesContextFromTheLatestEventInRange(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var cipherId = Guid.NewGuid();
        var earlierCollectionId = Guid.NewGuid();
        var inRangeCollectionId = Guid.NewGuid();
        var laterCollectionId = Guid.NewGuid();
        var ruleId = Guid.NewGuid();

        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.LeaseActivated, AccessAuditEventPhase.Outcome, now.AddDays(-3))
                with
            { CipherId = cipherId, CollectionId = earlierCollectionId });
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.LeaseActivated, AccessAuditEventPhase.Outcome, now.AddDays(-1))
                with
            { CipherId = cipherId, CollectionId = inRangeCollectionId });
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.LeaseActivated, AccessAuditEventPhase.Outcome, now)
                with
            { CipherId = cipherId, CollectionId = laterCollectionId });
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.RuleUpdated, AccessAuditEventPhase.Outcome, now.AddDays(-1))
                with
            { AccessRuleId = ruleId, RuleName = "Production database" });
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.RuleUpdated, AccessAuditEventPhase.Outcome, now) with
            { AccessRuleId = ruleId, RuleName = "Production database (paused)" });

        var items = await accessAuditEventRepository.GetItemsByOrganizationIdAsync(
            organization.Id, now.AddDays(-2), now.AddHours(-1));

        Assert.Equal(inRangeCollectionId, Assert.Single(items, item => item.CipherId == cipherId).CollectionId);
        Assert.Equal("Production database", Assert.Single(items, item => item.RuleId == ruleId).RuleName);
    }

    [DatabaseTheory, DatabaseData]
    public async Task ReadItems_ScopesToOrganization(
        IOrganizationRepository organizationRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var otherOrganization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var visibleCipherId = Guid.NewGuid();
        var hiddenCipherId = Guid.NewGuid();

        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.LeaseActivated, AccessAuditEventPhase.Outcome, now)
                with
            { CipherId = visibleCipherId });
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(otherOrganization.Id, AccessAuditEventKind.LeaseActivated, AccessAuditEventPhase.Outcome, now)
                with
            { CipherId = hiddenCipherId });

        var items = await accessAuditEventRepository.GetItemsByOrganizationIdAsync(
            organization.Id, now.AddDays(-1), now.AddMinutes(1));

        Assert.Contains(items, item => item.CipherId == visibleCipherId);
        Assert.DoesNotContain(items, item => item.CipherId == hiddenCipherId);
    }

    // A read-time join would return NULL here.
    [DatabaseTheory, DatabaseData]
    public async Task Read_SnapshotName_SurvivesEntityDeletion(
        IOrganizationRepository organizationRepository,
        IAccessRuleRepository accessRuleRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;

        var rule = new AccessRule
        {
            Id = CombGuid.Generate(),
            OrganizationId = organization.Id,
            Name = "audit-rule",
            Conditions = "[]",
            CreationDate = now,
            RevisionDate = now,
        };
        await accessRuleRepository.CreateAsync(rule);
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.RuleCreated, AccessAuditEventPhase.Outcome, now)
                with
            { AccessRuleId = rule.Id, RuleName = "audit-rule" });

        await accessRuleRepository.DeleteAsync(rule);

        var events = await ReadAllAsync(accessAuditEventRepository, organization.Id, now);

        Assert.Contains(events, e =>
            e.Kind == AccessAuditEventKind.RuleCreated && e.AccessRuleId == rule.Id && e.RuleName == "audit-rule");
    }

    // A name re-resolved at read would come back with the new one.
    [DatabaseTheory, DatabaseData]
    public async Task Read_SnapshotName_IsNotRewrittenByRename(
        IOrganizationRepository organizationRepository,
        IAccessRuleRepository accessRuleRepository,
        IAccessAuditEventRepository accessAuditEventRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;

        var rule = new AccessRule
        {
            Id = CombGuid.Generate(),
            OrganizationId = organization.Id,
            Name = "original-name",
            Conditions = "[]",
            CreationDate = now,
            RevisionDate = now,
        };
        await accessRuleRepository.CreateAsync(rule);
        await accessAuditEventRepository.CreateAsync(
            BuildEvent(organization.Id, AccessAuditEventKind.RuleCreated, AccessAuditEventPhase.Outcome, now)
                with
            { AccessRuleId = rule.Id, RuleName = "original-name" });

        rule.Name = "renamed";
        rule.RevisionDate = now.AddMinutes(5);
        await accessRuleRepository.ReplaceAsync(rule);

        var events = await ReadAllAsync(accessAuditEventRepository, organization.Id, now);

        Assert.Contains(events, e => e.Kind == AccessAuditEventKind.RuleCreated && e.RuleName == "original-name");
        Assert.DoesNotContain(events, e => e.RuleName == "renamed");
    }

    /// <summary>Walks every page as a caller does, so whole-trail assertions exercise the resume position.</summary>
    private static async Task<List<AccessAuditEvent>> ReadAllAsync(
        IAccessAuditEventRepository repository,
        Guid organizationId,
        DateTime now,
        int pageSize = 50,
        IReadOnlyCollection<AccessAuditEventKind>? kinds = null,
        IReadOnlyCollection<Guid>? actorIds = null,
        bool includeAutomatedActor = false,
        IReadOnlyCollection<Guid>? requesterIds = null,
        IReadOnlyCollection<Guid>? cipherIds = null,
        IReadOnlyCollection<Guid>? ruleIds = null)
    {
        var all = new List<AccessAuditEvent>();
        AccessAuditEventCursor? before = null;

        // Bounded so a resume position that failed to advance ends the test rather than hanging it.
        for (var page = 0; page < 100; page++)
        {
            var events = await repository.GetPageByOrganizationIdAsync(organizationId, new AccessAuditTrailFilter
            {
                Since = now.AddDays(-1),
                Until = now.AddMinutes(1),
                PageSize = pageSize,
                Kinds = kinds ?? [],
                ActorIds = actorIds ?? [],
                IncludeAutomatedActor = includeAutomatedActor,
                RequesterIds = requesterIds ?? [],
                CipherIds = cipherIds ?? [],
                RuleIds = ruleIds ?? [],
                Before = before,
            });

            all.AddRange(events);
            if (events.Count < pageSize)
            {
                return all;
            }

            var last = all[^1];
            before = new AccessAuditEventCursor(last.OccurredDate, last.Id);
        }

        Assert.Fail("The trail did not finish paging; the resume position is not advancing.");
        return all;
    }

    private static Task CreateAtAsync(
        IAccessAuditEventRepository repository,
        Guid organizationId,
        DateTime occurredDate,
        Guid requestId,
        AccessAuditEventKind kind = AccessAuditEventKind.RequestSubmitted,
        Guid? actorId = null,
        Guid? requesterId = null,
        Guid? cipherId = null)
        => repository.CreateAsync(
            BuildEvent(organizationId, kind, AccessAuditEventPhase.Outcome, occurredDate) with
            {
                AccessRequestId = requestId,
                ActorId = actorId,
                RequesterId = requesterId,
                CipherId = cipherId,
            });

    private static AccessAuditEventData BuildEvent(
        Guid organizationId, AccessAuditEventKind kind, AccessAuditEventPhase phase, DateTime occurredDate)
        => new()
        {
            Kind = kind,
            Phase = phase,
            OccurredDate = occurredDate,
            OrganizationId = organizationId,
        };
}
