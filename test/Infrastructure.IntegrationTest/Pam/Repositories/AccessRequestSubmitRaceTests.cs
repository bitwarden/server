using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Repositories;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Pam.Repositories;

/// <summary>
/// Concurrent submits and activations for one requester and item must leave at most one open request and one live
/// lease (PAM-223). A submit or activation for one requester and item must not wait for, or abort, a submit or
/// activation for another requester and item (PAM-786).
/// </summary>
public class AccessRequestSubmitRaceTests
{
    private const int Contenders = 8;

    /// <summary>Long enough that a passing run is not luck. Shorter than the 10 second lock time-out.</summary>
    private static readonly TimeSpan BlockedGrace = TimeSpan.FromSeconds(2);

    /// <summary>The limit for a call that must finish. Longer than the 10 second lock time-out.</summary>
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(15);

    private const string SqliteSkipReason =
        "SQLite serializes every writer at the database level, so this race cannot occur there.";

    [DatabaseTheory, DatabaseData]
    public async Task CreateIfNoOpenAsync_ConcurrentSubmits_CreateExactlyOneOpenRequest(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var requesterId = Guid.NewGuid();
        var cipherId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var probes = Enumerable.Range(0, Contenders).Select(_ => new PamWriteProbe()).ToArray();

        var outcomes = await Task.WhenAll(probes.Select(probe => probe.RunAsync(() =>
            accessRequestRepository.CreateIfNoOpenAsync(BuildOpenRequest(organization.Id, requesterId, cipherId, now), now))));

        Assert.Equal(1, outcomes.Count(o => o == AccessRequestCreateOutcome.Created));
        Assert.Equal(Contenders - 1, outcomes.Count(o => o == AccessRequestCreateOutcome.PendingRequestExists));
        var stored = await accessRequestRepository.GetManyByRequesterIdAsync(requesterId, null, now);
        Assert.Single(stored, r => r.CipherId == cipherId);
        // The losers wait for the access lock. They do not abort and run again.
        PamWriteProbe.AssertOneAttemptEach(database, probes);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateAutoApprovedAsync_ConcurrentSubmits_CreateExactlyOneApprovedRequest(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var requesterId = Guid.NewGuid();
        var cipherId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var probes = Enumerable.Range(0, Contenders).Select(_ => new PamWriteProbe()).ToArray();

        var outcomes = await Task.WhenAll(probes.Select(probe => probe.RunAsync(() =>
        {
            var request = BuildOpenRequest(organization.Id, requesterId, cipherId, now);
            request.Action = AccessRequestAction.Approved;
            request.ActionDate = now;
            var decision = new AccessDecision
            {
                Id = CombGuid.Generate(),
                AccessRequestId = request.Id,
                DeciderKind = AccessDeciderKind.Automatic,
                Verdict = AccessDecisionVerdict.Approve,
                CreationDate = now,
            };
            return accessRequestRepository.CreateAutoApprovedAsync(request, decision);
        })));

        Assert.Equal(1, outcomes.Count(o => o == AccessRequestCreateOutcome.Created));
        Assert.Equal(Contenders - 1, outcomes.Count(o => o == AccessRequestCreateOutcome.ApprovedRequestExists));
        PamWriteProbe.AssertOneAttemptEach(database, probes);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateIfNoOpenAsync_WhileALeaseIsLive_ReportsActiveLease(
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var requesterId = Guid.NewGuid();
        var cipherId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var approved = await CreateApprovedAsync(accessRequestRepository, organization.Id, requesterId, cipherId, now);
        Assert.Equal(AccessLeaseMintOutcome.Minted,
            await accessLeaseRepository.CreateFromApprovedRequestAsync(BuildLeaseFor(approved, now), now, false));

        var outcome = await accessRequestRepository.CreateIfNoOpenAsync(
            BuildOpenRequest(organization.Id, requesterId, cipherId, now), now);

        Assert.Equal(AccessRequestCreateOutcome.ActiveLeaseExists, outcome);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateFromApprovedRequestAsync_ConcurrentActivationsOfTwoRequests_MintExactlyOneLease(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var requesterId = Guid.NewGuid();
        var cipherId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var first = await CreateApprovedAsync(accessRequestRepository, organization.Id, requesterId, cipherId, now);
        var second = await CreateApprovedAsync(accessRequestRepository, organization.Id, requesterId, cipherId, now);

        // enforceSingleActiveLease is false: the guard must hold on rules without single active lease too.
        var outcomes = await Task.WhenAll(
            Task.Run(() => accessLeaseRepository.CreateFromApprovedRequestAsync(BuildLeaseFor(first, now), now, false)),
            Task.Run(() => accessLeaseRepository.CreateFromApprovedRequestAsync(BuildLeaseFor(second, now), now, false)));

        Assert.Equal(1, outcomes.Count(o => o == AccessLeaseMintOutcome.Minted));
        Assert.Equal(1, outcomes.Count(o => o == AccessLeaseMintOutcome.RequesterActiveLeaseConflict));
        Assert.Single(await accessLeaseRepository.GetManyActiveByRequesterIdAsync(requesterId, now));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateIfNoOpenAsync_WhileAnUnrelatedSubmitWaitsToCommit_BothCreateWithoutRetry(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var (a, b) = NeighborKeys();

        await PamWriteProbe.AssertUnrelatedCallsDoNotInterfereAsync(database, AccessRequestCreateOutcome.Created,
            () => accessRequestRepository.CreateIfNoOpenAsync(
                BuildOpenRequest(organization.Id, a.RequesterId, a.CipherId, now), now),
            () => accessRequestRepository.CreateIfNoOpenAsync(
                BuildOpenRequest(organization.Id, b.RequesterId, b.CipherId, now), now));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateAutoApprovedAsync_WhileAnUnrelatedSubmitWaitsToCommit_BothCreateWithoutRetry(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var (a, b) = NeighborKeys();

        await PamWriteProbe.AssertUnrelatedCallsDoNotInterfereAsync(database, AccessRequestCreateOutcome.Created,
            () => SubmitAutoApprovedAsync(accessRequestRepository,
                BuildOpenRequest(organization.Id, a.RequesterId, a.CipherId, now)),
            () => SubmitAutoApprovedAsync(accessRequestRepository,
                BuildOpenRequest(organization.Id, b.RequesterId, b.CipherId, now)));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateIfNoOpenAsync_WhileTheAccessLockIsHeld_WaitsThenReportsThePendingRequest(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;

        await AssertSubmitWaitsForTheAccessLockAsync(database, organization.Id, now,
            request => accessRequestRepository.CreateIfNoOpenAsync(request, now));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateAutoApprovedAsync_WhileTheAccessLockIsHeld_WaitsThenReportsThePendingRequest(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;

        await AssertSubmitWaitsForTheAccessLockAsync(database, organization.Id, now,
            request => SubmitAutoApprovedAsync(accessRequestRepository, request));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateFromApprovedRequestAsync_WhileAnUnrelatedActivationWaitsToCommit_BothMintWithoutRetry(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var (a, b) = NeighborKeys();
        var first = await CreateApprovedAsync(
            accessRequestRepository, organization.Id, a.RequesterId, a.CipherId, now);
        var second = await CreateApprovedAsync(
            accessRequestRepository, organization.Id, b.RequesterId, b.CipherId, now);

        // With a single active lease, each activation also locks its item.
        await PamWriteProbe.AssertUnrelatedCallsDoNotInterfereAsync(database, AccessLeaseMintOutcome.Minted,
            () => accessLeaseRepository.CreateFromApprovedRequestAsync(BuildLeaseFor(first, now), now, true),
            () => accessLeaseRepository.CreateFromApprovedRequestAsync(BuildLeaseFor(second, now), now, true));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateFromApprovedRequestAsync_ConcurrentActivationsOfOneRequest_MintExactlyOneLease(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var request = await CreateApprovedAsync(
            accessRequestRepository, organization.Id, Guid.NewGuid(), Guid.NewGuid(), now);

        var probes = Enumerable.Range(0, Contenders).Select(_ => new PamWriteProbe()).ToArray();

        var outcomes = await Task.WhenAll(probes.Select(probe => probe.RunAsync(() =>
            accessLeaseRepository.CreateFromApprovedRequestAsync(BuildLeaseFor(request, now), now, false))));

        Assert.Equal(1, outcomes.Count(o => o == AccessLeaseMintOutcome.Minted));
        Assert.Equal(Contenders - 1, outcomes.Count(o => o == AccessLeaseMintOutcome.PreconditionFailed));
        Assert.Single(await accessLeaseRepository.GetManyActiveByRequesterIdAsync(request.RequesterId, now));
        // The losers wait for the access lock. They do not abort and run again.
        PamWriteProbe.AssertOneAttemptEach(database, probes);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateFromApprovedRequestAsync_WhileTheAccessLockIsHeld_WaitsThenReportsTheRequesterLease(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var requesterId = Guid.NewGuid();
        var cipherId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var holder = await CreateApprovedAsync(accessRequestRepository, organization.Id, requesterId, cipherId, now);
        var request = await CreateApprovedAsync(accessRequestRepository, organization.Id, requesterId, cipherId, now);

        // The test holds the access lock and adds a live lease for the same requester and item. The lease starts a
        // minute ago. SQL Server rounds a DateTime parameter to 3 ms, so a start of now can come after now.
        await using var held = await HeldNamedLock.AccessAsync(database, requesterId, cipherId);
        await held.InsertLeaseAsync(BuildLeaseFor(holder, now.AddMinutes(-1)));

        var blocked = Task.Run(() =>
            accessLeaseRepository.CreateFromApprovedRequestAsync(BuildLeaseFor(request, now), now, false));

        Assert.True(blocked != await Task.WhenAny(blocked, Task.Delay(BlockedGrace)),
            "The activation finished while the access lock was held, so it did not take the lock before its checks.");

        await held.CommitAsync();

        Assert.Equal(AccessLeaseMintOutcome.RequesterActiveLeaseConflict, await blocked.WaitAsync(CallTimeout));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateFromApprovedRequestAsync_WhileTheItemLockIsHeld_WaitsThenReportsTheItemLease(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var cipherId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var holder = await CreateApprovedAsync(accessRequestRepository, organization.Id, Guid.NewGuid(), cipherId, now);
        var request = await CreateApprovedAsync(
            accessRequestRepository, organization.Id, Guid.NewGuid(), cipherId, now);

        // The test holds the item lock and adds a live lease of another requester for the item. The lease starts a
        // minute ago, as in the test above.
        await using var held = await HeldNamedLock.CipherAsync(database, cipherId);
        await held.InsertLeaseAsync(BuildLeaseFor(holder, now.AddMinutes(-1)));

        var blocked = Task.Run(() =>
            accessLeaseRepository.CreateFromApprovedRequestAsync(BuildLeaseFor(request, now), now, true));

        Assert.True(blocked != await Task.WhenAny(blocked, Task.Delay(BlockedGrace)),
            "The activation finished while the item lock was held, so it did not take the lock before its checks.");

        await held.CommitAsync();

        Assert.Equal(AccessLeaseMintOutcome.SingleActiveLeaseConflict, await blocked.WaitAsync(CallTimeout));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateFromApprovedRequestAsync_WhileTheItemLockIsHeld_WithoutSingleActiveLease_DoesNotWait(
        Database database,
        IOrganizationRepository organizationRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, SqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var cipherId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var request = await CreateApprovedAsync(
            accessRequestRepository, organization.Id, Guid.NewGuid(), cipherId, now);

        await using var held = await HeldNamedLock.CipherAsync(database, cipherId);

        // Only an activation with a single active lease takes the item lock.
        Assert.Equal(AccessLeaseMintOutcome.Minted, await Task.Run(() =>
            accessLeaseRepository.CreateFromApprovedRequestAsync(BuildLeaseFor(request, now), now, false))
            .WaitAsync(CallTimeout));
    }

    /// <summary>
    /// Two requester and item pairs, for call A and call B. The ids of B come just before the ids of A in each index,
    /// because they differ only in the last byte. So a lock on a range or on an index page that B reads also covers the
    /// row of A. In a large table, two random ids are almost never this close.
    /// </summary>
    private static ((Guid RequesterId, Guid CipherId) A, (Guid RequesterId, Guid CipherId) B) NeighborKeys()
    {
        var requesterBytes = Guid.NewGuid().ToByteArray();
        var cipherBytes = Guid.NewGuid().ToByteArray();
        requesterBytes[15] &= 0xFE;
        cipherBytes[15] &= 0xFE;
        var b = (new Guid(requesterBytes), new Guid(cipherBytes));
        requesterBytes[15] |= 0x01;
        cipherBytes[15] |= 0x01;
        return ((new Guid(requesterBytes), new Guid(cipherBytes)), b);
    }

    /// <summary>
    /// The test holds the access lock and adds a pending request in the same transaction. The submit must wait for the
    /// lock and then see the pending request. A submit for another requester and item must not wait.
    /// </summary>
    private static async Task AssertSubmitWaitsForTheAccessLockAsync(Database database, Guid organizationId,
        DateTime now, Func<AccessRequest, Task<AccessRequestCreateOutcome>> submit)
    {
        var requesterId = Guid.NewGuid();
        var cipherId = Guid.NewGuid();

        await using var held = await HeldNamedLock.AccessAsync(database, requesterId, cipherId);
        await held.InsertRequestAsync(BuildOpenRequest(organizationId, requesterId, cipherId, now));

        var blocked = Task.Run(() => submit(BuildOpenRequest(organizationId, requesterId, cipherId, now)));

        Assert.True(blocked != await Task.WhenAny(blocked, Task.Delay(BlockedGrace)),
            "The submit finished while the access lock was held, so it did not take the lock before its checks.");

        Assert.Equal(AccessRequestCreateOutcome.Created, await Task.Run(() =>
            submit(BuildOpenRequest(organizationId, Guid.NewGuid(), Guid.NewGuid(), now))).WaitAsync(CallTimeout));

        await held.CommitAsync();

        Assert.Equal(AccessRequestCreateOutcome.PendingRequestExists, await blocked.WaitAsync(CallTimeout));
    }

    private static Task<AccessRequestCreateOutcome> SubmitAutoApprovedAsync(
        IAccessRequestRepository accessRequestRepository, AccessRequest request)
    {
        request.Action = AccessRequestAction.Approved;
        request.ActionDate = request.CreationDate;
        return accessRequestRepository.CreateAutoApprovedAsync(request, new AccessDecision
        {
            Id = CombGuid.Generate(),
            AccessRequestId = request.Id,
            DeciderKind = AccessDeciderKind.Automatic,
            Verdict = AccessDecisionVerdict.Approve,
            CreationDate = request.CreationDate,
        });
    }

    private static AccessRequest BuildOpenRequest(Guid organizationId, Guid requesterId, Guid cipherId, DateTime now)
        => new()
        {
            Id = CombGuid.Generate(),
            OrganizationId = organizationId,
            CollectionId = Guid.NewGuid(),
            CipherId = cipherId,
            RequesterId = requesterId,
            NotBefore = now,
            NotAfter = now.AddHours(1),
            Reason = "audit",
            CreationDate = now,
        };

    private static async Task<AccessRequest> CreateApprovedAsync(IAccessRequestRepository accessRequestRepository,
        Guid organizationId, Guid requesterId, Guid cipherId, DateTime now)
    {
        var request = BuildOpenRequest(organizationId, requesterId, cipherId, now);
        request.NotBefore = now.AddMinutes(-1);
        request.Action = AccessRequestAction.Approved;
        request.ActionDate = now;
        return await accessRequestRepository.CreateAsync(request);
    }

    private static AccessLease BuildLeaseFor(AccessRequest request, DateTime now)
        => new()
        {
            Id = CombGuid.Generate(),
            AccessRequestId = request.Id,
            OrganizationId = request.OrganizationId,
            CollectionId = request.CollectionId,
            CipherId = request.CipherId,
            RequesterId = request.RequesterId,
            Action = AccessLeaseAction.None,
            NotBefore = now,
            NotAfter = request.NotAfter,
            CreationDate = now,
        };
}
