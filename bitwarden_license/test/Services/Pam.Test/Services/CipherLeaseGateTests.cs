using System.Runtime.CompilerServices;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data;
using Bit.Core.Models.Data.Organizations;
using Bit.Core.Repositories;
using Bit.Core.Vault.Entities;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Engine;
using Bit.Services.Pam.Models;
using Bit.Services.Pam.Models.Conditions;
using Bit.Services.Pam.Services;
using Bit.Test.Common.AutoFixture;
using Bitwarden.Server.Sdk.Features;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Bit.Services.Pam.Test.Services;

/// <summary>
/// The read, write-return and mutation decisions, asserted through the interface only. The structural "which ciphers are
/// gated" rule is exercised via <see cref="CipherLeaseGate.AuthorizeReadManyAsync(Guid, IEnumerable{Cipher}, IEnumerable{CollectionDetails}, IDictionary{Guid, IGrouping{Guid, CollectionCipher}})" />
/// rather than a public helper, so these tests stay pinned to what callers can actually reach.
/// </summary>
public class CipherLeaseGateTests
{
    private static readonly DateTime _now = new(2026, 6, 5, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The organization every cipher fixture below belongs to, and the one licensing is resolved against.
    /// </summary>
    private static readonly Guid _organizationId = Guid.NewGuid();

    [Fact]
    public async Task AuthorizeReadAsync_FlagOff_AuthorizesWithoutQuerying()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        var access = await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
        // The flag-off path must cost nothing: no rule resolve, no lease read.
        await sutProvider.GetDependency<IGoverningRuleResolver>()
            .DidNotReceiveWithAnyArgs().ResolveAsync(default, default, default!);
        await sutProvider.GetDependency<IAccessLeaseRepository>()
            .DidNotReceiveWithAnyArgs().GetActiveByRequesterIdCipherIdAsync(default, default, default);
    }

    [Fact]
    public async Task AuthorizeReadAsync_NotGated_AuthorizesWithoutReadingLeases()
    {
        var (sutProvider, userId, cipherId) = Setup();
        NotGated(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
        // Resolving first means the common case — a cipher no rule governs — never pays for a lease query.
        await sutProvider.GetDependency<IAccessLeaseRepository>()
            .DidNotReceiveWithAnyArgs().GetActiveByRequesterIdCipherIdAsync(default, default, default);
    }

    [Fact]
    public async Task AuthorizeReadAsync_GatedNoLease_ReturnsNull()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);

