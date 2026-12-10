using Bit.Core;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data;
using Bit.Core.Models.Data.Organizations;
using Bit.Core.Pam.Services;
using Bit.Core.Repositories;
using Bit.Core.Vault.Authorization;
using Bit.Core.Vault.Entities;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Engine;
using Bit.Services.Pam.Models;
using Bitwarden.Server.Sdk.Features;

namespace Bit.Services.Pam.Services;

/// <summary>
/// The commercial <see cref="ICipherLeaseGate" />, replacing <c>UnrestrictedCipherLeaseGate</c> in builds that
/// include this library.
/// </summary>
/// <remarks>
/// A single read releases a gated cipher's secrets to a caller holding a valid active lease; a bulk read never
/// does, since a sync or list would persist the secret in the client's local store. Mutation follows the single
/// read (a lease-holder may edit, delete, restore, or move), but a mutation's write-return follows the bulk read.
///
/// Neither a lease nor the Owner/Admin exemption releases anything to a client that cannot hold the partial shape
/// (see <see cref="PartialCipherSupport" />). Such a client keeps whatever it is sent, and a sync push can lead it to
/// fetch a gated cipher it has no local copy of, so for it every gated cipher stays withheld.
///
/// Every single read that releases a gated cipher is audited, as is every refused attachment download or mutation. A
/// read that returns the partial shape is not.
/// </remarks>
public class CipherLeaseGate : ICipherLeaseGate
{
    private readonly IFeatureService _featureService;
    private readonly IGoverningRuleResolver _resolver;
    private readonly IAccessLeaseRepository _accessLeaseRepository;
    private readonly IGatingCollectionResolver _gatingCollectionResolver;
    private readonly ICollectionRepository _collectionRepository;
    private readonly ICollectionCipherRepository _collectionCipherRepository;
    private readonly ICurrentContext _currentContext;
    private readonly IOrganizationAbilityCacheService _organizationAbilityCacheService;
    private readonly IAccessAuditEventEmitter _accessAuditEventEmitter;
    private readonly TimeProvider _timeProvider;

    public CipherLeaseGate(
        IFeatureService featureService,
        IGoverningRuleResolver resolver,
        IAccessLeaseRepository accessLeaseRepository,
        IGatingCollectionResolver gatingCollectionResolver,
        ICollectionRepository collectionRepository,
        ICollectionCipherRepository collectionCipherRepository,
        ICurrentContext currentContext,
        IOrganizationAbilityCacheService organizationAbilityCacheService,
        IAccessAuditEventEmitter accessAuditEventEmitter,
        TimeProvider timeProvider)
    {
        _featureService = featureService;
        _resolver = resolver;
        _accessLeaseRepository = accessLeaseRepository;
        _gatingCollectionResolver = gatingCollectionResolver;
        _collectionRepository = collectionRepository;
        _collectionCipherRepository = collectionCipherRepository;
        _currentContext = currentContext;
        _organizationAbilityCacheService = organizationAbilityCacheService;
        _accessAuditEventEmitter = accessAuditEventEmitter;
        _timeProvider = timeProvider;
    }

    private bool Enabled => _featureService.IsEnabled(FeatureFlagKeys.Pam);

    /// <summary>
    /// Whether the calling client can hold the partial shape, and so may be released a gated cipher's secrets.
    /// </summary>
    private bool ClientHoldsPartials => PartialCipherSupport.IsSupportedBy(
        _currentContext.DeviceType,
        _currentContext.ClientVersion,
        _featureService.IsEnabled(FeatureFlagKeys.PamBrowserPartialCiphers));