        Assert.Null(await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId }));
    }

    [Fact]
    public async Task AuthorizeReadAsync_GatedWithActiveLease_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeReadAsync_ReadsLeaseValidityAtTheTimeProvidersNow()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);

        await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        // Lease expiry is evaluated against TimeProvider, not DateTime.UtcNow.
        await sutProvider.GetDependency<IAccessLeaseRepository>().Received(1)
            .GetActiveByRequesterIdCipherIdAsync(userId, cipherId, _now);
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_FlagOff_AuthorizesEverything()
    {
        var (sutProvider, userId, gatedCipherId) = Setup(enabled: false);
        var leasingCollectionId = Guid.NewGuid();

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(
            userId,
            [new Cipher { Id = gatedCipherId, OrganizationId = _organizationId }],
            [LeasingCollection(leasingCollectionId)],
            Group(new CollectionCipher { CipherId = gatedCipherId, CollectionId = leasingCollectionId }));

        Assert.True(access.Authorizes(gatedCipherId));
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_AuthorizesNonGatedOnly()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        var leasingCollectionId = Guid.NewGuid();
        var plainCipherId = Guid.NewGuid();

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(
            userId,
            [new Cipher { Id = gatedCipherId, OrganizationId = _organizationId }, new Cipher { Id = plainCipherId, OrganizationId = _organizationId }],
            [LeasingCollection(leasingCollectionId)],
            Group(new CollectionCipher { CipherId = gatedCipherId, CollectionId = leasingCollectionId }));

        Assert.False(access.Authorizes(gatedCipherId));
        Assert.True(access.Authorizes(plainCipherId));
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_GatedWithActiveLease_StillWithheld()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        var leasingCollectionId = Guid.NewGuid();
        Gated(sutProvider, userId, gatedCipherId);
        HasActiveLease(sutProvider, userId, gatedCipherId);

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(
            userId,
            [new Cipher { Id = gatedCipherId, OrganizationId = _organizationId }],
            [LeasingCollection(leasingCollectionId)],
            Group(new CollectionCipher { CipherId = gatedCipherId, CollectionId = leasingCollectionId }));

        // A held lease does not widen a bulk read.
        Assert.False(access.Authorizes(gatedCipherId));
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_AlsoReachableThroughPlainCollection_NotGated()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var leasingCollectionId = Guid.NewGuid();
        var plainCollectionId = Guid.NewGuid();

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(
            userId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }],
            [LeasingCollection(leasingCollectionId), PlainCollection(plainCollectionId)],
            Group(
                new CollectionCipher { CipherId = cipherId, CollectionId = leasingCollectionId },
                new CollectionCipher { CipherId = cipherId, CollectionId = plainCollectionId }));

        // Reachable through an ungoverned path, so nothing to withhold.
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_NoCollectionsLoaded_AuthorizesEverything()
    {
        var (sutProvider, userId, cipherId) = Setup();

        // Null means not loaded, equivalent to empty.
        var access = await sutProvider.Sut.AuthorizeReadManyAsync(
            userId, [new Cipher { Id = cipherId, OrganizationId = _organizationId }], null, null);

        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_UserOwnedCipherWithNoMapping_NotGated()
    {
        var (sutProvider, userId, userOwnedCipherId) = Setup();
        var leasingCollectionId = Guid.NewGuid();

        // The caller has a leasing collection, but this cipher is reachable through no collection at all.
        var access = await sutProvider.Sut.AuthorizeReadManyAsync(
            userId,
            [new Cipher { Id = userOwnedCipherId }],
            [LeasingCollection(leasingCollectionId)],
            Group());

        Assert.True(access.Authorizes(userOwnedCipherId));
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_GovernedOnlyByDisabledRule_NotGated()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var disabledRuleCollectionId = Guid.NewGuid();

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(
            userId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }],
            [DisabledRuleCollection(disabledRuleCollectionId)],
            Group(new CollectionCipher { CipherId = cipherId, CollectionId = disabledRuleCollectionId }));

        // The resolver drops a disabled rule, so it gates nothing here either.
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_AlsoReachableThroughDisabledRuleCollection_NotGated()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var leasingCollectionId = Guid.NewGuid();
        var disabledRuleCollectionId = Guid.NewGuid();

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(
            userId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }],
            [LeasingCollection(leasingCollectionId), DisabledRuleCollection(disabledRuleCollectionId)],
            Group(
                new CollectionCipher { CipherId = cipherId, CollectionId = leasingCollectionId },
                new CollectionCipher { CipherId = cipherId, CollectionId = disabledRuleCollectionId }));

        // A disabled rule's collection is as ungoverned as a plain one.
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_SelfLoading_FlagOff_LoadsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(userId, [new Cipher { Id = cipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(cipherId));
        // The whole point of this overload's contract: flag off stays query-free.
        await sutProvider.GetDependency<ICollectionRepository>()
            .DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
        await sutProvider.GetDependency<ICollectionCipherRepository>()
            .DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_SelfLoading_LoadsOnceAndWithholdsGated()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        var leasingCollectionId = Guid.NewGuid();
        var plainCipherId = Guid.NewGuid();
        sutProvider.GetDependency<ICollectionRepository>().GetManyByUserIdAsync(userId)
            .Returns([LeasingCollection(leasingCollectionId)]);
        sutProvider.GetDependency<ICollectionCipherRepository>().GetManyByUserIdAsync(userId)
            .Returns([new CollectionCipher { CipherId = gatedCipherId, CollectionId = leasingCollectionId }]);

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(
            userId, [new Cipher { Id = gatedCipherId, OrganizationId = _organizationId }, new Cipher { Id = plainCipherId, OrganizationId = _organizationId }]);

        Assert.False(access.Authorizes(gatedCipherId));
        Assert.True(access.Authorizes(plainCipherId));
        await sutProvider.GetDependency<ICollectionRepository>().Received(1).GetManyByUserIdAsync(userId);
        await sutProvider.GetDependency<ICollectionCipherRepository>().Received(1).GetManyByUserIdAsync(userId);
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_SelfLoading_GovernedOnlyByDisabledRule_NotGated()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var disabledRuleCollectionId = Guid.NewGuid();
        sutProvider.GetDependency<ICollectionRepository>().GetManyByUserIdAsync(userId)
            .Returns([DisabledRuleCollection(disabledRuleCollectionId)]);
        sutProvider.GetDependency<ICollectionCipherRepository>().GetManyByUserIdAsync(userId)
            .Returns([new CollectionCipher { CipherId = cipherId, CollectionId = disabledRuleCollectionId }]);

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(userId, [new Cipher { Id = cipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeIgnoringLeaseAsync_FlagOff_AuthorizesWithoutQuerying()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        var access = await sutProvider.Sut.AuthorizeIgnoringLeaseAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IGoverningRuleResolver>()
            .DidNotReceiveWithAnyArgs().ResolveAsync(default, default, default!);
    }

    [Fact]
    public async Task AuthorizeIgnoringLeaseAsync_NotGated_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        NotGated(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.AuthorizeIgnoringLeaseAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    /// <remarks>
    /// A lease widens the single read, not the echo of a mutation.
    /// </remarks>
    [Fact]
    public async Task AuthorizeIgnoringLeaseAsync_GatedWithActiveLease_Withholds()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.AuthorizeIgnoringLeaseAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.Null(access);
    }

    [Fact]
    public async Task AuthorizeIgnoringLeaseAsync_GatedNoLease_Withholds()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.AuthorizeIgnoringLeaseAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.Null(access);
    }

    [Fact]
    public async Task AuthorizeIgnoringLeaseAsync_Gated_DoesNotReadLeases()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);

        await sutProvider.Sut.AuthorizeIgnoringLeaseAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        // Lease state cannot change the answer, so paying for the query would be waste.
        await sutProvider.GetDependency<IAccessLeaseRepository>()
            .DidNotReceiveWithAnyArgs().GetActiveByRequesterIdCipherIdAsync(default, default, default);
    }

    [Fact]
    public async Task AuthorizeAdminIgnoringLeaseAsync_FlagOff_AuthorizesWithoutQuerying()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        var access = await sutProvider.Sut.AuthorizeAdminIgnoringLeaseAsync(
            userId, Guid.NewGuid(), new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetGatingCollectionIdsAsync(default);
    }

    [Fact]
    public async Task AuthorizeAdminIgnoringLeaseAsync_NotGated_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var organizationId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, organizationId, Guid.NewGuid());
        CipherIsInCollections(sutProvider, cipherId, Guid.NewGuid());

        var access = await sutProvider.Sut.AuthorizeAdminIgnoringLeaseAsync(
            userId, organizationId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeAdminIgnoringLeaseAsync_GatedWithActiveLease_Withholds()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var organizationId = Guid.NewGuid();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);
        HasActiveLease(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.AuthorizeAdminIgnoringLeaseAsync(
            userId, organizationId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.Null(access);
        await sutProvider.GetDependency<IAccessLeaseRepository>()
            .DidNotReceiveWithAnyArgs().GetActiveByRequesterIdCipherIdAsync(default, default, default);
    }

    [Fact]
    public async Task AuthorizeAdminIgnoringLeaseAsync_DisabledRule_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var organizationId = Guid.NewGuid();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, organizationId, collectionId, ruleEnabled: false);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        var access = await sutProvider.Sut.AuthorizeAdminIgnoringLeaseAsync(
            userId, organizationId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task EnsureCanMutateAsync_FlagOff_AuthorizesWithoutQuerying()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        var access = await sutProvider.Sut.EnsureCanMutateAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IGoverningRuleResolver>()
            .DidNotReceiveWithAnyArgs().ResolveAsync(default, default, default!);
        await sutProvider.GetDependency<IAccessLeaseRepository>()
            .DidNotReceiveWithAnyArgs().GetActiveByRequesterIdCipherIdAsync(default, default, default);
    }

    [Fact]
    public async Task EnsureCanMutateAsync_NotGated_AuthorizesWithoutReadingLeases()
    {
        var (sutProvider, userId, cipherId) = Setup();
        NotGated(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.EnsureCanMutateAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IAccessLeaseRepository>()
            .DidNotReceiveWithAnyArgs().GetActiveByRequesterIdCipherIdAsync(default, default, default);
    }

    [Fact]
    public async Task EnsureCanMutateAsync_GatedNoLease_ThrowsNotFound()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);

        // NotFound, not forbidden: a write attempt must not confirm that a credential the caller cannot
        // reach exists.
        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.EnsureCanMutateAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId }));
    }

    [Fact]
    public async Task EnsureCanMutateAsync_GatedWithActiveLease_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.EnsureCanMutateAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        // The lease exists to grant this access; a write emits no secret, so holding one permits the edit.
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task EnsureCanMutateAsync_ReadsLeaseValidityAtTheTimeProvidersNow()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);

        await sutProvider.Sut.EnsureCanMutateAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        await sutProvider.GetDependency<IAccessLeaseRepository>().Received(1)
            .GetActiveByRequesterIdCipherIdAsync(userId, cipherId, _now);
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_FlagOff_AuthorizesWithoutQuerying()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        var access = await sutProvider.Sut.EnsureCanMutateManyAsync(userId, [new Cipher { Id = cipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<ICollectionRepository>()
            .DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
        await sutProvider.GetDependency<IAccessLeaseRepository>()
            .DidNotReceiveWithAnyArgs().GetManyActiveByRequesterIdAsync(default, default);
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_NoCiphers_AuthorizesNothingAndQueriesNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();

        var access = await sutProvider.Sut.EnsureCanMutateManyAsync(userId, []);

        Assert.False(access.Authorizes(cipherId));
        await sutProvider.GetDependency<ICollectionRepository>()
            .DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
        await sutProvider.GetDependency<IAccessLeaseRepository>()
            .DidNotReceiveWithAnyArgs().GetManyActiveByRequesterIdAsync(default, default);
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_NoneGated_AuthorizesEveryCipherWithoutReadingLeases()
    {
        var (sutProvider, userId, firstCipherId) = Setup();
        var secondCipherId = Guid.NewGuid();
        CallerGates(sutProvider, userId);

        var access = await sutProvider.Sut.EnsureCanMutateManyAsync(
            userId, [new Cipher { Id = firstCipherId, OrganizationId = _organizationId }, new Cipher { Id = secondCipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(firstCipherId));
        Assert.True(access.Authorizes(secondCipherId));
        await sutProvider.GetDependency<IAccessLeaseRepository>()
            .DidNotReceiveWithAnyArgs().GetManyActiveByRequesterIdAsync(default, default);
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_OneGatedNoLease_ThrowsNotFoundForTheWholeBatch()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        var plainCipherId = Guid.NewGuid();
        CallerGates(sutProvider, userId, gatedCipherId);
        HasNoActiveLeases(sutProvider, userId);

        // All-or-nothing: a half-applied bulk delete would leave the caller unable to tell what happened.
        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanMutateManyAsync(
            userId, [new Cipher { Id = plainCipherId, OrganizationId = _organizationId }, new Cipher { Id = gatedCipherId, OrganizationId = _organizationId }]));
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_GatedWithActiveLease_Authorizes()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        CallerGates(sutProvider, userId, gatedCipherId);
        HasActiveLeasesFor(sutProvider, userId, gatedCipherId);

        var access = await sutProvider.Sut.EnsureCanMutateManyAsync(
            userId, [new Cipher { Id = gatedCipherId, OrganizationId = _organizationId }]);

        // Deliberately unlike the bulk *read*, which withholds a gated cipher whatever the lease state.
        Assert.True(access.Authorizes(gatedCipherId));
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_GovernedOnlyByDisabledRule_NotGated()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var disabledRuleCollectionId = Guid.NewGuid();
        sutProvider.GetDependency<ICollectionRepository>().GetManyByUserIdAsync(userId)
            .Returns([DisabledRuleCollection(disabledRuleCollectionId)]);
        sutProvider.GetDependency<ICollectionCipherRepository>().GetManyByUserIdAsync(userId)
            .Returns([new CollectionCipher { CipherId = cipherId, CollectionId = disabledRuleCollectionId }]);

        var access = await sutProvider.Sut.EnsureCanMutateManyAsync(userId, [new Cipher { Id = cipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_QueryCountIsIndependentOfBatchSize()
    {
        var (sutProvider, userId, firstCipherId) = Setup();
        var secondCipherId = Guid.NewGuid();
        var plainCipherId = Guid.NewGuid();
        CallerGates(sutProvider, userId, firstCipherId, secondCipherId);
        HasActiveLeasesFor(sutProvider, userId, firstCipherId, secondCipherId);

        // MoveManyAsync forwards request ids straight through, so duplicates reach the gate.
        await sutProvider.Sut.EnsureCanMutateManyAsync(userId,
        [
            new Cipher { Id = firstCipherId, OrganizationId = _organizationId }, new Cipher { Id = secondCipherId, OrganizationId = _organizationId },
            new Cipher { Id = plainCipherId, OrganizationId = _organizationId }, new Cipher { Id = firstCipherId, OrganizationId = _organizationId }
        ]);

        await sutProvider.GetDependency<ICollectionRepository>().Received(1).GetManyByUserIdAsync(userId);
        await sutProvider.GetDependency<ICollectionCipherRepository>().Received(1).GetManyByUserIdAsync(userId);
        await sutProvider.GetDependency<IAccessLeaseRepository>().Received(1)
            .GetManyActiveByRequesterIdAsync(userId, _now);
        await sutProvider.GetDependency<IGoverningRuleResolver>()
            .DidNotReceiveWithAnyArgs().ResolveAsync(default, default, default!);
    }

    [Fact]
    public void AuthorizeAccessConnectorRotationRead_FlagOn_AuthorizesOnlyThatCipherWithoutQuerying()
    {
        var (sutProvider, _, cipherId) = Setup();

        var access = sutProvider.Sut.AuthorizeAccessConnectorRotationRead(
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.True(access.Authorizes(cipherId));
        Assert.False(access.Authorizes(Guid.NewGuid()));
        sutProvider.GetDependency<IGoverningRuleResolver>()
            .DidNotReceiveWithAnyArgs().ResolveAsync(default, default, default!);
        sutProvider.GetDependency<IAccessLeaseRepository>()
            .DidNotReceiveWithAnyArgs().GetActiveByRequesterIdCipherIdAsync(default, default, default);
    }

    [Fact]
    public void AuthorizeAccessConnectorRotationRead_FlagOff_Unrestricted()
    {
        var (sutProvider, _, cipherId) = Setup(enabled: false);

        var access = sutProvider.Sut.AuthorizeAccessConnectorRotationRead(
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.True(access.Authorizes(cipherId));
        Assert.True(access.Authorizes(Guid.NewGuid()));
    }

    [Fact]
    public void UnrestrictedForWholeVaultExport_AuthorizesAnyCipher()
    {
        var (sutProvider, _, _) = Setup();

        var access = sutProvider.Sut.UnrestrictedForWholeVaultExport();

        Assert.True(access.Authorizes(Guid.NewGuid()));
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_FlagOff_AuthorizesWithoutQuerying()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, Guid.NewGuid(), new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetGatingCollectionIdsAsync(default);
    }

    /// <remarks>
    /// The decision an administrator's assignments must not reach. The caller is assigned to nothing, which
    /// is what the member paths read as "not gated" — this must still withhold.
    /// </remarks>
    [Fact]
    public async Task AuthorizeAdminReadAsync_GatedAndCallerAssignedToNothing_Withholds()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var organizationId = Guid.NewGuid();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);
        // The member paths would resolve nothing for this caller and let it through.
        NotGated(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, organizationId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.Null(access);
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_GatedWithActiveLease_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        // The route organization, which is what the admin read resolves licensing against.
        var organizationId = _organizationId;
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);
        HasActiveLease(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, organizationId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeReadAsync_GatedWithActiveLease_Unlicensed_Blocks()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);
        Unlicensed(sutProvider);

        // A lease minted before the license was withdrawn is not an exemption.
        Assert.Null(await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId }));
    }

    [Fact]
    public async Task AuthorizeReadAsync_GatedWithActiveLease_Unlicensed_DoesNotReadTheLease()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        Unlicensed(sutProvider);

        await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        // The entitlement is settled from claims, so an unlicensed caller costs one query fewer, not one more.
        await sutProvider.GetDependency<IAccessLeaseRepository>().DidNotReceiveWithAnyArgs()
            .GetActiveByRequesterIdCipherIdAsync(default, default, default);
    }

    [Fact]
    public async Task AuthorizeReadAsync_NotGated_Unlicensed_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        NotGated(sutProvider, userId, cipherId);
        Unlicensed(sutProvider);

        // Licensing narrows what a lease can release; it does not gate a cipher no rule governs.
        var access = await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task EnsureCanMutateAsync_GatedWithActiveLease_Unlicensed_Throws()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);
        Unlicensed(sutProvider);

        // A lease that no longer releases the credential does not authorize writing it either.
        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.EnsureCanMutateAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId }));
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_GatedWithActiveLease_Unlicensed_Throws()
    {
        var (sutProvider, userId, cipherId) = Setup();
        CallerGates(sutProvider, userId, cipherId);
        HasActiveLeasesFor(sutProvider, userId, cipherId);
        Unlicensed(sutProvider);

        // Licensing is read off the lease, so a cipher passed without its organization is still covered.
        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.EnsureCanMutateManyAsync(userId, [new Cipher { Id = cipherId, OrganizationId = _organizationId }]));
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_GatedWithActiveLease_Unlicensed_Blocks()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);
        HasActiveLease(sutProvider, userId, cipherId);
        Unlicensed(sutProvider);

        // Licensing applies to admins too.
        Assert.Null(await sutProvider.Sut.AuthorizeAdminReadAsync(
            userId, _organizationId, new Cipher { Id = cipherId, OrganizationId = _organizationId }));
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_DisabledRule_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var organizationId = Guid.NewGuid();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, organizationId, collectionId, ruleEnabled: false);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, organizationId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    /// <remarks>
    /// An unassigned cipher sits in no collection, so nothing gates it; the admin endpoints reach it via <c>CanAccessUnassignedCiphersAsync</c>.
    /// </remarks>
    [Fact]
    public async Task AuthorizeAdminReadAsync_UnassignedCipher_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var organizationId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, organizationId, Guid.NewGuid());
        CipherIsInCollections(sutProvider, cipherId);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, organizationId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_AlsoInAPlainCollection_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var organizationId = Guid.NewGuid();
        var leasingCollectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, organizationId, leasingCollectionId);
        CipherIsInCollections(sutProvider, cipherId, leasingCollectionId, Guid.NewGuid());

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, organizationId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    /// <remarks>
    /// The bulk decision strips every gated cipher whatever the lease state, matching the member bulk rule:
    /// secrets are released one cipher at a time.
    /// </remarks>
    [Fact]
    public async Task AuthorizeAdminReadManyAsync_StripsGatedEvenWithAnActiveLease()
    {
        var (sutProvider, userId, _) = Setup();
        var organizationId = Guid.NewGuid();
        var leasingCollectionId = Guid.NewGuid();
        var plainCollectionId = Guid.NewGuid();
        var gatedCipherId = Guid.NewGuid();
        var plainCipherId = Guid.NewGuid();

        OrganizationLeasingCollection(sutProvider, organizationId, leasingCollectionId);
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetManyByOrganizationIdAsync(organizationId)
            .Returns(new List<CollectionCipher>
            {
                new() { CipherId = gatedCipherId, CollectionId = leasingCollectionId },
                new() { CipherId = plainCipherId, CollectionId = plainCollectionId },
            });
        HasActiveLease(sutProvider, userId, gatedCipherId);

        var access = await sutProvider.Sut.AuthorizeAdminReadManyAsync(userId, organizationId,
            [new Cipher { Id = gatedCipherId, OrganizationId = _organizationId }, new Cipher { Id = plainCipherId, OrganizationId = _organizationId }]);

        Assert.False(access.Authorizes(gatedCipherId));
        Assert.True(access.Authorizes(plainCipherId));
    }

    [Fact]
    public async Task AuthorizeAdminReadManyAsync_NoEnabledRules_AuthorizesEverything()
    {
        var (sutProvider, userId, _) = Setup();
        var organizationId = Guid.NewGuid();
        var cipherId = Guid.NewGuid();
        sutProvider.GetDependency<IGatingCollectionResolver>()
            .GetGatingCollectionIdsAsync(organizationId)
            .Returns(new HashSet<Guid>());

        var access = await sutProvider.Sut.AuthorizeAdminReadManyAsync(userId, organizationId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<ICollectionCipherRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByOrganizationIdAsync(default);
    }

    [Theory]
    [InlineData(OrganizationUserType.Owner)]
    [InlineData(OrganizationUserType.Admin)]
    public async Task AuthorizeAdminReadAsync_ExemptAdmin_AuthorizesGatedWithoutReadingLeases(OrganizationUserType type)
    {
        var (sutProvider, userId, cipherId) = Setup();
        CallerHasRole(sutProvider, _organizationId, type, allowAdminAccessToAllCollectionItems: true);
        var leasingCollectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, leasingCollectionId);
        CipherIsInCollections(sutProvider, cipherId, leasingCollectionId);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IAccessLeaseRepository>().DidNotReceiveWithAnyArgs()
            .GetActiveByRequesterIdCipherIdAsync(default, default, default);
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_OwnerWithoutAdminAccessToAllItems_GatedNoLease_Withholds()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Owner, allowAdminAccessToAllCollectionItems: false);
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.Null(access);
    }

    /// <remarks>
    /// Edit any collection reaches every item, but only Owners and Admins are exempt.
    /// </remarks>
    [Fact]
    public async Task AuthorizeAdminReadAsync_CustomUser_GatedNoLease_Withholds()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Custom, allowAdminAccessToAllCollectionItems: true);
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.Null(access);
    }

    [Fact]
    public async Task AuthorizeAdminReadManyAsync_ExemptAdmin_AuthorizesGatedWithoutQuerying()
    {
        var (sutProvider, userId, cipherId) = Setup();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Admin, allowAdminAccessToAllCollectionItems: true);
        OrganizationGates(sutProvider, _organizationId, cipherId);

        var access = await sutProvider.Sut.AuthorizeAdminReadManyAsync(userId, _organizationId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<ICollectionCipherRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByOrganizationIdAsync(default);
    }

    [Fact]
    public async Task AuthorizeAdminIgnoringLeaseAsync_ExemptAdmin_AuthorizesGated()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Owner, allowAdminAccessToAllCollectionItems: true);
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        var access = await sutProvider.Sut.AuthorizeAdminIgnoringLeaseAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task EnsureCanMutateAsAdminAsync_FlagOff_AuthorizesWithoutQuerying()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        var access = await sutProvider.Sut.EnsureCanMutateAsAdminAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetGatingCollectionIdsAsync(default);
    }

    /// <remarks>
    /// The member decision reads an unassigned caller's cipher as not gated; the admin decision must not.
    /// </remarks>
    [Fact]
    public async Task EnsureCanMutateAsAdminAsync_GatedAndCallerAssignedToNothing_ThrowsNotFound()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);
        NotGated(sutProvider, userId, cipherId);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanMutateAsAdminAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId }));
    }

    [Fact]
    public async Task EnsureCanMutateAsAdminAsync_GatedWithActiveLease_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);
        HasActiveLease(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.EnsureCanMutateAsAdminAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task EnsureCanMutateAsAdminAsync_ExemptAdmin_AuthorizesGated()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Admin, allowAdminAccessToAllCollectionItems: true);
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        var access = await sutProvider.Sut.EnsureCanMutateAsAdminAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task EnsureCanMutateAsAdminAsync_PersonalCipher_AuthorizesWithoutQuerying()
    {
        var (sutProvider, userId, cipherId) = Setup();

        var access = await sutProvider.Sut.EnsureCanMutateAsAdminAsync(userId, new Cipher { Id = cipherId });

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetGatingCollectionIdsAsync(default);
    }

    [Fact]
    public async Task EnsureCanMutateManyAsAdminAsync_FlagOff_AuthorizesWithoutQuerying()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        var access = await sutProvider.Sut.EnsureCanMutateManyAsAdminAsync(userId, _organizationId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetGatingCollectionIdsAsync(default);
    }

    [Fact]
    public async Task EnsureCanMutateManyAsAdminAsync_OneGatedNoLease_ThrowsNotFoundForTheWholeBatch()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        var plainCipherId = Guid.NewGuid();
        OrganizationGates(sutProvider, _organizationId, gatedCipherId);
        HasNoActiveLeases(sutProvider, userId);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanMutateManyAsAdminAsync(userId,
            _organizationId, [new Cipher { Id = gatedCipherId, OrganizationId = _organizationId }, new Cipher { Id = plainCipherId, OrganizationId = _organizationId }]));
    }

    [Fact]
    public async Task EnsureCanMutateManyAsAdminAsync_GatedWithActiveLease_Authorizes()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        var plainCipherId = Guid.NewGuid();
        OrganizationGates(sutProvider, _organizationId, gatedCipherId);
        HasActiveLeasesFor(sutProvider, userId, gatedCipherId);

        var access = await sutProvider.Sut.EnsureCanMutateManyAsAdminAsync(userId, _organizationId,
            [new Cipher { Id = gatedCipherId, OrganizationId = _organizationId }, new Cipher { Id = plainCipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(gatedCipherId));
        Assert.True(access.Authorizes(plainCipherId));
    }

    [Fact]
    public async Task EnsureCanMutateManyAsAdminAsync_ExemptAdmin_AuthorizesWithoutQuerying()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Owner, allowAdminAccessToAllCollectionItems: true);
        OrganizationGates(sutProvider, _organizationId, gatedCipherId);

        var access = await sutProvider.Sut.EnsureCanMutateManyAsAdminAsync(userId, _organizationId,
            [new Cipher { Id = gatedCipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(gatedCipherId));
        await sutProvider.GetDependency<ICollectionCipherRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByOrganizationIdAsync(default);
        await sutProvider.GetDependency<IAccessLeaseRepository>().DidNotReceiveWithAnyArgs()
            .GetManyActiveByRequesterIdAsync(default, default);
    }

    [Fact]
    public async Task AuthorizeReadAsync_PersonalCipher_AuthorizesWithoutResolving()
    {
        var (sutProvider, userId, cipherId) = Setup();

        var access = await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, UserId = userId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IGoverningRuleResolver>()
            .DidNotReceiveWithAnyArgs().ResolveAsync(default, default, default!);
    }

    [Fact]
    public async Task AuthorizeReadAsync_OrganizationWithoutPam_AuthorizesWithoutResolving()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        OrganizationAbilityIs(sutProvider, usePam: false);

        var access = await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IGoverningRuleResolver>()
            .DidNotReceiveWithAnyArgs().ResolveAsync(default, default, default!);
    }

    [Fact]
    public async Task AuthorizeReadAsync_OrganizationWithPam_StillGates()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        OrganizationAbilityIs(sutProvider, usePam: true);

        Assert.Null(await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId }));
    }

    [Fact]
    public async Task AuthorizeIgnoringLeaseAsync_OrganizationWithoutPam_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        OrganizationAbilityIs(sutProvider, usePam: false);

        var access = await sutProvider.Sut.AuthorizeIgnoringLeaseAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task EnsureCanMutateAsync_OrganizationWithoutPam_AllowsWithoutLease()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        OrganizationAbilityIs(sutProvider, usePam: false);

        var access = await sutProvider.Sut.EnsureCanMutateAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_InMemory_OrganizationWithoutPam_AuthorizesRuledCollections()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        OrganizationAbilityIs(sutProvider, usePam: false);

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(userId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }],
            [LeasingCollection(collectionId)],
            Group(new CollectionCipher { CipherId = cipherId, CollectionId = collectionId }));

        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_InMemory_OtherOrganizationStillGates()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        var openCipherId = Guid.NewGuid();
        var otherOrganizationId = Guid.NewGuid();
        var gatingCollectionId = Guid.NewGuid();
        var openCollectionId = Guid.NewGuid();
        OrganizationAbilitiesAre(sutProvider,
            new OrganizationAbility { Id = _organizationId, UsePam = true },
            new OrganizationAbility { Id = otherOrganizationId, UsePam = false });
        var openCollection = LeasingCollection(openCollectionId);
        openCollection.OrganizationId = otherOrganizationId;

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(userId,
            [
                new Cipher { Id = gatedCipherId, OrganizationId = _organizationId },
                new Cipher { Id = openCipherId, OrganizationId = otherOrganizationId },
            ],
            [LeasingCollection(gatingCollectionId), openCollection],
            Group(
                new CollectionCipher { CipherId = gatedCipherId, CollectionId = gatingCollectionId },
                new CollectionCipher { CipherId = openCipherId, CollectionId = openCollectionId }));

        Assert.False(access.Authorizes(gatedCipherId));
        Assert.True(access.Authorizes(openCipherId));
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_SelfLoading_OrganizationWithoutPam_LoadsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        CallerGates(sutProvider, userId, cipherId);
        OrganizationAbilityIs(sutProvider, usePam: false);

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(userId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }, new Cipher { Id = Guid.NewGuid(), UserId = userId }]);

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
        await sutProvider.GetDependency<ICollectionCipherRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_SelfLoading_PersonalCiphersOnly_LoadsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(userId, [new Cipher { Id = cipherId, UserId = userId }]);

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
        await sutProvider.GetDependency<ICollectionCipherRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_WithMappings_LoadsOnlyCollectionsAndWithholdsGated()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        var plainCipherId = Guid.NewGuid();
        var leasingCollectionId = Guid.NewGuid();
        sutProvider.GetDependency<ICollectionRepository>().GetManyByUserIdAsync(userId)
            .Returns([LeasingCollection(leasingCollectionId)]);

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(userId,
            [
                new Cipher { Id = gatedCipherId, OrganizationId = _organizationId },
                new Cipher { Id = plainCipherId, OrganizationId = _organizationId },
            ],
            Group(new CollectionCipher { CipherId = gatedCipherId, CollectionId = leasingCollectionId }));

        Assert.False(access.Authorizes(gatedCipherId));
        Assert.True(access.Authorizes(plainCipherId));
        await sutProvider.GetDependency<ICollectionRepository>().Received(1).GetManyByUserIdAsync(userId);
        await sutProvider.GetDependency<ICollectionCipherRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_WithNullMappings_LoadsMappingsAndWithholdsGated()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        var plainCipherId = Guid.NewGuid();
        CallerGates(sutProvider, userId, gatedCipherId);

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(userId,
            [
                new Cipher { Id = gatedCipherId, OrganizationId = _organizationId },
                new Cipher { Id = plainCipherId, OrganizationId = _organizationId },
            ],
            collectionCiphersByCipher: null);

        Assert.False(access.Authorizes(gatedCipherId));
        Assert.True(access.Authorizes(plainCipherId));
        await sutProvider.GetDependency<ICollectionCipherRepository>().Received(1).GetManyByUserIdAsync(userId);
    }

    [Fact]
    public async Task AuthorizeReadManyAsync_WithMappings_OrganizationWithoutPam_LoadsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        OrganizationAbilityIs(sutProvider, usePam: false);

        var access = await sutProvider.Sut.AuthorizeReadManyAsync(userId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }],
            Group(new CollectionCipher { CipherId = cipherId, CollectionId = Guid.NewGuid() }));

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_OrganizationWithoutPam_LoadsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        CallerGates(sutProvider, userId, cipherId);
        HasNoActiveLeases(sutProvider, userId);
        OrganizationAbilityIs(sutProvider, usePam: false);

        var access = await sutProvider.Sut.EnsureCanMutateManyAsync(userId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
        await sutProvider.GetDependency<IAccessLeaseRepository>().DidNotReceiveWithAnyArgs()
            .GetManyActiveByRequesterIdAsync(default, default);
    }

    [Fact]
    public async Task AuthorizeAdminReadManyAsync_OrganizationWithoutPam_LoadsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        OrganizationGates(sutProvider, _organizationId, cipherId);
        OrganizationAbilityIs(sutProvider, usePam: false);

        var access = await sutProvider.Sut.AuthorizeAdminReadManyAsync(userId, _organizationId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }]);

        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetGatingCollectionIdsAsync(default);
        await sutProvider.GetDependency<ICollectionCipherRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByOrganizationIdAsync(default);
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_OrganizationWithoutPam_LoadsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        OrganizationAbilityIs(sutProvider, usePam: false);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetCipherGatingAsync(default, default);
    }

    /// <remarks>
    /// Desktop, mobile, CLI, the browser extension with its flag off, and an unidentified caller all keep what they
    /// are sent, so a lease must not land the secret in their local store.
    /// </remarks>
    [Theory]
    [InlineData(DeviceType.WindowsDesktop)]
    [InlineData(DeviceType.Android)]
    [InlineData(DeviceType.WindowsCLI)]
    [InlineData(DeviceType.ChromeExtension)]
    [InlineData(null)]
    public async Task AuthorizeReadAsync_GatedWithActiveLease_ClientWithoutPartials_ReturnsNull(DeviceType? deviceType)
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, deviceType);
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);

        Assert.Null(await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId }));
        await sutProvider.GetDependency<IAccessLeaseRepository>().DidNotReceiveWithAnyArgs()
            .GetActiveByRequesterIdCipherIdAsync(default, default, default);
    }

    [Fact]
    public async Task AuthorizeReadAsync_GatedWithActiveLease_BrowserExtensionWithFlagOn_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, DeviceType.ChromeExtension, browserPartialCiphersEnabled: true);
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeReadAsync_GatedWithActiveLease_BrowserExtensionBelowMinimumVersion_ReturnsNull()
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, DeviceType.ChromeExtension, browserPartialCiphersEnabled: true, clientVersion: "2026.11.0");
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);

        Assert.Null(await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId }));
        await sutProvider.GetDependency<IAccessLeaseRepository>().DidNotReceiveWithAnyArgs()
            .GetActiveByRequesterIdCipherIdAsync(default, default, default);
    }

    [Fact]
    public async Task AuthorizeReadAsync_NotGated_ClientWithoutPartials_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, DeviceType.WindowsDesktop);
        NotGated(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeReadAsync_OrganizationWithoutPam_ClientWithoutPartials_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, DeviceType.WindowsDesktop);
        Gated(sutProvider, userId, cipherId);
        OrganizationAbilityIs(sutProvider, usePam: false);

        var access = await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_GatedWithActiveLease_ClientWithoutPartials_Withholds()
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, DeviceType.WindowsDesktop);
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);
        HasActiveLease(sutProvider, userId, cipherId);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.Null(access);
    }

    [Theory]
    [InlineData(OrganizationUserType.Owner)]
    [InlineData(OrganizationUserType.Admin)]
    public async Task AuthorizeAdminReadAsync_ExemptAdmin_ClientWithoutPartials_Withholds(OrganizationUserType type)
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, DeviceType.WindowsDesktop);
        var collectionId = Guid.NewGuid();
        CallerHasRole(sutProvider, _organizationId, type, allowAdminAccessToAllCollectionItems: true);
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.Null(access);
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_ExemptAdmin_ClientWithoutPartials_NotGated_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, DeviceType.WindowsDesktop);
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Owner, allowAdminAccessToAllCollectionItems: true);
        OrganizationLeasingCollection(sutProvider, _organizationId, Guid.NewGuid());
        CipherIsInCollections(sutProvider, cipherId, Guid.NewGuid());

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task AuthorizeAdminReadManyAsync_ExemptAdmin_ClientWithoutPartials_StripsGated()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        ClientIs(sutProvider, DeviceType.WindowsDesktop);
        var plainCipherId = Guid.NewGuid();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Admin, allowAdminAccessToAllCollectionItems: true);
        OrganizationGates(sutProvider, _organizationId, gatedCipherId);

        var access = await sutProvider.Sut.AuthorizeAdminReadManyAsync(userId, _organizationId,
        [
            new Cipher { Id = gatedCipherId, OrganizationId = _organizationId },
            new Cipher { Id = plainCipherId, OrganizationId = _organizationId },
        ]);

        Assert.False(access.Authorizes(gatedCipherId));
        Assert.True(access.Authorizes(plainCipherId));
    }

    [Fact]
    public async Task AuthorizeAdminIgnoringLeaseAsync_ExemptAdmin_ClientWithoutPartials_Withholds()
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, DeviceType.WindowsDesktop);
        var collectionId = Guid.NewGuid();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Owner, allowAdminAccessToAllCollectionItems: true);
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        var access = await sutProvider.Sut.AuthorizeAdminIgnoringLeaseAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.Null(access);
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_OrganizationWithoutPam_ClientWithoutPartials_Authorizes()
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, DeviceType.WindowsDesktop);
        OrganizationAbilityIs(sutProvider, usePam: false);

        var access = await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.NotNull(access);
        Assert.True(access.Authorizes(cipherId));
    }

    [Fact]
    public async Task EnsureCanMutateAsync_GatedWithActiveLease_ClientWithoutPartials_ThrowsNotFound()
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, DeviceType.WindowsDesktop);
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            sutProvider.Sut.EnsureCanMutateAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId }));
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_GatedWithActiveLease_ClientWithoutPartials_ThrowsNotFound()
    {
        var (sutProvider, userId, gatedCipherId) = Setup();
        ClientIs(sutProvider, DeviceType.WindowsDesktop);
        CallerGates(sutProvider, userId, gatedCipherId);
        HasActiveLeasesFor(sutProvider, userId, gatedCipherId);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanMutateManyAsync(
            userId, [new Cipher { Id = gatedCipherId, OrganizationId = _organizationId }]));
    }

    [Fact]
    public async Task EnsureCanMutateAsAdminAsync_ExemptAdmin_ClientWithoutPartials_ThrowsNotFound()
    {
        var (sutProvider, userId, cipherId) = Setup();
        ClientIs(sutProvider, DeviceType.WindowsDesktop);
        var collectionId = Guid.NewGuid();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Admin, allowAdminAccessToAllCollectionItems: true);
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanMutateAsAdminAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId }));
    }

    [Fact]
    public async Task GetOrganizationGatedCipherIdsAsync_FlagOff_ReturnsNoneWithoutQuerying()
    {
        var (sutProvider, _, cipherId) = Setup(enabled: false);

        var gated = await sutProvider.Sut.GetOrganizationGatedCipherIdsAsync(_organizationId, [cipherId]);

        Assert.Empty(gated);
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetGatingCollectionIdsAsync(default);
    }

    [Fact]
    public async Task GetOrganizationGatedCipherIdsAsync_OrganizationWithoutPam_ReturnsNoneWithoutResolving()
    {
        var (sutProvider, _, cipherId) = Setup();
        OrganizationAbilityIs(sutProvider, usePam: false);

        var gated = await sutProvider.Sut.GetOrganizationGatedCipherIdsAsync(_organizationId, [cipherId]);

        Assert.Empty(gated);
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetGatingCollectionIdsAsync(default);
    }

    [Fact]
    public async Task GetOrganizationGatedCipherIdsAsync_NoGatingCollection_ReturnsNoneWithoutReadingLinks()
    {
        var (sutProvider, _, cipherId) = Setup();
        OrganizationLeasingCollection(sutProvider, _organizationId, Guid.NewGuid(), ruleEnabled: false);

        var gated = await sutProvider.Sut.GetOrganizationGatedCipherIdsAsync(_organizationId, [cipherId]);

        Assert.Empty(gated);
        await sutProvider.GetDependency<ICollectionCipherRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByCipherIdsAsync(default!);
    }

    [Fact]
    public async Task GetOrganizationGatedCipherIdsAsync_KeepsOnlyCiphersReachableThroughGatingCollectionsAlone()
    {
        var (sutProvider, _, gatedId) = Setup();
        var alsoPlainId = Guid.NewGuid();
        var unassignedId = Guid.NewGuid();
        var gatingCollectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, gatingCollectionId);
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetManyByCipherIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([
                new CollectionCipher { CipherId = gatedId, CollectionId = gatingCollectionId },
                new CollectionCipher { CipherId = alsoPlainId, CollectionId = gatingCollectionId },
                new CollectionCipher { CipherId = alsoPlainId, CollectionId = Guid.NewGuid() },
            ]);

        var gated = await sutProvider.Sut.GetOrganizationGatedCipherIdsAsync(_organizationId,
            [gatedId, alsoPlainId, unassignedId]);

        Assert.Equal([gatedId], gated);
        // Reads the requested ciphers' links, not the whole organization's.
        await sutProvider.GetDependency<ICollectionCipherRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByOrganizationIdAsync(default);
    }

    [Fact]
    public async Task GetOrganizationGatedCipherIdsForExportAsync_FlagOff_ReturnsNoneWithoutQuerying()
    {
        var (sutProvider, _, _) = Setup(enabled: false);

        var gated = await sutProvider.Sut.GetOrganizationGatedCipherIdsForExportAsync(_organizationId);

        Assert.Empty(gated);
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetGatingCollectionIdsAsync(default);
    }

    [Fact]
    public async Task GetOrganizationGatedCipherIdsForExportAsync_OrganizationWithoutPam_ReturnsNoneWithoutResolving()
    {
        var (sutProvider, _, _) = Setup();
        OrganizationAbilityIs(sutProvider, usePam: false);

        var gated = await sutProvider.Sut.GetOrganizationGatedCipherIdsForExportAsync(_organizationId);

        Assert.Empty(gated);
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetGatingCollectionIdsAsync(default);
    }

    [Fact]
    public async Task GetOrganizationGatedCipherIdsForExportAsync_ReadsTheOrganizationsLinksOnce()
    {
        var (sutProvider, _, gatedId) = Setup();
        OrganizationGates(sutProvider, _organizationId, gatedId);

        var gated = await sutProvider.Sut.GetOrganizationGatedCipherIdsForExportAsync(_organizationId);

        Assert.Equal([gatedId], gated);
        await sutProvider.GetDependency<ICollectionCipherRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByCipherIdsAsync(default!);
    }

    [Fact]
    public async Task AuthorizeReadAsync_GatedWithActiveLease_RecordsTheRelease()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        var lease = HasActiveLease(sutProvider, userId, cipherId);

        await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        var recorded = Recorded(sutProvider, AccessAuditEventKind.CredentialAccessed);
        Assert.Equal(userId, recorded.ActorId);
        Assert.Equal(userId, recorded.RequesterId);
        Assert.Equal(cipherId, recorded.CipherId);
        Assert.Equal(lease.CollectionId, recorded.CollectionId);
        Assert.Equal(lease.AccessRequestId, recorded.AccessRequestId);
        Assert.Equal(lease.Id, recorded.AccessLeaseId);
    }

    [Fact]
    public async Task AuthorizeReadAsync_RecordsEveryRelease()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);
        var cipher = new Cipher { Id = cipherId, OrganizationId = _organizationId };

        await sutProvider.Sut.AuthorizeReadAsync(userId, cipher);
        await sutProvider.Sut.AuthorizeReadAsync(userId, cipher);

        await sutProvider.GetDependency<IAccessAuditEventEmitter>().Received(2).EmitAsync(
            Arg.Is<AccessAuditEventData>(e => e.Kind == AccessAuditEventKind.CredentialAccessed));
    }

    [Fact]
    public async Task AuthorizeReadAsync_GatedNoLease_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);

        Assert.Null(await sutProvider.Sut.AuthorizeReadAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId }));

        await RecordedNothing(sutProvider);
    }

    [Fact]
    public async Task AuthorizeReadAsync_NotGated_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        NotGated(sutProvider, userId, cipherId);

        await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        await RecordedNothing(sutProvider);
    }

    [Fact]
    public async Task AuthorizeReadAsync_FlagOff_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        await sutProvider.Sut.AuthorizeReadAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        await RecordedNothing(sutProvider);
    }

    [Fact]
    public async Task EnsureCanReadAttachmentAsync_GatedWithActiveLease_RecordsTheRelease()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        var lease = HasActiveLease(sutProvider, userId, cipherId);

        await sutProvider.Sut.EnsureCanReadAttachmentAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        var recorded = Recorded(sutProvider, AccessAuditEventKind.CredentialAccessed);
        Assert.Equal(cipherId, recorded.CipherId);
        Assert.Equal(lease.Id, recorded.AccessLeaseId);
    }

    [Fact]
    public async Task EnsureCanReadAttachmentAsync_GatedNoLease_ThrowsAndRecordsTheRefusal()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        Gated(sutProvider, userId, cipherId, collectionId);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanReadAttachmentAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId }));

        var recorded = Recorded(sutProvider, AccessAuditEventKind.CredentialAccessDenied);
        Assert.Equal(userId, recorded.ActorId);
        Assert.Equal(cipherId, recorded.CipherId);
        Assert.Equal(collectionId, recorded.CollectionId);
        Assert.Null(recorded.RequesterId);
        Assert.Null(recorded.AccessLeaseId);
    }

    [Fact]
    public async Task EnsureCanReadAttachmentAsync_GatedWithActiveLease_Unlicensed_ThrowsAndRecordsTheRefusal()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);
        Unlicensed(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanReadAttachmentAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId }));

        Assert.Null(Recorded(sutProvider, AccessAuditEventKind.CredentialAccessDenied).AccessLeaseId);
    }

    [Fact]
    public async Task EnsureCanReadAttachmentAsync_NotGated_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        NotGated(sutProvider, userId, cipherId);

        await sutProvider.Sut.EnsureCanReadAttachmentAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        await RecordedNothing(sutProvider);
    }

    [Fact]
    public async Task EnsureCanReadAttachmentAsync_FlagOff_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        await sutProvider.Sut.EnsureCanReadAttachmentAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        await RecordedNothing(sutProvider);
    }

    [Fact]
    public async Task EnsureCanMutateAsync_GatedNoLease_RecordsTheRefusal()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        Gated(sutProvider, userId, cipherId, collectionId);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanMutateAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId }));

        var recorded = Recorded(sutProvider, AccessAuditEventKind.CredentialAccessDenied);
        Assert.Equal(cipherId, recorded.CipherId);
        Assert.Equal(collectionId, recorded.CollectionId);
    }

    /// <remarks>A mutation's write-return withholds the secret, so a mutation releases nothing.</remarks>
    [Fact]
    public async Task EnsureCanMutateAsync_GatedWithActiveLease_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        Gated(sutProvider, userId, cipherId);
        HasActiveLease(sutProvider, userId, cipherId);

        await sutProvider.Sut.EnsureCanMutateAsync(userId, new Cipher { Id = cipherId, OrganizationId = _organizationId });

        await RecordedNothing(sutProvider);
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_RecordsEachGatedCipherWithoutALease()
    {
        var (sutProvider, userId, unleasedCipherId) = Setup();
        var leasedCipherId = Guid.NewGuid();
        var plainCipherId = Guid.NewGuid();
        CallerGates(sutProvider, userId, unleasedCipherId, leasedCipherId);
        HasActiveLeasesFor(sutProvider, userId, leasedCipherId);
        var unleased = new Cipher { Id = unleasedCipherId, OrganizationId = _organizationId };

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanMutateManyAsync(userId,
        [
            unleased,
            unleased,
            new Cipher { Id = leasedCipherId, OrganizationId = _organizationId },
            new Cipher { Id = plainCipherId, OrganizationId = _organizationId },
        ]));

        var recorded = Recorded(sutProvider, AccessAuditEventKind.CredentialAccessDenied);
        Assert.Equal(unleasedCipherId, recorded.CipherId);
        Assert.Equal(userId, recorded.ActorId);
    }

    [Fact]
    public async Task EnsureCanMutateManyAsync_EveryGatedCipherLeased_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        CallerGates(sutProvider, userId, cipherId);
        HasActiveLeasesFor(sutProvider, userId, cipherId);

        await sutProvider.Sut.EnsureCanMutateManyAsync(userId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }]);

        await RecordedNothing(sutProvider);
    }

    [Theory]
    [InlineData(OrganizationUserType.Owner)]
    [InlineData(OrganizationUserType.Admin)]
    public async Task AuthorizeAdminReadAsync_ExemptAdmin_Gated_RecordsTheReleaseWithNoLease(OrganizationUserType type)
    {
        var (sutProvider, userId, cipherId) = Setup();
        CallerHasRole(sutProvider, _organizationId, type, allowAdminAccessToAllCollectionItems: true);
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        var recorded = Recorded(sutProvider, AccessAuditEventKind.CredentialAccessed);
        Assert.Equal(userId, recorded.ActorId);
        Assert.Equal(cipherId, recorded.CipherId);
        Assert.Equal(collectionId, recorded.CollectionId);
        Assert.Null(recorded.RequesterId);
        Assert.Null(recorded.AccessLeaseId);
        Assert.Null(recorded.AccessRequestId);
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_ExemptAdmin_GatedThroughTwoCollections_RecordsNoCollection()
    {
        var (sutProvider, userId, cipherId) = Setup();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Owner, allowAdminAccessToAllCollectionItems: true);
        var collectionId = Guid.NewGuid();
        var otherCollectionId = Guid.NewGuid();
        OrganizationLeasingCollections(sutProvider, _organizationId, collectionId, otherCollectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId, otherCollectionId);

        await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.Null(Recorded(sutProvider, AccessAuditEventKind.CredentialAccessed).CollectionId);
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_ExemptAdmin_NotGated_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Owner, allowAdminAccessToAllCollectionItems: true);
        OrganizationLeasingCollection(sutProvider, _organizationId, Guid.NewGuid());
        CipherIsInCollections(sutProvider, cipherId, Guid.NewGuid());

        await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        await RecordedNothing(sutProvider);
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_OrganizationWithoutPrivilegedControls_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        OrganizationAbilityIs(sutProvider, usePam: false);

        await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        await RecordedNothing(sutProvider);
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetCipherGatingAsync(default, default);
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_GatedWithActiveLease_RecordsTheRelease()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);
        var lease = HasActiveLease(sutProvider, userId, cipherId);

        await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        var recorded = Recorded(sutProvider, AccessAuditEventKind.CredentialAccessed);
        Assert.Equal(lease.Id, recorded.AccessLeaseId);
        Assert.Equal(lease.CollectionId, recorded.CollectionId);
    }

    [Fact]
    public async Task AuthorizeAdminReadAsync_GatedNoLease_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        Assert.Null(await sutProvider.Sut.AuthorizeAdminReadAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId }));

        await RecordedNothing(sutProvider);
    }

    [Fact]
    public async Task EnsureCanReadAttachmentAsAdminAsync_GatedNoLease_ThrowsAndRecordsTheRefusal()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanReadAttachmentAsAdminAsync(userId,
            _organizationId, new Cipher { Id = cipherId, OrganizationId = _organizationId }));

        var recorded = Recorded(sutProvider, AccessAuditEventKind.CredentialAccessDenied);
        Assert.Equal(cipherId, recorded.CipherId);
        Assert.Equal(collectionId, recorded.CollectionId);
    }

    [Fact]
    public async Task EnsureCanReadAttachmentAsAdminAsync_ExemptAdmin_RecordsTheRelease()
    {
        var (sutProvider, userId, cipherId) = Setup();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Admin, allowAdminAccessToAllCollectionItems: true);
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        await sutProvider.Sut.EnsureCanReadAttachmentAsAdminAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        Assert.Null(Recorded(sutProvider, AccessAuditEventKind.CredentialAccessed).AccessLeaseId);
    }

    [Fact]
    public async Task EnsureCanReadAttachmentAsAdminAsync_FlagOff_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup(enabled: false);

        await sutProvider.Sut.EnsureCanReadAttachmentAsAdminAsync(userId, _organizationId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        await RecordedNothing(sutProvider);
    }

    [Fact]
    public async Task EnsureCanMutateAsAdminAsync_GatedNoLease_RecordsTheRefusal()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanMutateAsAdminAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId }));

        Assert.Equal(cipherId, Recorded(sutProvider, AccessAuditEventKind.CredentialAccessDenied).CipherId);
    }

    [Fact]
    public async Task EnsureCanMutateAsAdminAsync_ExemptAdmin_RecordsNothingWithoutQuerying()
    {
        var (sutProvider, userId, cipherId) = Setup();
        CallerHasRole(sutProvider, _organizationId, OrganizationUserType.Owner, allowAdminAccessToAllCollectionItems: true);

        await sutProvider.Sut.EnsureCanMutateAsAdminAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        await RecordedNothing(sutProvider);
        await sutProvider.GetDependency<IGatingCollectionResolver>().DidNotReceiveWithAnyArgs()
            .GetCipherGatingAsync(default, default);
    }

    /// <remarks>A mutation's write-return withholds the secret, so a mutation releases nothing.</remarks>
    [Fact]
    public async Task EnsureCanMutateAsAdminAsync_GatedWithActiveLease_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        var collectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, _organizationId, collectionId);
        CipherIsInCollections(sutProvider, cipherId, collectionId);
        HasActiveLease(sutProvider, userId, cipherId);

        await sutProvider.Sut.EnsureCanMutateAsAdminAsync(userId,
            new Cipher { Id = cipherId, OrganizationId = _organizationId });

        await RecordedNothing(sutProvider);
    }

    [Fact]
    public async Task EnsureCanMutateManyAsAdminAsync_EveryGatedCipherLeased_RecordsNothing()
    {
        var (sutProvider, userId, cipherId) = Setup();
        OrganizationGates(sutProvider, _organizationId, cipherId);
        HasActiveLeasesFor(sutProvider, userId, cipherId);

        await sutProvider.Sut.EnsureCanMutateManyAsAdminAsync(userId, _organizationId,
            [new Cipher { Id = cipherId, OrganizationId = _organizationId }]);

        await RecordedNothing(sutProvider);
    }

    [Fact]
    public async Task EnsureCanMutateManyAsAdminAsync_GatedNoLease_RecordsTheRefusal()
    {
        var (sutProvider, userId, cipherId) = Setup();
        OrganizationGates(sutProvider, _organizationId, cipherId);
        HasNoActiveLeases(sutProvider, userId);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.EnsureCanMutateManyAsAdminAsync(userId,
            _organizationId, [new Cipher { Id = cipherId, OrganizationId = _organizationId }]));

        Assert.Equal(cipherId, Recorded(sutProvider, AccessAuditEventKind.CredentialAccessDenied).CipherId);
    }

    /// <summary>
    /// Sets the cached ability of the organization every fixture belongs to.
    /// </summary>
    private static void OrganizationAbilityIs(SutProvider<CipherLeaseGate> sutProvider, bool usePam) =>
        OrganizationAbilitiesAre(sutProvider, new OrganizationAbility { Id = _organizationId, UsePam = usePam });

    private static void OrganizationAbilitiesAre(SutProvider<CipherLeaseGate> sutProvider,
        params OrganizationAbility[] abilities)
    {
        var cache = sutProvider.GetDependency<IOrganizationAbilityCacheService>();
        foreach (var ability in abilities)
        {
            cache.GetOrganizationAbilityAsync(ability.Id, Arg.Any<CancellationToken>()).Returns(ability);
        }

        cache.GetOrganizationAbilitiesAsync(Arg.Any<IEnumerable<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(ci => (IDictionary<Guid, OrganizationAbility>)abilities
                .Where(a => ci.Arg<IEnumerable<Guid>>().Contains(a.Id))
                .ToDictionary(a => a.Id));
    }

    /// <summary>
    /// Makes <paramref name="collectionId" /> the organization's only gating collection, or leaves the organization
    /// with none when its rule is disabled.
    /// </summary>
    private static void OrganizationLeasingCollection(SutProvider<CipherLeaseGate> sutProvider,
        Guid organizationId, Guid collectionId, bool ruleEnabled = true)
    {
        if (ruleEnabled)
        {
            OrganizationLeasingCollections(sutProvider, organizationId, collectionId);
        }
        else
        {
            OrganizationLeasingCollections(sutProvider, organizationId);
        }
    }

    /// <summary>
    /// Makes <paramref name="collectionIds" /> the organization's gating collections, for both the org-wide set and
    /// the per-cipher read.
    /// </summary>
    private static void OrganizationLeasingCollections(SutProvider<CipherLeaseGate> sutProvider,
        Guid organizationId, params Guid[] collectionIds)
    {
        _gatingFixtures.GetOrCreateValue(sutProvider).GatingCollectionIds[organizationId] = collectionIds.ToHashSet();
        sutProvider.GetDependency<IGatingCollectionResolver>()
            .GetGatingCollectionIdsAsync(organizationId)
            .Returns(collectionIds.ToHashSet());
    }

    /// <summary>
    /// Puts <paramref name="gatedCipherIds" /> in the organization's only gating collection.
    /// </summary>
    private static void OrganizationGates(SutProvider<CipherLeaseGate> sutProvider, Guid organizationId,
        params Guid[] gatedCipherIds)
    {
        var leasingCollectionId = Guid.NewGuid();
        OrganizationLeasingCollection(sutProvider, organizationId, leasingCollectionId);
        sutProvider.GetDependency<ICollectionCipherRepository>().GetManyByOrganizationIdAsync(organizationId)
            .Returns(gatedCipherIds.Select(id => new CollectionCipher { CipherId = id, CollectionId = leasingCollectionId }).ToList());
    }

    private static void CallerHasRole(SutProvider<CipherLeaseGate> sutProvider, Guid organizationId,
        OrganizationUserType type, bool allowAdminAccessToAllCollectionItems)
    {
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organizationId)
            .Returns(new CurrentContextOrganization { Id = organizationId, Type = type });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId, Arg.Any<CancellationToken>())
            .Returns(new OrganizationAbility
            {
                Id = organizationId,
                UsePam = true,
                AllowAdminAccessToAllCollectionItems = allowAdminAccessToAllCollectionItems,
            });
    }

    private static void CipherIsInCollections(SutProvider<CipherLeaseGate> sutProvider, Guid cipherId,
        params Guid[] collectionIds) =>
        _gatingFixtures.GetOrCreateValue(sutProvider).CollectionIdsByCipher[cipherId] = collectionIds;

    /// <summary>
    /// What <see cref="CipherIsInCollections" /> and <see cref="OrganizationLeasingCollections" /> set up, from which
    /// the per-cipher <see cref="IGatingCollectionResolver.GetCipherGatingAsync" /> read is answered.
    /// </summary>
    private sealed class GatingFixture
    {
        public Dictionary<Guid, Guid[]> CollectionIdsByCipher { get; } = new();
        public Dictionary<Guid, ISet<Guid>> GatingCollectionIds { get; } = new();

        public CipherGating GatingOf(Guid organizationId, Guid cipherId)
        {
            var collectionIds = CollectionIdsByCipher.GetValueOrDefault(cipherId) ?? [];
            var gating = GatingCollectionIds.GetValueOrDefault(organizationId) ?? new HashSet<Guid>();
            return new CipherGating(collectionIds, collectionIds.Length > 0 && collectionIds.All(gating.Contains));
        }
    }

    private static readonly ConditionalWeakTable<SutProvider<CipherLeaseGate>, GatingFixture> _gatingFixtures = new();

    private static (SutProvider<CipherLeaseGate> SutProvider, Guid UserId, Guid CipherId) Setup(
        bool enabled = true)
    {
        var sutProvider = new SutProvider<CipherLeaseGate>().WithFakeTimeProvider().Create();
        sutProvider.GetDependency<FakeTimeProvider>().SetUtcNow(_now);
        var gatingFixture = _gatingFixtures.GetOrCreateValue(sutProvider);
        sutProvider.GetDependency<IGatingCollectionResolver>()
            .GetCipherGatingAsync(Arg.Any<Guid>(), Arg.Any<Guid>())
            .Returns(ci => gatingFixture.GatingOf(ci.ArgAt<Guid>(0), ci.ArgAt<Guid>(1)));
        sutProvider.GetDependency<IFeatureService>().IsEnabled(Core.FeatureFlagKeys.Pam).Returns(enabled);
        sutProvider.GetDependency<ICurrentContext>().IpAddress.Returns("198.51.100.7");
        // Licensed by default: every case below is about gating and leases, not entitlement.
        sutProvider.GetDependency<ICurrentContext>().AccessPam(_organizationId).Returns(true);
        // The web vault by default, which can hold partials: client capability has its own cases.
        ClientIs(sutProvider, DeviceType.ChromeBrowser);
        return (sutProvider, Guid.NewGuid(), Guid.NewGuid());
    }

    private static void ClientIs(SutProvider<CipherLeaseGate> sutProvider, DeviceType? deviceType,
        bool browserPartialCiphersEnabled = false,
        string clientVersion = Core.Constants.PamPartialCipherMinimumVersion)
    {
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(deviceType);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion.Returns(new Version(clientVersion));
        sutProvider.GetDependency<IFeatureService>().IsEnabled(Core.FeatureFlagKeys.PamBrowserPartialCiphers)
            .Returns(browserPartialCiphersEnabled);
    }

    private static void Unlicensed(SutProvider<CipherLeaseGate> sutProvider) =>
        sutProvider.GetDependency<ICurrentContext>().AccessPam(_organizationId).Returns(false);

    /// <summary>
    /// Gates the cipher for the caller through <paramref name="collectionId" />, or a fresh collection.
    /// </summary>
    private static void Gated(SutProvider<CipherLeaseGate> sutProvider, Guid userId, Guid cipherId,
        Guid? collectionId = null) =>
        sutProvider.GetDependency<IGoverningRuleResolver>()
            .ResolveAsync(userId, cipherId, Arg.Any<AccessSignals>())
            .Returns(new GoverningRule(_organizationId, collectionId ?? Guid.NewGuid(), RequiresHumanApproval: false,
                Array.Empty<AccessCondition>()));

    private static void NotGated(SutProvider<CipherLeaseGate> sutProvider, Guid userId, Guid cipherId) =>
        sutProvider.GetDependency<IGoverningRuleResolver>()
            .ResolveAsync(userId, cipherId, Arg.Any<AccessSignals>())
            .Returns((GoverningRule?)null);

    /// <summary>
    /// Puts <paramref name="gatedCipherIds" /> in a leasing collection the caller can reach; any other cipher is
    /// reachable through no collection.
    /// </summary>
    private static void CallerGates(SutProvider<CipherLeaseGate> sutProvider, Guid userId, params Guid[] gatedCipherIds)
    {
        var leasingCollectionId = Guid.NewGuid();
        sutProvider.GetDependency<ICollectionRepository>().GetManyByUserIdAsync(userId)
            .Returns([LeasingCollection(leasingCollectionId)]);
        sutProvider.GetDependency<ICollectionCipherRepository>().GetManyByUserIdAsync(userId)
            .Returns(gatedCipherIds.Select(id => new CollectionCipher { CipherId = id, CollectionId = leasingCollectionId }).ToList());
    }

    private static AccessLease HasActiveLease(SutProvider<CipherLeaseGate> sutProvider, Guid userId, Guid cipherId)
    {
        var lease = new AccessLease
        {
            Id = Guid.NewGuid(),
            AccessRequestId = Guid.NewGuid(),
            OrganizationId = _organizationId,
            CollectionId = Guid.NewGuid(),
            CipherId = cipherId,
            RequesterId = userId,
        };
        sutProvider.GetDependency<IAccessLeaseRepository>()
            .GetActiveByRequesterIdCipherIdAsync(userId, cipherId, Arg.Any<DateTime>())
            .Returns(lease);
        return lease;
    }

    private static Task RecordedNothing(SutProvider<CipherLeaseGate> sutProvider) =>
        sutProvider.GetDependency<IAccessAuditEventEmitter>().DidNotReceiveWithAnyArgs().EmitAsync(default!);

    /// <summary>Asserts exactly one event of <paramref name="kind" /> was recorded, and returns it.</summary>
    private static AccessAuditEventData Recorded(SutProvider<CipherLeaseGate> sutProvider, AccessAuditEventKind kind)
    {
        var events = sutProvider.GetDependency<IAccessAuditEventEmitter>().ReceivedCalls()
            .Select(call => (AccessAuditEventData)call.GetArguments()[0]!)
            .ToList();
        var recorded = Assert.Single(events);
        Assert.Equal(kind, recorded.Kind);
        Assert.Equal(AccessAuditEventPhase.Outcome, recorded.Phase);
        Assert.Equal(_now, recorded.OccurredDate);
        Assert.Equal(_organizationId, recorded.OrganizationId);
        return recorded;
    }

    private static void HasActiveLeasesFor(SutProvider<CipherLeaseGate> sutProvider, Guid userId,
        params Guid[] cipherIds) =>
        sutProvider.GetDependency<IAccessLeaseRepository>()
            .GetManyActiveByRequesterIdAsync(userId, Arg.Any<DateTime>())
            .Returns(cipherIds.Select(id => new AccessLease { CipherId = id, OrganizationId = _organizationId }).ToList());

    private static void HasNoActiveLeases(SutProvider<CipherLeaseGate> sutProvider, Guid userId) =>
        HasActiveLeasesFor(sutProvider, userId);

    private static CollectionDetails LeasingCollection(Guid id) =>
        new() { Id = id, OrganizationId = _organizationId, AccessRuleId = Guid.NewGuid(), HasEnabledAccessRule = true };

    /// <summary>
    /// A collection still associated with a rule the admin has switched off.
    /// </summary>
    private static CollectionDetails DisabledRuleCollection(Guid id) =>
        new() { Id = id, AccessRuleId = Guid.NewGuid(), HasEnabledAccessRule = false };

    private static CollectionDetails PlainCollection(Guid id) => new() { Id = id, AccessRuleId = null };

    private static IDictionary<Guid, IGrouping<Guid, CollectionCipher>> Group(
        params CollectionCipher[] collectionCiphers) =>
        collectionCiphers.GroupBy(cc => cc.CipherId).ToDictionary(g => g.Key);
}