    public async Task<FullCipherAccess?> AuthorizeReadAsync(Guid userId, Cipher cipher)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        return await ReleaseAsync(userId, cipher.Id, await DecideAsync(userId, cipher));
    }

    public async Task EnsureCanReadAttachmentAsync(Guid userId, Cipher cipher)
    {
        if (!Enabled)
        {
            return;
        }

        var decision = await DecideAsync(userId, cipher);
        await EnsureReleasedAsync(userId, cipher.Id, decision);
        await ReleaseAsync(userId, cipher.Id, decision);
    }

    public async Task<FullCipherAccess> AuthorizeReadManyAsync(
        Guid userId,
        IEnumerable<Cipher> ciphers,
        IEnumerable<CollectionDetails>? collections,
        IDictionary<Guid, IGrouping<Guid, CollectionCipher>>? collectionCiphersByCipher)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        var gated = await GetGatedCipherIdsAsync(collections, collectionCiphersByCipher);
        return FullCipherAccess.ForCiphers(ciphers.Select(c => c.Id).Where(id => !gated.Contains(id)));
    }

    public async Task<FullCipherAccess> AuthorizeReadManyAsync(Guid userId, IEnumerable<Cipher> ciphers)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        var cipherList = ciphers.ToList();
        if (!await AnyCanGateAsync(cipherList))
        {
            return FullCipherAccess.ForCiphers(cipherList.Select(c => c.Id));
        }

        var gated = await GetCallerGatedCipherIdsAsync(userId);
        return FullCipherAccess.ForCiphers(cipherList.Select(c => c.Id).Where(id => !gated.Contains(id)));
    }

    public async Task<FullCipherAccess> AuthorizeReadManyAsync(
        Guid userId,
        IEnumerable<Cipher> ciphers,
        IDictionary<Guid, IGrouping<Guid, CollectionCipher>>? collectionCiphersByCipher)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        var cipherList = ciphers.ToList();
        if (!await AnyCanGateAsync(cipherList))
        {
            return FullCipherAccess.ForCiphers(cipherList.Select(c => c.Id));
        }

        collectionCiphersByCipher ??= (await _collectionCipherRepository.GetManyByUserIdAsync(userId))
            .GroupBy(cc => cc.CipherId)
            .ToDictionary(g => g.Key);
        return await AuthorizeReadManyAsync(userId, cipherList,
            await _collectionRepository.GetManyByUserIdAsync(userId), collectionCiphersByCipher);
    }

    public async Task<FullCipherAccess?> AuthorizeIgnoringLeaseAsync(Guid userId, Cipher cipher)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        return await GetGoverningRuleAsync(userId, cipher, _timeProvider.GetUtcNow().UtcDateTime) is not null
            ? null
            : FullCipherAccess.ForCipher(cipher.Id);
    }

    /// <remarks>
    /// Resolves gated-ness from the organization's collections like <see cref="AuthorizeAdminReadAsync" />, and
    /// ignores leases like <see cref="AuthorizeIgnoringLeaseAsync" />.
    /// </remarks>
    public async Task<FullCipherAccess?> AuthorizeAdminIgnoringLeaseAsync(
        Guid userId, Guid organizationId, Cipher cipher)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        if (await AdminNeedsNoLeaseAsync(organizationId))
        {
            return FullCipherAccess.ForCipher(cipher.Id);
        }

        var collectionIds = await _collectionCipherRepository.GetCollectionIdsByCipherIdAsync(cipher.Id);
        var leasingCollectionIds = await _gatingCollectionResolver.GetGatingCollectionIdsAsync(organizationId);
        return IsGated(collectionIds, leasingCollectionIds) ? null : FullCipherAccess.ForCipher(cipher.Id);
    }

    public async Task<FullCipherAccess> EnsureCanMutateAsync(Guid userId, Cipher cipher)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        await EnsureReleasedAsync(userId, cipher.Id, await DecideAsync(userId, cipher));
        return FullCipherAccess.ForCipher(cipher.Id);
    }

    public async Task<FullCipherAccess> EnsureCanMutateManyAsync(Guid userId, IEnumerable<Cipher> ciphers)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        var cipherList = ciphers.ToList();
        var cipherIds = cipherList.Select(c => c.Id).Distinct().ToList();
        if (!await AnyCanGateAsync(cipherList))
        {
            return FullCipherAccess.ForCiphers(cipherIds);
        }

        var gated = await GetCallerGatedCipherIdsAsync(userId);
        await EnsureLeasedAsync(userId, cipherList.Where(c => gated.Contains(c.Id)).ToList());
        return FullCipherAccess.ForCiphers(cipherIds);
    }

    public async Task<FullCipherAccess?> AuthorizeAdminReadAsync(Guid userId, Guid organizationId, Cipher cipher)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        return await ReleaseAsync(userId, cipher.Id, await DecideAdminAsync(userId, organizationId, cipher));
    }

    public async Task EnsureCanReadAttachmentAsAdminAsync(Guid userId, Guid organizationId, Cipher cipher)
    {
        if (!Enabled)
        {
            return;
        }

        var decision = await DecideAdminAsync(userId, organizationId, cipher);
        await EnsureReleasedAsync(userId, cipher.Id, decision);
        await ReleaseAsync(userId, cipher.Id, decision);
    }

    public async Task<FullCipherAccess> AuthorizeAdminReadManyAsync(
        Guid userId,
        Guid organizationId,
        IEnumerable<Cipher> ciphers)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        if (await AdminNeedsNoLeaseAsync(organizationId))
        {
            return FullCipherAccess.ForCiphers(ciphers.Select(c => c.Id));
        }

        var gated = await GetOrganizationGatedCipherIdsAsync(organizationId);
        var authorized = ciphers.Select(c => c.Id).Where(id => !gated.Contains(id));
        return FullCipherAccess.ForCiphers(authorized);
    }

    public async Task<FullCipherAccess> EnsureCanMutateAsAdminAsync(Guid userId, Cipher cipher)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        // A personal cipher is never gated.
        if (cipher.OrganizationId is not { } organizationId)
        {
            return FullCipherAccess.ForCipher(cipher.Id);
        }

        if (!await AdminNeedsNoLeaseAsync(organizationId))
        {
            await EnsureReleasedAsync(userId, cipher.Id, await DecideAdminAsync(userId, organizationId, cipher));
        }

        return FullCipherAccess.ForCipher(cipher.Id);
    }

    public async Task<FullCipherAccess> EnsureCanMutateManyAsAdminAsync(
        Guid userId,
        Guid organizationId,
        IEnumerable<Cipher> ciphers)
    {
        if (!Enabled)
        {
            return FullCipherAccess.Unrestricted();
        }

        var cipherList = ciphers.ToList();
        var cipherIds = cipherList.Select(c => c.Id).Distinct().ToList();
        if (cipherIds.Count == 0 || await AdminNeedsNoLeaseAsync(organizationId))
        {
            return FullCipherAccess.ForCiphers(cipherIds);
        }

        var gated = await GetOrganizationGatedCipherIdsAsync(organizationId);
        await EnsureLeasedAsync(userId, cipherList.Where(c => gated.Contains(c.Id)).ToList());
        return FullCipherAccess.ForCiphers(cipherIds);
    }

    public FullCipherAccess AuthorizeAccessConnectorRotationRead(Cipher cipher) =>
        Enabled ? FullCipherAccess.ForCipher(cipher.Id) : FullCipherAccess.Unrestricted();

    public FullCipherAccess UnrestrictedForWholeVaultExport() => FullCipherAccess.Unrestricted();

    public async Task<IReadOnlySet<Guid>> GetOrganizationGatedCipherIdsAsync(
        Guid organizationId, IEnumerable<Guid> cipherIds)
    {
        var ids = cipherIds.ToHashSet();
        if (!Enabled || ids.Count == 0
            || !CanGate(await _organizationAbilityCacheService.GetOrganizationAbilityAsync(organizationId)))
        {
            return new HashSet<Guid>();
        }

        var leasingCollectionIds = await _gatingCollectionResolver.GetGatingCollectionIdsAsync(organizationId);
        if (leasingCollectionIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        return (await _collectionCipherRepository.GetManyByCipherIdsAsync(ids))
            .GroupBy(cc => cc.CipherId)
            .Where(g => IsGated(g.Select(cc => cc.CollectionId).ToList(), leasingCollectionIds))
            .Select(g => g.Key)
            .ToHashSet();
    }

    public async Task<IReadOnlySet<Guid>> GetOrganizationGatedCipherIdsForExportAsync(Guid organizationId)
    {
        if (!Enabled || !CanGate(await _organizationAbilityCacheService.GetOrganizationAbilityAsync(organizationId)))
        {
            return new HashSet<Guid>();
        }

        return (await GetOrganizationGatedCipherIdsAsync(organizationId)).ToHashSet();
    }

    /// <summary>
    /// Whether the "/admin" decisions need no lease: the organization gates nothing, or the caller is an Owner or
    /// Admin of an organization that lets admins access all collection items, on a client that can hold partials.
    /// </summary>
    private async Task<bool> AdminNeedsNoLeaseAsync(Guid organizationId)
    {
        var ability = await _organizationAbilityCacheService.GetOrganizationAbilityAsync(organizationId);
        return !CanGate(ability) || IsExemptAdmin(organizationId, ability);
    }

    /// <summary>
    /// Whether the caller is an Owner or Admin of an organization that lets admins access all collection items, on a
    /// client that can hold partials, and so is released "/admin" reads without a lease.
    /// </summary>
    private bool IsExemptAdmin(Guid organizationId, OrganizationAbility? ability) =>
        ClientHoldsPartials
        && _currentContext.GetOrganization(organizationId) is
        { Type: OrganizationUserType.Owner or OrganizationUserType.Admin }
        && ability is { AllowAdminAccessToAllCollectionItems: true };

    /// <summary>
    /// Whether an access rule can gate anything in the organization: whether it uses Privileged Controls. Rules left
    /// in an organization without it gate nothing. An unknown organization can gate, so the full check runs.
    /// </summary>
    private static bool CanGate(OrganizationAbility? ability) => ability is not { UsePam: false };

    /// <summary>
    /// The subset of <paramref name="organizationIds" /> in which an access rule can gate anything.
    /// </summary>
    private async Task<ISet<Guid>> GetGatingOrganizationIdsAsync(IEnumerable<Guid> organizationIds)
    {
        var ids = organizationIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var abilities = await _organizationAbilityCacheService.GetOrganizationAbilitiesAsync(ids);
        return ids.Where(id => CanGate(abilities.TryGetValue(id, out var ability) ? ability : null)).ToHashSet();
    }

    /// <summary>
    /// Whether any of <paramref name="ciphers" /> belongs to an organization in which an access rule can gate. A
    /// personal cipher is never gated.
    /// </summary>
    private async Task<bool> AnyCanGateAsync(IEnumerable<Cipher> ciphers)
    {
        var organizationIds = ciphers
            .Where(c => c.OrganizationId.HasValue)
            .Select(c => c.OrganizationId!.Value);
        return (await GetGatingOrganizationIdsAsync(organizationIds)).Count > 0;
    }

    /// <summary>
    /// The organization's cipher ids reachable only through leasing-enabled collections, ignoring leases.
    /// </summary>
    private async Task<ISet<Guid>> GetOrganizationGatedCipherIdsAsync(Guid organizationId)
    {
        var leasingCollectionIds = await _gatingCollectionResolver.GetGatingCollectionIdsAsync(organizationId);
        if (leasingCollectionIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var collectionCiphers = await _collectionCipherRepository.GetManyByOrganizationIdAsync(organizationId);
        return collectionCiphers
            .GroupBy(cc => cc.CipherId)
            .Where(g => g.All(cc => leasingCollectionIds.Contains(cc.CollectionId)))
            .Select(g => g.Key)
            .ToHashSet();
    }

    /// <summary>
    /// Throws <see cref="NotFoundException" /> unless the caller holds a valid active lease on every one of
    /// <paramref name="gatedCiphers" />, refusing the whole batch and recording each cipher that had none.
    /// </summary>
    private async Task EnsureLeasedAsync(Guid userId, IReadOnlyCollection<Cipher> gatedCiphers)
    {
        if (gatedCiphers.Count == 0)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var leasedCipherIds = (await _accessLeaseRepository.GetManyActiveByRequesterIdAsync(userId, now))
            .Where(l => LeaseCanRelease(l.OrganizationId))
            .Select(l => l.CipherId)
            .ToHashSet();

        var refused = gatedCiphers.Where(c => !leasedCipherIds.Contains(c.Id)).DistinctBy(c => c.Id).ToList();
        if (refused.Count == 0)
        {
            return;
        }

        foreach (var cipher in refused)
        {
            if (cipher.OrganizationId is { } organizationId)
            {
                await AuditAsync(AccessAuditEventKind.CredentialAccessDenied, userId, cipher.Id,
                    new GatedDecision(organizationId, CollectionId: null, Lease: null));
            }
        }

        throw new NotFoundException();
    }

    /// <summary>
    /// A cipher reachable through <paramref name="collectionIds" /> is gated only if every one of those
    /// collections gates. A cipher also in a plain collection, or in none, is not gated.
    /// </summary>
    private static bool IsGated(ICollection<Guid> collectionIds, ISet<Guid> leasingCollectionIds) =>
        collectionIds.Count > 0 && collectionIds.All(leasingCollectionIds.Contains);

    /// <summary>
    /// <see cref="GetGatedCipherIdsAsync" /> over the caller's own collections and mappings, loaded in two queries.
    /// </summary>
    private async Task<ISet<Guid>> GetCallerGatedCipherIdsAsync(Guid userId)
    {
        var collections = await _collectionRepository.GetManyByUserIdAsync(userId);
        var collectionCiphers = await _collectionCipherRepository.GetManyByUserIdAsync(userId);
        return await GetGatedCipherIdsAsync(collections,
            collectionCiphers.GroupBy(cc => cc.CipherId).ToDictionary(g => g.Key));
    }

    /// <summary>
    /// The cipher ids reachable <em>only</em> through leasing-enabled collections, per
    /// <see cref="CollectionDetails.HasEnabledAccessRule" />, in organizations where an access rule can gate.
    /// </summary>
    /// <remarks>
    /// A user-owned cipher is never gated. A collection read path that omits <c>HasEnabledAccessRule</c> silently
    /// gates nothing, since Dapper does not error on a missing column. A null <paramref name="collections" /> or
    /// <paramref name="collectionCiphersByCipher" /> is treated as empty.
    /// </remarks>
    private async Task<ISet<Guid>> GetGatedCipherIdsAsync(
        IEnumerable<CollectionDetails>? collections,
        IDictionary<Guid, IGrouping<Guid, CollectionCipher>>? collectionCiphersByCipher)
    {
        var gated = new HashSet<Guid>();
        if (collections == null || collectionCiphersByCipher == null)
        {
            return gated;
        }

        var ruledCollections = collections.Where(c => c.HasEnabledAccessRule).ToList();
        var gatingOrganizationIds = await GetGatingOrganizationIdsAsync(ruledCollections.Select(c => c.OrganizationId));
        var leasingCollectionIds = ruledCollections
            .Where(c => gatingOrganizationIds.Contains(c.OrganizationId))
            .Select(c => c.Id)
            .ToHashSet();
        if (leasingCollectionIds.Count == 0)
        {
            return gated;
        }

        foreach (var (cipherId, collectionCiphers) in collectionCiphersByCipher)
        {
            if (collectionCiphers.Any() && collectionCiphers.All(cc => leasingCollectionIds.Contains(cc.CollectionId)))
            {
                gated.Add(cipherId);
            }
        }

        return gated;
    }

    /// <summary>
    /// The member decision on one cipher: <c>null</c> when no enabled rule gates it for the caller, otherwise the
    /// valid active lease that releases it, if any.
    /// </summary>
    private async Task<GatedDecision?> DecideAsync(Guid userId, Cipher cipher)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (cipher.OrganizationId is not { } organizationId
            || await GetGoverningRuleAsync(userId, cipher, now) is not { } rule)
        {
            return null;
        }

        var lease = LeaseCanRelease(organizationId)
            ? await _accessLeaseRepository.GetActiveByRequesterIdCipherIdAsync(userId, cipher.Id, now)
            : null;
        return new GatedDecision(organizationId, rule.CollectionId, lease);
    }

    /// <summary>
    /// The "/admin" decision on one cipher, resolving gated-ness from the organization's collections: <c>null</c> when
    /// it is not gated, otherwise whether the Owner/Admin exemption or a valid active lease releases it.
    /// </summary>
    /// <remarks>
    /// Gated-ness is resolved even for an exempt caller, so that a release under the exemption is recorded. The
    /// decision names the gating collection only when the cipher is in exactly one, so an event never points at the
    /// wrong collection.
    /// </remarks>
    private async Task<GatedDecision?> DecideAdminAsync(Guid userId, Guid organizationId, Cipher cipher)
    {
        var ability = await _organizationAbilityCacheService.GetOrganizationAbilityAsync(organizationId);
        if (!CanGate(ability))
        {
            return null;
        }

        var collectionIds = await _collectionCipherRepository.GetCollectionIdsByCipherIdAsync(cipher.Id);
        var leasingCollectionIds = await _gatingCollectionResolver.GetGatingCollectionIdsAsync(organizationId);
        if (!IsGated(collectionIds, leasingCollectionIds))
        {
            return null;
        }

        Guid? collectionId = collectionIds.Count == 1 ? collectionIds.Single() : null;
        if (IsExemptAdmin(organizationId, ability))
        {
            return new GatedDecision(organizationId, collectionId, Lease: null, Exempt: true);
        }

        var lease = LeaseCanRelease(organizationId)
            ? await _accessLeaseRepository.GetActiveByRequesterIdCipherIdAsync(
                userId, cipher.Id, _timeProvider.GetUtcNow().UtcDateTime)
            : null;
        return new GatedDecision(organizationId, collectionId, lease);
    }

    /// <summary>
    /// The witness for a single read: full data unless <paramref name="decision" /> withholds the cipher. A release
    /// of a gated cipher is recorded.
    /// </summary>
    private async Task<FullCipherAccess?> ReleaseAsync(Guid userId, Guid cipherId, GatedDecision? decision)
    {
        if (decision is { Releases: false })
        {
            return null;
        }

        if (decision is not null)
        {
            await AuditAsync(AccessAuditEventKind.CredentialAccessed, userId, cipherId, decision);
        }

        return FullCipherAccess.ForCipher(cipherId);
    }

    /// <summary>
    /// Records the refusal and throws <see cref="NotFoundException" /> when <paramref name="decision" /> withholds
    /// the cipher.
    /// </summary>
    private async Task EnsureReleasedAsync(Guid userId, Guid cipherId, GatedDecision? decision)
    {
        if (decision is not { Releases: false })
        {
            return;
        }

        await AuditAsync(AccessAuditEventKind.CredentialAccessDenied, userId, cipherId, decision);
        throw new NotFoundException();
    }

    /// <summary>
    /// Records an outcome on a gated cipher, so a failed write is logged rather than failing the read or refusal.
    /// </summary>
    private Task AuditAsync(AccessAuditEventKind kind, Guid userId, Guid cipherId, GatedDecision decision) =>
        _accessAuditEventEmitter.EmitAsync(new AccessAuditEventData
        {
            Kind = kind,
            OccurredDate = _timeProvider.GetUtcNow().UtcDateTime,
            OrganizationId = decision.OrganizationId,
            ActorId = userId,
            RequesterId = decision.Lease?.RequesterId,
            CollectionId = decision.Lease?.CollectionId ?? decision.CollectionId,
            CipherId = cipherId,
            AccessRequestId = decision.Lease?.AccessRequestId,
            AccessLeaseId = decision.Lease?.Id,
        });

    /// <summary>
    /// Whether a lease held in <paramref name="organizationId" /> still authorizes anything: whether the holder is
    /// still licensed, and is calling from a client that can hold partials.
    /// </summary>
    /// <remarks>
    /// Claims-based, so a de-licensed member's leases stop working at their next token refresh.
    /// </remarks>
    private bool LeaseCanRelease(Guid? organizationId) =>
        organizationId is { } id && _currentContext.AccessPam(id) && ClientHoldsPartials;

    /// <summary>
    /// The enabled access rule that governs the cipher for this caller, if any. A personal cipher, or one in an
    /// organization without Privileged Controls, is never gated.
    /// </summary>
    private async Task<GoverningRule?> GetGoverningRuleAsync(Guid userId, Cipher cipher, DateTime now)
    {
        if (cipher.OrganizationId is not { } organizationId
            || !CanGate(await _organizationAbilityCacheService.GetOrganizationAbilityAsync(organizationId)))
        {
            return null;
        }

        var signals = AccessSignals.From(_currentContext.IpAddress, new DateTimeOffset(now, TimeSpan.Zero));
        return await _resolver.ResolveAsync(userId, cipher.Id, signals);
    }

    /// <summary>
    /// A single decision on a cipher an enabled rule gates. <paramref name="Lease" /> is the valid active lease that
    /// releases it; <paramref name="Exempt" /> is the "/admin" Owner/Admin exemption releasing it without one.
    /// </summary>
    private sealed record GatedDecision(Guid OrganizationId, Guid? CollectionId, AccessLease? Lease, bool Exempt = false)
    {
        public bool Releases => Exempt || Lease is not null;
    }
}
