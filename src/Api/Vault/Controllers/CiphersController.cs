// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using System.Globalization;
using System.Text.Json;
using Azure.Messaging.EventGrid;
using Bit.Api.Auth.Models.Request.Accounts;
using Bit.Api.Models.Response;
using Bit.Api.Utilities;
using Bit.Api.Vault.Models.Request;
using Bit.Api.Vault.Models.Response;
using Bit.Core;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers;
using Bit.Core.AdminConsole.OrganizationFeatures.Shared.Authorization;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data.Organizations;
using Bit.Core.Pam.Services;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Core.Vault.Authorization;
using Bit.Core.Vault.Authorization.Ciphers;
using Bit.Core.Vault.Authorization.Permissions;
using Bit.Core.Vault.Commands.Interfaces;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Queries;
using Bit.Core.Vault.Repositories;
using Bit.Core.Vault.Services;
using Bit.SharedWeb.Swagger;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bit.Api.Vault.Controllers;

[Route("ciphers")]
[Authorize("Application")]
public class CiphersController : Controller
{
    private static readonly Version _fido2KeyCipherMinimumVersion = new Version(Constants.Fido2KeyCipherMinimumVersion);

    private readonly ICipherRepository _cipherRepository;
    private readonly ICollectionCipherRepository _collectionCipherRepository;
    private readonly ICipherService _cipherService;
    private readonly IUserService _userService;
    private readonly IAttachmentStorageService _attachmentStorageService;
    private readonly ICurrentContext _currentContext;
    private readonly ILogger<CiphersController> _logger;
    private readonly GlobalSettings _globalSettings;
    private readonly IOrganizationCiphersQuery _organizationCiphersQuery;
    private readonly IOrganizationAbilityCacheService _organizationAbilityCacheService;
    private readonly ICollectionRepository _collectionRepository;
    private readonly IArchiveCiphersCommand _archiveCiphersCommand;
    private readonly IUnarchiveCiphersCommand _unarchiveCiphersCommand;
    private readonly ICipherLeaseGate _cipherLeaseGate;
    private readonly ILeasingBypassAudit _leasingBypassAudit;
    private readonly ICipherSyncPushService _cipherSyncPushService;
    private readonly Bitwarden.Server.Sdk.Features.IFeatureService _featureService;
    private readonly IAuthorizationService _authorizationService;
    private readonly IDefaultUserCollectionOwnershipQuery _defaultUserCollectionOwnershipQuery;

    public CiphersController(
        ICipherRepository cipherRepository,
        ICollectionCipherRepository collectionCipherRepository,
        ICipherService cipherService,
        IUserService userService,
        IAttachmentStorageService attachmentStorageService,
        ICurrentContext currentContext,
        ILogger<CiphersController> logger,
        GlobalSettings globalSettings,
        IOrganizationCiphersQuery organizationCiphersQuery,
        IOrganizationAbilityCacheService organizationAbilityCacheService,
        ICollectionRepository collectionRepository,
        IArchiveCiphersCommand archiveCiphersCommand,
        IUnarchiveCiphersCommand unarchiveCiphersCommand,
        ICipherLeaseGate cipherLeaseGate,
        ILeasingBypassAudit leasingBypassAudit,
        ICipherSyncPushService cipherSyncPushService,
        IAuthorizationService authorizationService,
        Bitwarden.Server.Sdk.Features.IFeatureService featureService,
        IDefaultUserCollectionOwnershipQuery defaultUserCollectionOwnershipQuery)
    {
        _cipherRepository = cipherRepository;
        _collectionCipherRepository = collectionCipherRepository;
        _cipherService = cipherService;
        _userService = userService;
        _attachmentStorageService = attachmentStorageService;
        _currentContext = currentContext;
        _logger = logger;
        _globalSettings = globalSettings;
        _organizationCiphersQuery = organizationCiphersQuery;
        _organizationAbilityCacheService = organizationAbilityCacheService;
        _collectionRepository = collectionRepository;
        _archiveCiphersCommand = archiveCiphersCommand;
        _unarchiveCiphersCommand = unarchiveCiphersCommand;
        _cipherLeaseGate = cipherLeaseGate;
        _leasingBypassAudit = leasingBypassAudit;
        _cipherSyncPushService = cipherSyncPushService;
        _authorizationService = authorizationService;
        _featureService = featureService;
        _defaultUserCollectionOwnershipQuery = defaultUserCollectionOwnershipQuery;
    }

    /// <summary>
    /// Whether the calling client understands the reduced partial shape. When it does not, a leasing-gated
    /// cipher is withheld entirely rather than sent partial — see <see cref="PartialCipherSupport"/>.
    /// </summary>
    private bool ClientSupportsPartialCiphers =>
        PartialCipherSupport.IsSupportedBy(
            _currentContext.DeviceType,
            _currentContext.ClientVersion,
            _featureService.IsEnabled(FeatureFlagKeys.PamBrowserPartialCiphers));

    /// <summary>
    /// Resolves single-cipher read access under credential leasing. Returns null when the caller gets the
    /// partial shape, or throws when the cipher is gated and the caller's client cannot render it — such a
    /// client must not receive the cipher at all.
    /// </summary>
    private async Task<FullCipherAccess> AuthorizeReadOrThrowAsync(Guid userId, Cipher cipher)
    {
        var access = await _cipherLeaseGate.AuthorizeReadAsync(userId, cipher);
        if (access is null && !ClientSupportsPartialCiphers)
        {
            throw new NotFoundException();
        }

        return access;
    }

    /// <summary>
    /// Resolves single-cipher read access for an "/admin" endpoint that only reads, throwing when the
    /// cipher is gated and the caller's client cannot render the partial shape.
    /// </summary>
    /// <remarks>
    /// A write-return has its own helper, <see cref="AuthorizeAdminWriteReturnOrThrowAsync"/>, because a
    /// lease must not widen the echo of a mutation. It withholds on the same condition this does.
    /// </remarks>
    private async Task<FullCipherAccess> AuthorizeAdminReadOrThrowAsync(
        Guid userId, Guid organizationId, Cipher cipher)
    {
        var access = await _cipherLeaseGate.AuthorizeAdminReadAsync(userId, organizationId, cipher);
        if (access is null && !ClientSupportsPartialCiphers)
        {
            throw new NotFoundException();
        }

        return access;
    }

    /// <summary>
    /// Resolves the response shape for a write-return — the echo of a cipher the caller has just mutated.
    /// A leasing-gated cipher yields the partial shape whatever lease the caller holds, because a client
    /// persists a write-return into local state that outlives the lease; a client that cannot render that
    /// shape has the cipher withheld entirely, as it would from a read.
    /// </summary>
    /// <remarks>
    /// Withholding here means answering not-found for a mutation that was applied, which is the lesser harm
    /// of the three available. Sending the reduced shape to a client that cannot render it shows the item as
    /// though the withheld fields were empty and clobbers them on its next save; sending the full shape
    /// lands the secret in durable client state, which is the whole point of gating the echo. Not seeing the
    /// item is the answer such a client gets everywhere else, so the mutation simply stands unacknowledged.
    /// </remarks>
    private async Task<FullCipherAccess> AuthorizeWriteReturnOrThrowAsync(Guid userId, Cipher cipher)
    {
        var access = await _cipherLeaseGate.AuthorizeIgnoringLeaseAsync(userId, cipher);
        if (access is null && !ClientSupportsPartialCiphers)
        {
            throw new NotFoundException();
        }

        return access;
    }

    /// <summary>
    /// Administrative counterpart of <see cref="AuthorizeWriteReturnOrThrowAsync"/>, for the "/admin"
    /// write-returns.
    /// </summary>
    private async Task<FullCipherAccess> AuthorizeAdminWriteReturnOrThrowAsync(
        Guid userId, Guid organizationId, Cipher cipher)
    {
        var access = await _cipherLeaseGate.AuthorizeAdminIgnoringLeaseAsync(userId, organizationId, cipher);
        if (access is null && !ClientSupportsPartialCiphers)
        {
            throw new NotFoundException();
        }

        return access;
    }

    /// <summary>
    /// Builds a cipher response for a personal/member <em>read</em>, honouring credential leasing: a
    /// leasing-gated cipher with no valid active lease yields the partial shape, otherwise the full one.
    /// </summary>
    /// <remarks>
    /// Read paths only. A write-return goes through <see cref="BuildWriteReturnResponseAsync"/>, which is
    /// stricter — a lease does not unlock the echo of a mutation — and which never throws.
    /// </remarks>
    private async Task<CipherResponseModel> BuildCipherResponseAsync(CipherDetails cipher, User user)
    {
        var organizationAbility = await GetOrganizationAbilityAsync(cipher);
        var access = await AuthorizeReadOrThrowAsync(user.Id, cipher);
        return CipherResponseModel.From(access, cipher, user, organizationAbility, _globalSettings);
    }

    /// <summary>Details variant of <see cref="BuildCipherResponseAsync"/>.</summary>
    private async Task<CipherDetailsResponseModel> BuildCipherDetailsResponseAsync(
        CipherDetails cipher, User user, IEnumerable<CollectionCipher> collectionCiphers)
    {
        var organizationAbility = await GetOrganizationAbilityAsync(cipher);
        var access = await AuthorizeReadOrThrowAsync(user.Id, cipher);
        return CipherDetailsResponseModel.From(access, cipher, user, organizationAbility, _globalSettings, collectionCiphers);
    }

    /// <summary>
    /// Builds the response echoing back a cipher the caller has just mutated. A leasing-gated cipher yields
    /// the partial shape whatever lease the caller holds; see
    /// <see cref="AuthorizeWriteReturnOrThrowAsync"/>.
    /// </summary>
    private async Task<CipherResponseModel> BuildWriteReturnResponseAsync(CipherDetails cipher, User user)
    {
        var organizationAbility = await GetOrganizationAbilityAsync(cipher);
        var access = await AuthorizeWriteReturnOrThrowAsync(user.Id, cipher);
        return CipherResponseModel.From(access, cipher, user, organizationAbility, _globalSettings);
    }

    /// <summary>Details variant of <see cref="BuildWriteReturnResponseAsync"/>.</summary>
    private async Task<CipherDetailsResponseModel> BuildWriteReturnDetailsResponseAsync(
        CipherDetails cipher, User user, IEnumerable<CollectionCipher> collectionCiphers)
    {
        var organizationAbility = await GetOrganizationAbilityAsync(cipher);
        var access = await AuthorizeWriteReturnOrThrowAsync(user.Id, cipher);
        return CipherDetailsResponseModel.From(
            access, cipher, user, organizationAbility, _globalSettings, collectionCiphers);
    }

    /// <summary>
    /// Bulk variant for write-returns over a set of ciphers (archive/unarchive). The bulk read decision
    /// already strips every leasing-gated cipher whatever the lease state, which is what a write-return
    /// needs; gated ciphers are dropped entirely for a client that cannot render the partial shape, and the
    /// gated set is resolved once.
    /// </summary>
    private async Task<IEnumerable<CipherResponseModel>> BuildCipherResponsesAsync(
        ICollection<CipherDetails> ciphers, User user,
        IDictionary<Guid, OrganizationAbility> organizationAbilities)
    {
        var fullAccess = await _cipherLeaseGate.AuthorizeReadManyAsync(user.Id, ciphers);
        return VisibleToClient(ciphers, fullAccess)
            .Select(cipher => CipherResponseModel.From(
                fullAccess, cipher, user, GetOrganizationAbility(cipher, organizationAbilities), _globalSettings));
    }

    /// <summary>
    /// Drops the ciphers the calling client must not be sent. A client that cannot render the partial
    /// shape has leasing-gated ciphers withheld entirely rather than reduced: it would show the item as
    /// though it were empty, and saving it back would clobber the withheld fields.
    /// </summary>
    private IEnumerable<T> VisibleToClient<T>(IEnumerable<T> ciphers, FullCipherAccess fullAccess)
        where T : Cipher =>
        ClientSupportsPartialCiphers ? ciphers : ciphers.Where(cipher => fullAccess.Authorizes(cipher.Id));

    [HttpGet("{id}")]
    public async Task<CipherResponseModel> Get(Guid id)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        var cipher = await GetByIdAsync(id, user.Id);
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        return await BuildCipherResponseAsync(cipher, user);
    }

    [HttpGet("{id}/admin")]
    public async Task<CipherMiniResponseModel> GetAdmin(string id)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await _cipherRepository.GetOrganizationDetailsByIdAsync(new Guid(id));
        if (cipher == null || !cipher.OrganizationId.HasValue)
        {
            throw new NotFoundException();
        }

        await _authorizationService.AuthorizeOrThrowAsync(User, new OrganizationScope(cipher.OrganizationId.Value),
            CipherOrganizationOperations.ReadAnyAsAdmin);

        var collectionCiphers = await _collectionCipherRepository.GetManyByOrganizationIdAsync(cipher.OrganizationId.Value);
        var collectionCiphersGroupDict = collectionCiphers.GroupBy(c => c.CipherId).ToDictionary(s => s.Key);

        var access = await AuthorizeAdminReadOrThrowAsync(userId, cipher.OrganizationId.Value, cipher);
        return CipherMiniDetailsResponseModel.From(access, cipher, _globalSettings,
            collectionCiphersGroupDict, cipher.OrganizationUseTotp);
    }

    [HttpGet("{id}/details")]
    public async Task<CipherDetailsResponseModel> GetDetails(Guid id)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        var cipher = await GetByIdAsync(id, user.Id);
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        var collectionCiphers = await _collectionCipherRepository.GetManyByUserIdCipherIdAsync(user.Id, id);
        return await BuildCipherDetailsResponseAsync(cipher, user, collectionCiphers);
    }

    [HttpGet("{id}/full-details")]
    [Obsolete("This endpoint is deprecated. Use GET details method instead.")]
    public async Task<CipherDetailsResponseModel> GetFullDetails(Guid id)
    {
        return await GetDetails(id);
    }

    [HttpGet("")]
    public async Task<ListResponseModel<CipherDetailsResponseModel>> GetAll()
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        var hasOrgs = _currentContext.Organizations.Count != 0;
        // TODO: Use hasOrgs proper for cipher listing here?
        var ciphers = await _cipherRepository.GetManyByUserIdAsync(user.Id, withOrganizations: true);
        Dictionary<Guid, IGrouping<Guid, CollectionCipher>> collectionCiphersGroupDict = null;
        if (hasOrgs)
        {
            var collectionCiphers = await _collectionCipherRepository.GetManyByUserIdAsync(user.Id);
            collectionCiphersGroupDict = collectionCiphers.GroupBy(c => c.CipherId).ToDictionary(s => s.Key);
        }
        var organizationAbilities = await GetOrganizationAbilitiesAsync(ciphers);

        // The bulk witness authorizes only the ciphers that are not leasing-gated: lease state is
        // deliberately not consulted here, so a gated cipher yields the partial shape on a list read even
        // when the caller holds a valid lease. Secrets are only released through the single-cipher GET
        // above. The mappings loaded above are reused; the gate loads the caller's collections only when
        // one of these ciphers can be gated.
        var fullAccess = await _cipherLeaseGate.AuthorizeReadManyAsync(user.Id, ciphers, collectionCiphersGroupDict);
        var responses = VisibleToClient(ciphers, fullAccess)
            .Select(cipher => CipherDetailsResponseModel.From(
                fullAccess, cipher, user, GetOrganizationAbility(cipher, organizationAbilities), _globalSettings,
                collectionCiphersGroupDict))
            .ToArray();
        return new ListResponseModel<CipherDetailsResponseModel>(responses);
    }


    [HttpPost("")]
    public async Task<CipherResponseModel> Post([FromBody] CipherRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);

        // Validate the model was encrypted by the posting user
        ValidateCipherEncryptedByUser(model, user, model.IsOrganizationCipher);

        var cipher = model.ToCipherDetails(user.Id);
        if (cipher.OrganizationId.HasValue && !await _currentContext.OrganizationUser(cipher.OrganizationId.Value))
        {
            throw new NotFoundException();
        }

        await _cipherService.SaveDetailsAsync(cipher, user.Id, model.LastKnownRevisionDate, null, cipher.OrganizationId.HasValue);
        return await BuildWriteReturnResponseAsync(cipher, user);
    }

    [HttpPost("create")]
    public async Task<CipherResponseModel> PostCreate([FromBody] CipherCreateRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);

        // Validate the model was encrypted by the posting user
        ValidateCipherEncryptedByUser(model.Cipher, user, model.Cipher.IsOrganizationCipher);

        var cipher = model.Cipher.ToCipherDetails(user.Id);
        if (cipher.OrganizationId.HasValue &&
            (!await _currentContext.OrganizationUser(cipher.OrganizationId.Value) ||
             !await CanEditItemsInCollections(cipher.OrganizationId.Value, model.CollectionIds)))
        {
            throw new NotFoundException();
        }

        await _cipherService.SaveDetailsAsync(cipher, user.Id, model.Cipher.LastKnownRevisionDate, model.CollectionIds, cipher.OrganizationId.HasValue);

        var createdCipher = await GetByIdAsync(cipher.Id, user.Id);
        if (createdCipher == null)
        {
            throw new NotFoundException();
        }

        return await BuildWriteReturnResponseAsync(createdCipher, user);
    }

    [HttpPost("admin")]
    public async Task<CipherMiniResponseModel> PostAdmin([FromBody] CipherCreateRequestModel model)
    {
        var cipher = model.Cipher.ToOrganizationCipher();
        // Only users that can edit all ciphers can create new ciphers via the admin endpoint
        // Other users should use the regular POST/create endpoint
        if (!await CanEditAllCiphersAsync(cipher.OrganizationId.Value))
        {
            throw new NotFoundException();
        }

        var userId = _userService.GetProperUserId(User).Value;

        // Validate the model was encrypted for the posting user
        ValidateCipherEncryptedForUser(model.Cipher, userId);

        await _cipherService.SaveAsync(cipher, userId, model.Cipher.LastKnownRevisionDate, model.CollectionIds, true, false);

        var access = await AuthorizeAdminWriteReturnOrThrowAsync(userId, cipher.OrganizationId.Value, cipher);
        return CipherMiniResponseModel.From(access, cipher, _globalSettings, false);
    }

    [HttpPut("{id}")]
    public async Task<CipherResponseModel> Put(Guid id, [FromBody] CipherRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        var cipher = await GetByIdAsync(id, user.Id);
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        // Validate the model was encrypted by the posting user, against the cipher we hold rather than
        // the organization the client claims.
        ValidateCipherEncryptedByUser(model, user, cipher.OrganizationId.HasValue, id);

        ValidateClientVersionForFido2CredentialSupport(cipher);

        var collectionIds = (await _collectionCipherRepository.GetManyByUserIdCipherIdAsync(user.Id, id)).Select(c => c.CollectionId).ToList();
        var modelOrgId = string.IsNullOrWhiteSpace(model.OrganizationId) ?
            (Guid?)null : new Guid(model.OrganizationId);
        if (cipher.OrganizationId != modelOrgId)
        {
            throw new BadRequestException("Organization mismatch. Re-sync if you recently moved this item, " +
                "then try again.");
        }

        await _cipherService.SaveDetailsAsync(model.ToCipherDetails(cipher), user.Id, model.LastKnownRevisionDate, collectionIds);

        return await BuildWriteReturnResponseAsync(cipher, user);
    }

    [HttpPost("{id}")]
    [Obsolete("This endpoint is deprecated. Use PUT method instead.")]
    public async Task<CipherResponseModel> PostPut(Guid id, [FromBody] CipherRequestModel model)
    {
        return await Put(id, model);
    }

    [HttpPut("{id}/admin")]
    public async Task<CipherMiniResponseModel> PutAdmin(Guid id, [FromBody] CipherRequestModel model)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await _cipherRepository.GetOrganizationDetailsByIdAsync(id);

        // Validate the model was encrypted for the posting user
        ValidateCipherEncryptedForUser(model, userId, id);

        ValidateClientVersionForFido2CredentialSupport(cipher);

        if (cipher == null || !cipher.OrganizationId.HasValue ||
            !await CanEditCipherAsAdminAsync(cipher.OrganizationId.Value, new[] { cipher.Id }))
        {
            throw new NotFoundException();
        }

        var collectionIds = (await _collectionCipherRepository.GetManyByUserIdCipherIdAsync(userId, id)).Select(c => c.CollectionId).ToList();
        // object cannot be a descendant of CipherDetails, so let's clone it.
        var cipherClone = model.ToCipher(cipher).Clone();
        await _cipherService.SaveAsync(cipherClone, userId, model.LastKnownRevisionDate, collectionIds, true, false);

        var access = await AuthorizeAdminWriteReturnOrThrowAsync(userId, cipherClone.OrganizationId.Value, cipherClone);
        return CipherMiniResponseModel.From(access, cipherClone, _globalSettings, cipher.OrganizationUseTotp);
    }

    [HttpPost("{id}/admin")]
    [Obsolete("This endpoint is deprecated. Use PUT method instead.")]
    public async Task<CipherMiniResponseModel> PostPutAdmin(Guid id, [FromBody] CipherRequestModel model)
    {
        return await PutAdmin(id, model);
    }

    [HttpGet("organization-details")]
    public async Task<ListResponseModel<CipherMiniDetailsResponseModel>> GetOrganizationCiphers(Guid organizationId, bool includeMemberItems = false)
    {
        if (!await CanAccessAllCiphersAsync(organizationId))
        {
            throw new NotFoundException();
        }

        var allOrganizationCiphers = !includeMemberItems
        ?
            await _organizationCiphersQuery.GetAllOrganizationCiphersExcludingDefaultUserCollections(organizationId)
        :
            await _organizationCiphersQuery.GetAllOrganizationCiphers(organizationId);

        var userId = _userService.GetProperUserId(User).Value;
        var fullAccess = await _cipherLeaseGate.AuthorizeAdminReadManyAsync(
            userId, organizationId, allOrganizationCiphers);
        var allOrganizationCipherResponses =
            VisibleToClient(allOrganizationCiphers, fullAccess).Select(c =>
                CipherMiniDetailsResponseModel.From(fullAccess, c, _globalSettings, c.OrganizationUseTotp)
            );

        return new ListResponseModel<CipherMiniDetailsResponseModel>(allOrganizationCipherResponses);
    }

    [HttpGet("organization-details/logins")]
    public async Task<ListResponseModel<CipherMiniDetailsResponseModel>> GetOrganizationLoginCiphers(Guid organizationId)
    {
        if (!await CanAccessAllCiphersAsync(organizationId))
        {
            throw new NotFoundException();
        }

        var loginCiphers = await _organizationCiphersQuery.GetOrganizationLoginCiphers(organizationId);

        var userId = _userService.GetProperUserId(User).Value;
        var fullAccess = await _cipherLeaseGate.AuthorizeAdminReadManyAsync(
            userId, organizationId, loginCiphers);
        var responses = VisibleToClient(loginCiphers, fullAccess).Select(c =>
            CipherMiniDetailsResponseModel.From(fullAccess, c, _globalSettings, c.OrganizationUseTotp)
        );

        return new ListResponseModel<CipherMiniDetailsResponseModel>(responses);
    }

    [HttpGet("organization-details/assigned")]
    public async Task<ListResponseModel<CipherDetailsResponseModel>> GetAssignedOrganizationCiphers(Guid organizationId)
    {
        if (!await CanAccessOrganizationCiphersAsync(organizationId) || !_currentContext.UserId.HasValue)
        {
            throw new NotFoundException();
        }

        var ciphers = await _organizationCiphersQuery.GetOrganizationCiphersForUser(organizationId, _currentContext.UserId.Value);

        if (await CanAccessUnassignedCiphersAsync(organizationId))
        {
            var unassignedCiphers = await _organizationCiphersQuery.GetUnassignedOrganizationCiphers(organizationId);
            ciphers = ciphers.Concat(unassignedCiphers.Select(c => new CipherDetailsWithCollections(c, null)
            {
                // Users that can access unassigned ciphers can also edit them
                Edit = true,
                ViewPassword = true,
            }));
        }

        var cipherList = ciphers.ToList();
        var user = await _userService.GetUserByPrincipalAsync(User);
        var organizationAbility = await _organizationAbilityCacheService.GetOrganizationAbilityAsync(organizationId);

        // Member read: leasing-gated ciphers (reachable only through leasing-enabled collections) are
        // delivered partial here too. Secrets are only released through the single-cipher GET. The
        // self-loading overload is used deliberately so nothing extra is queried while the flag is off.
        var fullAccess = await _cipherLeaseGate.AuthorizeReadManyAsync(user.Id, cipherList);

        var responses = VisibleToClient(cipherList, fullAccess)
            .Select(cipher => CipherDetailsResponseModel.From(
                fullAccess, cipher, user, organizationAbility, _globalSettings));

        return new ListResponseModel<CipherDetailsResponseModel>(responses);
    }

    /// <summary>
    /// Permission helper to determine if the current user can use the "/admin" variants of the cipher endpoints.
    /// Allowed for custom users with EditAnyCollection, providers, unrestricted owners and admins (allowAdminAccess setting is ON).
    /// Falls back to original EditAnyCollection permission check for when V1 flag is disabled.
    /// TODO: Move this to its own authorization handler or equivalent service - AC-2062
    /// </summary>
    private async Task<bool> CanEditCipherAsAdminAsync(Guid organizationId, IEnumerable<Guid> cipherIds)
    {
        var org = _currentContext.GetOrganization(organizationId);

        // If we're not an "admin" we don't need to check the ciphers
        if (org is not ({ Type: OrganizationUserType.Owner or OrganizationUserType.Admin } or
            { Permissions.EditAnyCollection: true }))
        {
            return false;
        }

        if (await AnyCipherIsPersonalToAnotherMemberAsync(cipherIds))
        {
            return false;
        }

        // We know we're an "admin", now check the ciphers explicitly (in case admins are restricted)
        return await CanEditCiphersAsync(organizationId, cipherIds);
    }

    // A cipher that lives only in another member's default ("My Items") collection is out of reach of "/admin" routes.
    private async Task<bool> AnyCipherIsPersonalToAnotherMemberAsync(IEnumerable<Guid> cipherIds)
    {
        var userId = _userService.GetProperUserId(User)!.Value;
        return await _defaultUserCollectionOwnershipQuery.AnyCipherIsPersonalToAnotherMemberAsync(userId, cipherIds);
    }

    /// <summary>
    /// Permission helper to determine if the current user can purge an organization's vault.
    /// Purging is permanent and unrecoverable, so it is restricted to Owners and provider users, matching
    /// the web client's isOwner guard on the page that offers it. Admins and Custom users (including those
    /// holding EditAnyCollection) are intentionally excluded: purge is documented as an owner-only action.
    ///
    /// This deliberately does NOT use <see cref="CanDeleteOrRestoreCipherAsAdminAsync"/>, because an Owner
    /// fails that check when the organization's "admins can manage all collections and items" setting is
    /// off, which would break owner purge for the default organization configuration.
    /// TODO: Move this to its own authorization handler or equivalent service - AC-2062
    /// </summary>
    private async Task<bool> CanPurgeOrganizationVaultAsync(Guid organizationId)
    {
        var org = _currentContext.GetOrganization(organizationId);

        if (org is { Type: OrganizationUserType.Owner })
        {
            return true;
        }

        // Provider users act on behalf of the organization's owners and retain purge access.
        return await _currentContext.ProviderUserForOrgAsync(organizationId);
    }

    private async Task<bool> CanDeleteOrRestoreCipherAsAdminAsync(Guid organizationId, IEnumerable<Guid> cipherIds)
    {
        var org = _currentContext.GetOrganization(organizationId);

        // If we're not an "admin" we don't need to check the ciphers
        if (org is not ({ Type: OrganizationUserType.Owner or OrganizationUserType.Admin } or
            { Permissions.EditAnyCollection: true }))
        {
            return false;
        }

        if (await AnyCipherIsPersonalToAnotherMemberAsync(cipherIds))
        {
            return false;
        }

        // If the user can edit all ciphers for the organization, just check they all belong to the org
        if (await CanEditAllCiphersAsync(organizationId))
        {
            // TODO: This can likely be optimized to only query the requested ciphers and then checking they belong to the org
            var orgCiphers = (await _cipherRepository.GetManyByOrganizationIdAsync(organizationId)).ToDictionary(c => c.Id);

            // Ensure all requested ciphers are in orgCiphers
            return cipherIds.All(c => orgCiphers.ContainsKey(c));
        }

        // The user cannot access any ciphers for the organization, we're done
        if (!await CanAccessOrganizationCiphersAsync(organizationId))
        {
            return false;
        }

        var user = await _userService.GetUserByPrincipalAsync(User);
        // Select all deletable ciphers for this user belonging to the organization
        var deletableOrgCipherList = (await _cipherRepository.GetManyByUserIdAsync(user.Id, true))
            .Where(c => c.OrganizationId == organizationId && c.UserId == null).ToList();

        // Special case for unassigned ciphers
        if (await CanAccessUnassignedCiphersAsync(organizationId))
        {
            var unassignedCiphers =
                (await _cipherRepository.GetManyUnassignedOrganizationDetailsByOrganizationIdAsync(
                    organizationId));

            // Users that can access unassigned ciphers can also delete them
            deletableOrgCipherList.AddRange(unassignedCiphers.Select(c => new CipherDetails(c) { Manage = true }));
        }

        var organizationAbility = await _organizationAbilityCacheService.GetOrganizationAbilityAsync(organizationId);
        var deletableOrgCiphers = deletableOrgCipherList
            .Where(c => NormalCipherPermissions.CanDelete(user, c, organizationAbility))
            .ToDictionary(c => c.Id);

        return cipherIds.All(c => deletableOrgCiphers.ContainsKey(c));
    }

    /// <summary>
    /// TODO: Move this to its own authorization handler or equivalent service - AC-2062
    /// </summary>
    private async Task<bool> CanAccessAllCiphersAsync(Guid organizationId)
    {
        var org = _currentContext.GetOrganization(organizationId);

        // We do NOT need to check the organization collection management setting here because Owners/Admins can
        // ALWAYS access all ciphers in order to export them. Additionally, custom users with AccessImportExport,
        // EditAnyCollection, or AccessReports permissions can also always access all ciphers.
        if (org is
        { Type: OrganizationUserType.Owner or OrganizationUserType.Admin } or
        { Permissions.AccessImportExport: true } or
        { Permissions.EditAnyCollection: true } or
        { Permissions.AccessReports: true })
        {
            return true;
        }

        // Provider users can access all ciphers.
        if (await _currentContext.ProviderUserForOrgAsync(organizationId))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// TODO: Move this to its own authorization handler or equivalent service - AC-2062
    /// </summary>
    private async Task<bool> CanEditAllCiphersAsync(Guid organizationId)
    {
        var org = _currentContext.GetOrganization(organizationId);

        // Custom users with EditAnyCollection permissions can always edit all ciphers
        if (org is { Type: OrganizationUserType.Custom, Permissions.EditAnyCollection: true })
        {
            return true;
        }

        var orgAbility = await _organizationAbilityCacheService.GetOrganizationAbilityAsync(organizationId);

        // Owners/Admins can only edit all ciphers if the organization has the setting enabled
        if (orgAbility is { AllowAdminAccessToAllCollectionItems: true } && org is
            { Type: OrganizationUserType.Admin or OrganizationUserType.Owner })
        {
            return true;
        }

        // Provider users cannot edit ciphers
        if (await _currentContext.ProviderUserForOrgAsync(organizationId))
        {
            return false;
        }

        return false;
    }

    /// <summary>
    /// TODO: Move this to its own authorization handler or equivalent service - AC-2062
    /// </summary>
    private async Task<bool> CanAccessOrganizationCiphersAsync(Guid organizationId)
    {
        var org = _currentContext.GetOrganization(organizationId);

        // The user has a relationship with the organization;
        // they can access its ciphers in collections they've been assigned
        if (org is not null)
        {
            return true;
        }

        // Provider users cannot access organization ciphers
        if (await _currentContext.ProviderUserForOrgAsync(organizationId))
        {
            return false;
        }

        return false;
    }

    /// <summary>
    /// TODO: Move this to its own authorization handler or equivalent service - AC-2062
    /// </summary>
    private async Task<bool> CanAccessUnassignedCiphersAsync(Guid organizationId)
    {
        var org = _currentContext.GetOrganization(organizationId);

        if (org is
        { Type: OrganizationUserType.Owner or OrganizationUserType.Admin } or
        { Permissions.EditAnyCollection: true })
        {
            return true;
        }

        // Provider users cannot access ciphers
        if (await _currentContext.ProviderUserForOrgAsync(organizationId))
        {
            return false;
        }

        return false;
    }

    /// <summary>
    /// TODO: Move this to its own authorization handler or equivalent service - AC-2062
    /// </summary>
    private async Task<bool> CanModifyCipherCollectionsAsync(Guid organizationId, IEnumerable<Guid> cipherIds)
    {
        // If the user can edit all ciphers for the organization, just check they all belong to the org
        if (await CanEditAllCiphersAsync(organizationId))
        {
            // TODO: This can likely be optimized to only query the requested ciphers and then checking they belong to the org
            var orgCiphers = (await _cipherRepository.GetManyByOrganizationIdAsync(organizationId)).ToDictionary(c => c.Id);

            // Ensure all requested ciphers are in orgCiphers
            if (cipherIds.Any(c => !orgCiphers.ContainsKey(c)))
            {
                return false;
            }

            return true;
        }

        // The user cannot access any ciphers for the organization, we're done
        if (!await CanAccessOrganizationCiphersAsync(organizationId))
        {
            return false;
        }

        var userId = _userService.GetProperUserId(User).Value;
        // Select all editable ciphers for this user belonging to the organization
        var editableOrgCipherList = (await _cipherRepository.GetManyByUserIdAsync(userId, true))
            .Where(c => c.OrganizationId == organizationId && c.UserId == null && c.Edit && c.ViewPassword).ToList();

        // Special case for unassigned ciphers
        if (await CanAccessUnassignedCiphersAsync(organizationId))
        {
            var unassignedCiphers =
                (await _cipherRepository.GetManyUnassignedOrganizationDetailsByOrganizationIdAsync(
                    organizationId));

            // Users that can access unassigned ciphers can also edit them
            editableOrgCipherList.AddRange(unassignedCiphers.Select(c => new CipherDetails(c) { Edit = true }));
        }

        var editableOrgCiphers = editableOrgCipherList
            .ToDictionary(c => c.Id);

        if (cipherIds.Any(c => !editableOrgCiphers.ContainsKey(c)))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// TODO: Move this to its own authorization handler or equivalent service - AC-2062
    /// </summary>
    private async Task<bool> CanEditCiphersAsync(Guid organizationId, IEnumerable<Guid> cipherIds)
    {
        // If the user can edit all ciphers for the organization, just check they all belong to the org
        if (await CanEditAllCiphersAsync(organizationId))
        {
            // TODO: This can likely be optimized to only query the requested ciphers and then checking they belong to the org
            var orgCiphers = (await _cipherRepository.GetManyByOrganizationIdAsync(organizationId)).ToDictionary(c => c.Id);

            // Ensure all requested ciphers are in orgCiphers
            if (cipherIds.Any(c => !orgCiphers.ContainsKey(c)))
            {
                return false;
            }

            return true;
        }

        // The user cannot access any ciphers for the organization, we're done
        if (!await CanAccessOrganizationCiphersAsync(organizationId))
        {
            return false;
        }

        var userId = _userService.GetProperUserId(User).Value;
        // Select all editable ciphers for this user belonging to the organization
        var editableOrgCipherList = (await _cipherRepository.GetManyByUserIdAsync(userId, true))
            .Where(c => c.OrganizationId == organizationId && c.UserId == null && c.Edit).ToList();

        // Special case for unassigned ciphers
        if (await CanAccessUnassignedCiphersAsync(organizationId))
        {
            var unassignedCiphers =
                (await _cipherRepository.GetManyUnassignedOrganizationDetailsByOrganizationIdAsync(
                    organizationId));

            // Users that can access unassigned ciphers can also edit them
            editableOrgCipherList.AddRange(unassignedCiphers.Select(c => new CipherDetails(c) { Edit = true }));
        }

        var editableOrgCiphers = editableOrgCipherList
            .ToDictionary(c => c.Id);

        if (cipherIds.Any(c => !editableOrgCiphers.ContainsKey(c)))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// TODO: Move this to its own authorization handler or equivalent service - AC-2062
    /// This likely belongs to the BulkCollectionAuthorizationHandler
    /// </summary>
    private async Task<bool> CanEditItemsInCollections(Guid organizationId, IEnumerable<Guid> collectionIds)
    {
        if (await CanEditAllCiphersAsync(organizationId))
        {
            // TODO: This can likely be optimized to only query the requested ciphers and then checking they belong to the org
            var orgCollections = (await _collectionRepository.GetManyByOrganizationIdAsync(organizationId)).ToDictionary(c => c.Id);

            // Ensure all requested collections are in orgCollections
            if (collectionIds.Any(c => !orgCollections.ContainsKey(c)))
            {
                return false;
            }

            return true;
        }

        if (!await CanAccessOrganizationCiphersAsync(organizationId))
        {
            return false;
        }

        var userId = _userService.GetProperUserId(User).Value;
        var editableCollections = (await _collectionRepository.GetManyByUserIdAsync(userId))
            .Where(c => c.OrganizationId == organizationId && !c.ReadOnly)
            .ToDictionary(c => c.Id);

        if (collectionIds.Any(c => !editableCollections.ContainsKey(c)))
        {
            return false;
        }

        return true;
    }

    [HttpPut("{id}/partial")]
    public async Task<CipherResponseModel> PutPartial(Guid id, [FromBody] CipherPartialRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        var cipher = await GetByIdAsync(id, user.Id);
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        var folderId = string.IsNullOrWhiteSpace(model.FolderId) ? null : (Guid?)new Guid(model.FolderId);
        await _cipherRepository.UpdatePartialAsync(id, user.Id, folderId, model.Favorite);

        var updatedCipher = await GetByIdAsync(id, user.Id);
        await _cipherSyncPushService.PushSyncCipherUserFieldsAsync(user.Id, [updatedCipher], true);
        return await BuildWriteReturnResponseAsync(updatedCipher, user);
    }

    [HttpPost("{id}/partial")]
    [Obsolete("This endpoint is deprecated. Use PUT method instead.")]
    public async Task<CipherResponseModel> PostPartial(Guid id, [FromBody] CipherPartialRequestModel model)
    {
        return await PutPartial(id, model);
    }

    [HttpPut("{id}/share")]
    public async Task<CipherResponseModel> PutShare(Guid id, [FromBody] CipherShareRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        var cipher = await _cipherRepository.GetByIdAsync(id);
        if (cipher == null || cipher.UserId != user.Id ||
            !await _currentContext.OrganizationUser(new Guid(model.Cipher.OrganizationId)))
        {
            throw new NotFoundException();
        }

        // Validate the model was encrypted by the posting user. Sharing always re-encrypts under the
        // organization key, so there is no user key id to compare against.
        ValidateCipherEncryptedByUser(model.Cipher, user, isOrganizationCipher: true, id);

        ValidateClientVersionForFido2CredentialSupport(cipher);

        var original = cipher.Clone();
        await _cipherService.ShareAsync(original, model.Cipher.ToCipher(cipher, user.Id), new Guid(model.Cipher.OrganizationId),
            model.CollectionIds.Select(c => new Guid(c)), user.Id, model.Cipher.LastKnownRevisionDate);

        var sharedCipher = await GetByIdAsync(id, user.Id);
        return await BuildWriteReturnResponseAsync(sharedCipher, user);
    }

    [HttpPost("{id}/share")]
    [Obsolete("This endpoint is deprecated. Use PUT method instead.")]
    public async Task<CipherResponseModel> PostShare(Guid id, [FromBody] CipherShareRequestModel model)
    {
        return await PutShare(id, model);
    }

    [HttpPut("{id}/shared-folders")]
    public async Task<CipherDetailsResponseModel> PutSharedFolders(Guid id, [FromBody] CipherSharedFoldersRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        var cipher = await GetByIdAsync(id, user.Id);
        if (cipher == null || !cipher.OrganizationId.HasValue ||
            !await _currentContext.OrganizationUser(cipher.OrganizationId.Value))
        {
            throw new NotFoundException();
        }

        await _cipherService.SaveCollectionsAsync(cipher,
            model.SharedFolderIds.Select(c => new Guid(c)), user.Id, false);

        var updatedCipher = await GetByIdAsync(id, user.Id);
        var collectionCiphers = await _collectionCipherRepository.GetManyByUserIdCipherIdAsync(user.Id, id);

        var response = await BuildWriteReturnDetailsResponseAsync(updatedCipher, user, collectionCiphers);
        response.UseSharedFolderTerms();
        return response;
    }

    [HttpPut("{id}/collections")]
    [Obsolete("Replaced by /shared-folders route; retained for backwards compatibility")]
    public async Task<CipherDetailsResponseModel> PutCollections(Guid id, [FromBody] CipherCollectionsRequestModel model)
    {
        var response = await PutSharedFolders(id, ToSharedFoldersRequest(model));
        response.UseCollectionTerms();
        return response;
    }

    [HttpPost("{id}/collections")]
    [Obsolete("This endpoint is deprecated. Use PUT method instead.")]
    public async Task<CipherDetailsResponseModel> PostCollections(Guid id, [FromBody] CipherCollectionsRequestModel model)
    {
        var response = await PutSharedFolders(id, ToSharedFoldersRequest(model));
        response.UseCollectionTerms();
        return response;
    }

    [HttpPut("{id}/shared-folders_v2")]
    public async Task<OptionalCipherDetailsResponseModel> PutSharedFolders_vNext(Guid id, [FromBody] CipherSharedFoldersRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        var cipher = await GetByIdAsync(id, user.Id);
        if (cipher == null || !cipher.OrganizationId.HasValue ||
            !await _currentContext.OrganizationUser(cipher.OrganizationId.Value) || !cipher.ViewPassword)
        {
            throw new NotFoundException();
        }

        await _cipherService.SaveCollectionsAsync(cipher,
            model.SharedFolderIds.Select(c => new Guid(c)), user.Id, false);

        var updatedCipher = await GetByIdAsync(id, user.Id);
        var collectionCiphers = await _collectionCipherRepository.GetManyByUserIdCipherIdAsync(user.Id, id);
        // If a user removes the last Can Manage access of a cipher, the "updatedCipher" will return null
        // We will be returning an "Unavailable" property so the client knows the user can no longer access this
        var response = new OptionalCipherDetailsResponseModel()
        {
            Unavailable = updatedCipher is null,
            Cipher = updatedCipher is null
                ? null
                : await BuildWriteReturnDetailsResponseAsync(updatedCipher, user, collectionCiphers)
        };
        response.Cipher?.UseSharedFolderTerms();
        return response;
    }

    [HttpPut("{id}/collections_v2")]
    [Obsolete("Replaced by /shared-folders_v2 route; retained for backwards compatibility")]
    public async Task<OptionalCipherDetailsResponseModel> PutCollections_vNext(Guid id, [FromBody] CipherCollectionsRequestModel model)
    {
        var response = await PutSharedFolders_vNext(id, ToSharedFoldersRequest(model));
        response.Cipher?.UseCollectionTerms();
        return response;
    }

    [HttpPost("{id}/collections_v2")]
    [Obsolete("This endpoint is deprecated. Use PUT method instead.")]
    public async Task<OptionalCipherDetailsResponseModel> PostCollections_vNext(Guid id, [FromBody] CipherCollectionsRequestModel model)
    {
        var response = await PutSharedFolders_vNext(id, ToSharedFoldersRequest(model));
        response.Cipher?.UseCollectionTerms();
        return response;
    }

    [HttpPut("{id}/shared-folders-admin")]
    public async Task<CipherMiniDetailsResponseModel> PutSharedFoldersAdmin(string id, [FromBody] CipherSharedFoldersRequestModel model)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await _cipherRepository.GetOrganizationDetailsByIdAsync(new Guid(id));

        if (cipher == null || !cipher.OrganizationId.HasValue ||
            !await CanEditCipherAsAdminAsync(cipher.OrganizationId.Value, new[] { cipher.Id }))
        {
            throw new NotFoundException();
        }

        var collectionIds = model.SharedFolderIds.Select(c => new Guid(c)).ToList();

        // In V1, we still need to check if the user can edit the collections they're submitting
        // This should only happen for unassigned ciphers (otherwise restricted admins would use the normal collections endpoint)
        if (!await CanEditItemsInCollections(cipher.OrganizationId.Value, collectionIds))
        {
            throw new NotFoundException();
        }

        await _cipherService.SaveCollectionsAsync(cipher, collectionIds, userId, true);

        var collectionCiphers = await _collectionCipherRepository.GetManyByOrganizationIdAsync(cipher.OrganizationId.Value);
        var collectionCiphersGroupDict = collectionCiphers.GroupBy(c => c.CipherId).ToDictionary(s => s.Key);

        var access = await AuthorizeAdminWriteReturnOrThrowAsync(userId, cipher.OrganizationId.Value, cipher);
        var response = CipherMiniDetailsResponseModel.From(access, cipher, _globalSettings,
            collectionCiphersGroupDict, cipher.OrganizationUseTotp);
        response.UseSharedFolderTerms();
        return response;
    }

    [HttpPut("{id}/collections-admin")]
    [Obsolete("Replaced by /shared-folders-admin route; retained for backwards compatibility")]
    public async Task<CipherMiniDetailsResponseModel> PutCollectionsAdmin(string id, [FromBody] CipherCollectionsRequestModel model)
    {
        var response = await PutSharedFoldersAdmin(id, ToSharedFoldersRequest(model));
        response.UseCollectionTerms();
        return response;
    }

    [HttpPost("{id}/collections-admin")]
    [Obsolete("This endpoint is deprecated. Use PUT method instead.")]
    public async Task<CipherMiniDetailsResponseModel> PostCollectionsAdmin(string id, [FromBody] CipherCollectionsRequestModel model)
    {
        var response = await PutSharedFoldersAdmin(id, ToSharedFoldersRequest(model));
        response.UseCollectionTerms();
        return response;
    }

    [HttpPost("bulk-shared-folders")]
    public async Task PostBulkSharedFolders([FromBody] CipherBulkUpdateSharedFoldersRequestModel model)
    {
        var userId = _userService.GetProperUserId(User).Value;
        await _cipherService.ValidateBulkCollectionAssignmentAsync(model.SharedFolderIds, model.CipherIds, userId, model.RemoveSharedFolders);

        if (!await CanModifyCipherCollectionsAsync(model.OrganizationId, model.CipherIds) ||
            !await CanEditItemsInCollections(model.OrganizationId, model.SharedFolderIds))
        {
            throw new NotFoundException();
        }

        // This writes straight to the repository, so the service-level gate does not cover it. A caller who can
        // edit every cipher also reaches unassigned ones, so takes the "/admin" decision.
        var ciphers = model.CipherIds.Select(id => new Cipher { Id = id, OrganizationId = model.OrganizationId });
        if (await CanEditAllCiphersAsync(model.OrganizationId))
        {
            await _cipherLeaseGate.EnsureCanMutateManyAsAdminAsync(userId, model.OrganizationId, ciphers);
        }
        else
        {
            await _cipherLeaseGate.EnsureCanMutateManyAsync(userId, ciphers);
        }

        Func<Task> collectionChange = model.RemoveSharedFolders
            ? () => _collectionCipherRepository.RemoveCollectionsForManyCiphersAsync(
                model.OrganizationId, model.CipherIds, model.SharedFolderIds)
            : () => _collectionCipherRepository.AddCollectionsForManyCiphersAsync(
                model.OrganizationId, model.CipherIds, model.SharedFolderIds);

        await _leasingBypassAudit.AuditCollectionChangeAsync(
            model.OrganizationId, userId, model.CipherIds, collectionChange);
    }

    [HttpPost("bulk-collections")]
    [Obsolete("Replaced by /bulk-shared-folders route; retained for backwards compatibility")]
    public async Task PostBulkCollections([FromBody] CipherBulkUpdateCollectionsRequestModel model)
    {
        await PostBulkSharedFolders(new CipherBulkUpdateSharedFoldersRequestModel
        {
            OrganizationId = model.OrganizationId,
            CipherIds = model.CipherIds,
            SharedFolderIds = model.CollectionIds,
            RemoveSharedFolders = model.RemoveCollections,
        });
    }

    private static CipherSharedFoldersRequestModel ToSharedFoldersRequest(CipherCollectionsRequestModel model) =>
        new() { SharedFolderIds = model.CollectionIds };

    [HttpPut("{id}/archive")]
    public async Task<CipherResponseModel> PutArchive(Guid id)
    {
        var userId = _userService.GetProperUserId(User).Value;

        var archivedCipherOrganizationDetails = await _archiveCiphersCommand.ArchiveManyAsync([id], userId);

        if (archivedCipherOrganizationDetails.Count == 0)
        {
            throw new BadRequestException("Cipher was not archived. Ensure the provided ID is correct and you have permission to archive it.");
        }

        var archivedCipher = archivedCipherOrganizationDetails.First();
        var user = await _userService.GetUserByPrincipalAsync(User);
        return await BuildWriteReturnResponseAsync(archivedCipher, user);
    }

    [HttpPut("archive")]
    public async Task<ListResponseModel<CipherResponseModel>> PutArchiveMany([FromBody] CipherBulkArchiveRequestModel model)
    {
        if (!_globalSettings.SelfHosted && model.Ids.Count() > 500)
        {
            throw new BadRequestException("You can only archive up to 500 items at a time.");
        }

        var userId = _userService.GetProperUserId(User).Value;
        var user = await _userService.GetUserByPrincipalAsync(User);

        var cipherIdsToArchive = new HashSet<Guid>(model.Ids);

        var archivedCiphers = await _archiveCiphersCommand.ArchiveManyAsync(cipherIdsToArchive, userId);

        if (archivedCiphers.Count == 0)
        {
            throw new BadRequestException("No ciphers were archived. Ensure the provided IDs are correct and you have permission to archive them.");
        }

        var organizationAbilities = await GetOrganizationAbilitiesAsync(archivedCiphers);
        var responses = (await BuildCipherResponsesAsync(archivedCiphers, user, organizationAbilities)).ToArray();

        return new ListResponseModel<CipherResponseModel>(responses);
    }

    [HttpDelete("{id}")]
    public async Task Delete(Guid id)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await GetByIdAsync(id, userId);
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        await _cipherService.DeleteAsync(cipher, userId);
    }

    [HttpPost("{id}/delete")]
    [Obsolete("This endpoint is deprecated. Use DELETE method instead.")]
    public async Task PostDelete(Guid id)
    {
        await Delete(id);
    }

    [HttpDelete("{id}/admin")]
    public async Task DeleteAdmin(Guid id)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await GetByIdAsyncAdmin(id);
        if (cipher == null || !cipher.OrganizationId.HasValue ||
            !await CanDeleteOrRestoreCipherAsAdminAsync(cipher.OrganizationId.Value, new[] { cipher.Id }))
        {
            throw new NotFoundException();
        }

        await _cipherService.DeleteAsync(new CipherDetails(cipher), userId, true);
    }

    [HttpPost("{id}/delete-admin")]
    [Obsolete("This endpoint is deprecated. Use DELETE method instead.")]
    public async Task PostDeleteAdmin(Guid id)
    {
        await DeleteAdmin(id);
    }

    [HttpDelete("")]
    public async Task DeleteMany([FromBody] CipherBulkDeleteRequestModel model)
    {
        if (!_globalSettings.SelfHosted && model.Ids.Count() > 500)
        {
            throw new BadRequestException("You can only delete up to 500 items at a time. " +
                "Consider using the \"Purge Vault\" option instead.");
        }

        var userId = _userService.GetProperUserId(User).Value;
        await _cipherService.DeleteManyAsync(model.Ids.Select(i => new Guid(i)), userId);
    }

    [HttpPost("delete")]
    [Obsolete("This endpoint is deprecated. Use DELETE method instead.")]
    public async Task PostDeleteMany([FromBody] CipherBulkDeleteRequestModel model)
    {
        await DeleteMany(model);
    }

    [HttpDelete("admin")]
    public async Task DeleteManyAdmin([FromBody] CipherBulkDeleteRequestModel model)
    {
        if (!_globalSettings.SelfHosted && model.Ids.Count() > 500)
        {
            throw new BadRequestException("You can only delete up to 500 items at a time. " +
                "Consider using the \"Purge Vault\" option instead.");
        }

        if (model == null)
        {
            throw new NotFoundException();
        }

        var cipherIds = model.Ids.Select(i => new Guid(i)).ToList();

        if (string.IsNullOrWhiteSpace(model.OrganizationId) ||
            !await CanDeleteOrRestoreCipherAsAdminAsync(new Guid(model.OrganizationId), cipherIds))
        {
            throw new NotFoundException();
        }

        var userId = _userService.GetProperUserId(User).Value;
        await _cipherService.DeleteManyAsync(cipherIds, userId, new Guid(model.OrganizationId), true);
    }

    [HttpPost("delete-admin")]
    [Obsolete("This endpoint is deprecated. Use DELETE method instead.")]
    public async Task PostDeleteManyAdmin([FromBody] CipherBulkDeleteRequestModel model)
    {
        await DeleteManyAdmin(model);
    }

    [HttpPut("{id}/delete")]
    public async Task PutDelete(Guid id)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await GetByIdAsync(id, userId);
        if (cipher == null)
        {
            throw new NotFoundException();
        }
        await _cipherService.SoftDeleteAsync(cipher, userId);
    }

    [HttpPut("{id}/delete-admin")]
    public async Task PutDeleteAdmin(Guid id)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await GetByIdAsyncAdmin(id);
        if (cipher == null || !cipher.OrganizationId.HasValue ||
            !await CanDeleteOrRestoreCipherAsAdminAsync(cipher.OrganizationId.Value, new[] { cipher.Id }))
        {
            throw new NotFoundException();
        }

        await _cipherService.SoftDeleteAsync(new CipherDetails(cipher), userId, true);
    }

    [HttpPut("delete")]
    public async Task PutDeleteMany([FromBody] CipherBulkDeleteRequestModel model)
    {
        if (!_globalSettings.SelfHosted && model.Ids.Count() > 500)
        {
            throw new BadRequestException("You can only delete up to 500 items at a time.");
        }

        var userId = _userService.GetProperUserId(User).Value;
        await _cipherService.SoftDeleteManyAsync(model.Ids.Select(i => new Guid(i)), userId);
    }

    [HttpPut("delete-admin")]
    public async Task PutDeleteManyAdmin([FromBody] CipherBulkDeleteRequestModel model)
    {
        if (!_globalSettings.SelfHosted && model.Ids.Count() > 500)
        {
            throw new BadRequestException("You can only delete up to 500 items at a time.");
        }

        if (model == null)
        {
            throw new NotFoundException();
        }

        var cipherIds = model.Ids.Select(i => new Guid(i)).ToList();

        if (string.IsNullOrWhiteSpace(model.OrganizationId) ||
            !await CanDeleteOrRestoreCipherAsAdminAsync(new Guid(model.OrganizationId), cipherIds))
        {
            throw new NotFoundException();
        }

        var userId = _userService.GetProperUserId(User).Value;
        await _cipherService.SoftDeleteManyAsync(cipherIds, userId, new Guid(model.OrganizationId), true);
    }

    [HttpPut("{id}/unarchive")]
    public async Task<CipherResponseModel> PutUnarchive(Guid id)
    {
        var userId = _userService.GetProperUserId(User).Value;

        var unarchivedCipherDetails = await _unarchiveCiphersCommand.UnarchiveManyAsync([id], userId);

        if (unarchivedCipherDetails.Count == 0)
        {
            throw new BadRequestException("Cipher was not unarchived. Ensure the provided ID is correct and you have permission to archive it.");
        }

        var unarchivedCipher = unarchivedCipherDetails.First();
        var user = await _userService.GetUserByPrincipalAsync(User);
        return await BuildWriteReturnResponseAsync(unarchivedCipher, user);
    }

    [HttpPut("unarchive")]
    public async Task<ListResponseModel<CipherResponseModel>> PutUnarchiveMany([FromBody] CipherBulkUnarchiveRequestModel model)
    {
        if (!_globalSettings.SelfHosted && model.Ids.Count() > 500)
        {
            throw new BadRequestException("You can only unarchive up to 500 items at a time.");
        }

        var userId = _userService.GetProperUserId(User).Value;
        var user = await _userService.GetUserByPrincipalAsync(User);

        var cipherIdsToUnarchive = new HashSet<Guid>(model.Ids);

        var unarchivedCipherOrganizationDetails = await _unarchiveCiphersCommand.UnarchiveManyAsync(cipherIdsToUnarchive, userId);

        if (unarchivedCipherOrganizationDetails.Count == 0)
        {
            throw new BadRequestException("Ciphers were not unarchived. Ensure the provided ID is correct and you have permission to archive it.");
        }

        var organizationAbilities = await GetOrganizationAbilitiesAsync(unarchivedCipherOrganizationDetails);
        var responses = (await BuildCipherResponsesAsync(unarchivedCipherOrganizationDetails, user, organizationAbilities)).ToArray();

        return new ListResponseModel<CipherResponseModel>(responses);
    }

    [HttpPut("{id}/restore")]
    public async Task<CipherResponseModel> PutRestore(Guid id)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        var cipher = await GetByIdAsync(id, user.Id);
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        await _cipherService.RestoreAsync(cipher, user.Id);
        return await BuildWriteReturnResponseAsync(cipher, user);
    }

    [HttpPut("{id}/restore-admin")]
    public async Task<CipherMiniResponseModel> PutRestoreAdmin(Guid id)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await GetByIdAsyncAdmin(id);
        if (cipher == null || !cipher.OrganizationId.HasValue ||
            !await CanDeleteOrRestoreCipherAsAdminAsync(cipher.OrganizationId.Value, new[] { cipher.Id }))
        {
            throw new NotFoundException();
        }

        await _cipherService.RestoreAsync(new CipherDetails(cipher), userId, true);

        var access = await AuthorizeAdminWriteReturnOrThrowAsync(userId, cipher.OrganizationId.Value, cipher);
        return CipherMiniResponseModel.From(access, cipher, _globalSettings, cipher.OrganizationUseTotp);
    }

    [HttpPut("restore")]
    public async Task<ListResponseModel<CipherMiniResponseModel>> PutRestoreMany([FromBody] CipherBulkRestoreRequestModel model)
    {
        if (!_globalSettings.SelfHosted && model.Ids.Count() > 500)
        {
            throw new BadRequestException("You can only restore up to 500 items at a time.");
        }

        var userId = _userService.GetProperUserId(User).Value;
        var cipherIdsToRestore = new HashSet<Guid>(model.Ids.Select(i => new Guid(i)));

        var restoredCiphers = await _cipherService.RestoreManyAsync(cipherIdsToRestore, userId);
        var fullAccess = await _cipherLeaseGate.AuthorizeReadManyAsync(userId, restoredCiphers);
        var responses = VisibleToClient(restoredCiphers, fullAccess)
            .Select(c => CipherMiniResponseModel.From(fullAccess, c, _globalSettings, c.OrganizationUseTotp));
        return new ListResponseModel<CipherMiniResponseModel>(responses);
    }

    [HttpPut("restore-admin")]
    public async Task<ListResponseModel<CipherMiniResponseModel>> PutRestoreManyAdmin([FromBody] CipherBulkRestoreRequestModel model)
    {
        if (!_globalSettings.SelfHosted && model.Ids.Count() > 500)
        {
            throw new BadRequestException("You can only restore up to 500 items at a time.");
        }

        if (model == null)
        {
            throw new NotFoundException();
        }

        var cipherIdsToRestore = new HashSet<Guid>(model.Ids.Select(i => new Guid(i)));

        if (model.OrganizationId == default || !await CanDeleteOrRestoreCipherAsAdminAsync(model.OrganizationId, cipherIdsToRestore))
        {
            throw new NotFoundException();
        }

        var userId = _userService.GetProperUserId(User).Value;

        var restoredCiphers = await _cipherService.RestoreManyAsync(cipherIdsToRestore, userId, model.OrganizationId, true);
        var fullAccess = await _cipherLeaseGate.AuthorizeAdminReadManyAsync(
            userId, model.OrganizationId, restoredCiphers);
        var responses = VisibleToClient(restoredCiphers, fullAccess)
            .Select(c => CipherMiniResponseModel.From(fullAccess, c, _globalSettings, c.OrganizationUseTotp));
        return new ListResponseModel<CipherMiniResponseModel>(responses);
    }

    [HttpPut("move")]
    public async Task MoveMany([FromBody] CipherBulkMoveRequestModel model)
    {
        if (!_globalSettings.SelfHosted && model.Ids.Count() > 500)
        {
            throw new BadRequestException("You can only move up to 500 items at a time.");
        }

        var userId = _userService.GetProperUserId(User).Value;
        await _cipherService.MoveManyAsync(model.Ids.Select(i => new Guid(i)),
            string.IsNullOrWhiteSpace(model.FolderId) ? (Guid?)null : new Guid(model.FolderId), userId);
    }

    [HttpPost("move")]
    [Obsolete("This endpoint is deprecated. Use PUT method instead.")]
    public async Task PostMoveMany([FromBody] CipherBulkMoveRequestModel model)
    {
        await MoveMany(model);
    }

    [HttpPut("share")]
    public async Task<ListResponseModel<CipherMiniResponseModel>> PutShareMany([FromBody] CipherBulkShareRequestModel model)
    {
        var organizationId = new Guid(model.Ciphers.First().OrganizationId);
        if (!await _currentContext.OrganizationUser(organizationId))
        {
            throw new NotFoundException();
        }

        var userId = _userService.GetProperUserId(User).Value;

        var ciphers = await _cipherRepository.GetManyByUserIdAsync(userId, withOrganizations: false);
        var ciphersDict = ciphers.ToDictionary(c => c.Id);

        // Validate the models were encrypted for the posting user
        foreach (var cipher in model.Ciphers)
        {
            ValidateCipherEncryptedForUser(cipher, userId, cipher.Id);
        }

        var shareCiphers = new List<(CipherDetails, DateTime?)>();
        foreach (var cipher in model.Ciphers)
        {
            if (!ciphersDict.TryGetValue(cipher.Id.Value, out var existingCipher))
            {
                throw new BadRequestException("Trying to share ciphers that you do not own.");
            }

            ValidateClientVersionForFido2CredentialSupport(existingCipher);

            shareCiphers.Add((cipher.ToCipherDetails(existingCipher), cipher.LastKnownRevisionDate));
        }

        var updated = await _cipherService.ShareManyAsync(
            shareCiphers,
            organizationId,
            model.CollectionIds.Select(Guid.Parse),
            userId
        );

        var fullAccess = await _cipherLeaseGate.AuthorizeReadManyAsync(userId, updated);
        var response = VisibleToClient(updated, fullAccess)
            .Select(c => CipherMiniResponseModel.From(fullAccess, c, _globalSettings, c.OrganizationUseTotp));
        return new ListResponseModel<CipherMiniResponseModel>(response);
    }

    [HttpPost("share")]
    [Obsolete("This endpoint is deprecated. Use PUT method instead.")]
    public async Task<ListResponseModel<CipherMiniResponseModel>> PostShareMany([FromBody] CipherBulkShareRequestModel model)
    {
        return await PutShareMany(model);
    }

    [HttpPost("purge")]
    public async Task PostPurge([FromBody] SecretVerificationRequestModel model, Guid? organizationId = null)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        if (user == null)
        {
            throw new UnauthorizedAccessException();
        }

        if (!await _userService.VerifySecretAsync(user, model.Secret))
        {
            ModelState.AddModelError(string.Empty, "User verification failed.");
            await Task.Delay(2000);
            throw new BadRequestException(ModelState);
        }

        if (organizationId == null)
        {
            // Check if the user is claimed by any organization.
            if (await _userService.IsClaimedByAnyOrganizationAsync(user.Id))
            {
                throw new BadRequestException(new CannotPurgeClaimedAccountError().Message);
            }
            await _cipherRepository.DeleteByUserIdAsync(user.Id);
        }
        else
        {
            if (!await CanPurgeOrganizationVaultAsync(organizationId!.Value))
            {
                throw new NotFoundException();
            }
            await _cipherService.PurgeAsync(organizationId!.Value);
        }
    }

    [HttpPost("{id}/attachment/v2")]
    public async Task<AttachmentUploadDataResponseModel> PostAttachment(Guid id, [FromBody] AttachmentRequestModel request)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        var cipher = request.AdminRequest ?
            await _cipherRepository.GetOrganizationDetailsByIdAsync(id) :
            await GetByIdAsync(id, user.Id);

        if (cipher == null || (request.AdminRequest && (!cipher.OrganizationId.HasValue ||
            !await CanEditCipherAsAdminAsync(cipher.OrganizationId.Value, new[] { cipher.Id }))))
        {
            throw new NotFoundException();
        }

        if (request.FileSize > CipherService.MAX_FILE_SIZE)
        {
            throw new BadRequestException($"Max file size is {CipherService.MAX_FILE_SIZE_READABLE}.");
        }

        var (attachmentId, uploadUrl) = await _cipherService.CreateAttachmentForDelayedUploadAsync(cipher,
            request.Key, request.FileName, request.FileSize, request.AdminRequest, user.Id, request.LastKnownRevisionDate);

        var cipherDetails = (CipherDetails)cipher;
        return new AttachmentUploadDataResponseModel
        {
            AttachmentId = attachmentId,
            Url = uploadUrl,
            FileUploadType = _attachmentStorageService.FileUploadType,
            CipherResponse = request.AdminRequest ? null : await BuildWriteReturnResponseAsync(cipherDetails, user),
            CipherMiniResponse = request.AdminRequest
                ? CipherMiniResponseModel.From(
                    await AuthorizeAdminWriteReturnOrThrowAsync(user.Id, cipher.OrganizationId.Value, cipher),
                    cipher, _globalSettings, cipher.OrganizationUseTotp)
                : null,
        };
    }

    [HttpGet("{id}/attachment/{attachmentId}/renew")]
    public async Task<AttachmentUploadDataResponseModel> RenewFileUploadUrl(Guid id, string attachmentId)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await GetByIdAsync(id, userId);

        var orgAdmin = false;
        if (cipher.OrganizationId.HasValue &&
            await CanEditCipherAsAdminAsync(cipher.OrganizationId.Value, new[] { cipher.Id }))
        {
            orgAdmin = true;
        }

        var attachments = cipher?.GetAttachments();

        if (attachments == null || !attachments.TryGetValue(attachmentId, out var attachment) || attachment.Validated)
        {
            throw new NotFoundException();
        }

        await _cipherService.ValidateCipherEditForAttachmentAsync(cipher, userId, orgAdmin, attachment.Size);

        return new AttachmentUploadDataResponseModel
        {
            Url = await _attachmentStorageService.GetAttachmentUploadUrlAsync(cipher, attachment),
            FileUploadType = _attachmentStorageService.FileUploadType,
        };
    }

    [HttpPost("{id}/attachment/{attachmentId}")]
    [SelfHosted(SelfHostedOnly = true)]
    [RequestSizeLimit(Constants.FileSize501mb)]
    [DisableFormValueModelBinding]
    [MultipartFileUpload]
    public async Task PostFileForExistingAttachment(Guid id, string attachmentId)
    {
        if (!Request?.ContentType.Contains("multipart/") ?? true)
        {
            throw new BadRequestException("Invalid content.");
        }

        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await GetByIdAsync(id, userId);
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        var orgAdmin = false;
        if (cipher.OrganizationId.HasValue &&
            await CanEditCipherAsAdminAsync(cipher.OrganizationId.Value, new[] { cipher.Id }))
        {
            orgAdmin = true;
        }
        var attachments = cipher?.GetAttachments();
        if (attachments == null || !attachments.TryGetValue(attachmentId, out var attachmentData) || attachmentData.Validated)
        {
            throw new NotFoundException();
        }

        await Request.GetFileAsync(async (stream) =>
        {
            await _cipherService.UploadFileForExistingAttachmentAsync(stream, cipher, attachmentData, userId, orgAdmin);
        });
    }

    [HttpPost("{id}/attachment")]
    [Obsolete("Deprecated Attachments API", false)]
    [RequestSizeLimit(Constants.FileSize101mb)]
    [DisableFormValueModelBinding]
    public async Task<CipherResponseModel> PostAttachmentV1(Guid id)
    {
        ValidateAttachment();

        var user = await _userService.GetUserByPrincipalAsync(User);
        var cipher = await GetByIdAsync(id, user.Id);
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        // Extract lastKnownRevisionDate from form data if present
        DateTime? lastKnownRevisionDate = GetLastKnownRevisionDateFromForm();
        await Request.GetFileAsync(async (stream, fileName, key) =>
        {
            await _cipherService.CreateAttachmentAsync(cipher, stream, fileName, key,
                    Request.ContentLength.GetValueOrDefault(0), user.Id, false, lastKnownRevisionDate);
        });

        return await BuildWriteReturnResponseAsync(cipher, user);
    }

    [HttpPost("{id}/attachment-admin")]
    [RequestSizeLimit(Constants.FileSize101mb)]
    [DisableFormValueModelBinding]
    public async Task<CipherMiniResponseModel> PostAttachmentAdmin(string id)
    {
        ValidateAttachment();

        var idGuid = new Guid(id);
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await _cipherRepository.GetOrganizationDetailsByIdAsync(idGuid);
        if (cipher == null || !cipher.OrganizationId.HasValue ||
            !await CanEditCipherAsAdminAsync(cipher.OrganizationId.Value, new[] { cipher.Id }))
        {
            throw new NotFoundException();
        }

        // Extract lastKnownRevisionDate from form data if present
        DateTime? lastKnownRevisionDate = GetLastKnownRevisionDateFromForm();

        await Request.GetFileAsync(async (stream, fileName, key) =>
        {
            await _cipherService.CreateAttachmentAsync(cipher, stream, fileName, key,
                    Request.ContentLength.GetValueOrDefault(0), userId, true, lastKnownRevisionDate);
        });

        var access = await AuthorizeAdminWriteReturnOrThrowAsync(userId, cipher.OrganizationId.Value, cipher);
        return CipherMiniResponseModel.From(access, cipher, _globalSettings, cipher.OrganizationUseTotp);
    }

    [HttpGet("{id}/attachment/{attachmentId}/admin")]
    public async Task<AttachmentResponseModel> GetAttachmentDataAdmin(Guid id, string attachmentId)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await _cipherRepository.GetOrganizationDetailsByIdAsync(id);
        if (cipher == null || !cipher.OrganizationId.HasValue ||
            !await CanEditCipherAsAdminAsync(cipher.OrganizationId.Value, new[] { cipher.Id }))
        {
            throw new NotFoundException();
        }

        // No valid active lease, so the caller must not get the attachment.
        if (await _cipherLeaseGate.AuthorizeAdminReadAsync(userId, cipher.OrganizationId.Value, cipher) is null)
        {
            throw new NotFoundException();
        }

        var result = await _cipherService.GetAttachmentDownloadDataAsync(cipher, attachmentId);
        return new AttachmentResponseModel(result);
    }

    [HttpGet("{id}/attachment/{attachmentId}")]
    public async Task<AttachmentResponseModel> GetAttachmentData(Guid id, string attachmentId)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await GetByIdAsync(id, userId);
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        // No valid active lease, so the caller must not get the attachment.
        if (await _cipherLeaseGate.AuthorizeReadAsync(userId, cipher) is null)
        {
            throw new NotFoundException();
        }

        var result = await _cipherService.GetAttachmentDownloadDataAsync(cipher, attachmentId);
        return new AttachmentResponseModel(result);
    }

    /// <summary>
    /// Serves a locally stored attachment file using a time-limited, signed token.
    /// This endpoint replaces direct static file access for self-hosted environments
    /// to ensure that only authorized users can download attachment files.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("attachment/download")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK, "application/octet-stream")]
    public async Task<IActionResult> DownloadAttachmentAsync([FromQuery] string token)
    {
        if (string.IsNullOrEmpty(token))
        {
            throw new NotFoundException();
        }

        (Guid cipherId, string attachmentId) = _attachmentStorageService.ParseAttachmentDownloadToken(token);

        var cipher = await _cipherRepository.GetByIdAsync(cipherId);
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        var attachments = cipher.GetAttachments();
        if (attachments == null || !attachments.TryGetValue(attachmentId, out var attachmentData))
        {
            throw new NotFoundException();
        }

        var stream = await _attachmentStorageService.GetAttachmentReadStreamAsync(cipher, attachmentData);
        if (stream == null)
        {
            throw new NotFoundException();
        }

        return File(stream, "application/octet-stream", attachmentData.FileName);
    }

    [HttpPost("{id}/attachment/{attachmentId}/share")]
    [RequestSizeLimit(Constants.FileSize101mb)]
    [DisableFormValueModelBinding]
    [MultipartFileUpload("key")]
    public async Task PostAttachmentShare(string id, string attachmentId, Guid organizationId)
    {
        ValidateAttachment();

        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await _cipherRepository.GetByIdAsync(new Guid(id));
        if (cipher == null || cipher.UserId != userId || !await _currentContext.OrganizationUser(organizationId))
        {
            throw new NotFoundException();
        }

        await Request.GetFileAsync(async (stream, fileName, key) =>
        {
            await _cipherService.CreateAttachmentShareAsync(cipher, stream, fileName, key,
                Request.ContentLength.GetValueOrDefault(0), attachmentId, organizationId);
        });
    }

    [HttpDelete("{id}/attachment/{attachmentId}")]
    public async Task<DeleteAttachmentResponseModel> DeleteAttachment(Guid id, string attachmentId)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await GetByIdAsync(id, userId);
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        var result = await _cipherService.DeleteAttachmentAsync(cipher, attachmentId, userId, false);

        var access = await AuthorizeWriteReturnOrThrowAsync(userId, result.Cipher);
        return new DeleteAttachmentResponseModel(
            CipherMiniResponseModel.From(access, result.Cipher, _globalSettings, orgUseTotp: false));
    }

    [HttpPost("{id}/attachment/{attachmentId}/delete")]
    [Obsolete("This endpoint is deprecated. Use DELETE method instead.")]
    public async Task<DeleteAttachmentResponseModel> PostDeleteAttachment(Guid id, string attachmentId)
    {
        return await DeleteAttachment(id, attachmentId);
    }

    [HttpDelete("{id}/attachment/{attachmentId}/admin")]
    public async Task<DeleteAttachmentResponseModel> DeleteAttachmentAdmin(Guid id, string attachmentId)
    {
        var userId = _userService.GetProperUserId(User).Value;
        var cipher = await GetByIdAsyncAdmin(id);
        if (cipher == null || !cipher.OrganizationId.HasValue ||
            !await CanDeleteOrRestoreCipherAsAdminAsync(cipher.OrganizationId.Value, new[] { cipher.Id }))
        {
            throw new NotFoundException();
        }

        // Archives is copied across explicitly because the CipherDetails copy constructor omits it
        // and the write-back would otherwise null the column.
        var cipherDetails = new CipherDetails(cipher) { Archives = cipher.Archives };
        var result = await _cipherService.DeleteAttachmentAsync(cipherDetails, attachmentId, userId, true);

        var access = await AuthorizeAdminWriteReturnOrThrowAsync(userId, cipher.OrganizationId.Value, result.Cipher);
        return new DeleteAttachmentResponseModel(CipherMiniResponseModel.From(
            access, result.Cipher, _globalSettings, orgUseTotp: false));
    }

    [HttpPost("{id}/attachment/{attachmentId}/delete-admin")]
    [Obsolete("This endpoint is deprecated. Use DELETE method instead.")]
    public async Task<DeleteAttachmentResponseModel> PostDeleteAttachmentAdmin(Guid id, string attachmentId)
    {
        return await DeleteAttachmentAdmin(id, attachmentId);
    }

    [AllowAnonymous]
    [HttpPost("attachment/validate/azure")]
    public async Task<ObjectResult> AzureValidateFile()
    {
        return await ApiHelpers.HandleAzureEvents(Request, new Dictionary<string, Func<EventGridEvent, Task>>
        {
            {
                "Microsoft.Storage.BlobCreated", async (eventGridEvent) =>
                {
                    try
                    {
                        var blobName = eventGridEvent.Subject.Split($"{AzureAttachmentStorageService.EventGridEnabledContainerName}/blobs/")[1];
                        var (cipherId, _, attachmentId) = AzureAttachmentStorageService.IdentifiersFromBlobName(blobName);
                        var cipher = await _cipherRepository.GetByIdAsync(new Guid(cipherId));
                        var attachments = cipher?.GetAttachments() ?? new Dictionary<string, CipherAttachment.MetaData>();

                        if (cipher == null || !attachments.TryGetValue(attachmentId, out var attachment) || attachment.Validated)
                        {
                            if (_attachmentStorageService.FileUploadType == FileUploadType.Azure)
                            {
                                await _attachmentStorageService.DeleteAttachmentAsync(new Guid(cipherId),
                                    new CipherAttachment.MetaData
                                    {
                                        AttachmentId = attachmentId,
                                        ContainerName = AzureAttachmentStorageService.EventGridEnabledContainerName,
                                    });
                            }

                            return;
                        }

                        await _cipherService.ValidateCipherAttachmentFile(cipher, attachment);
                    }
                    catch (Exception e)
                    {
                        _logger.LogError(e, "Uncaught exception occurred while handling event grid event: {Event}", JsonSerializer.Serialize(eventGridEvent));
                        return;
                    }
                }
            }
        });
    }

    private void ValidateAttachment()
    {
        if (!Request?.ContentType.Contains("multipart/") ?? true)
        {
            throw new BadRequestException("Invalid content.");
        }
    }

    private void ValidateClientVersionForFido2CredentialSupport(Cipher cipher)
    {
        if (cipher.Type == Core.Vault.Enums.CipherType.Login
            && !cipher.IsDataBlobEncrypted()
            && !string.IsNullOrEmpty(cipher.Data))
        {
            try
            {
                var loginData = JsonSerializer.Deserialize<CipherLoginData>(cipher.Data);
                if (loginData?.Fido2Credentials != null && _currentContext.ClientVersion < _fido2KeyCipherMinimumVersion)
                {
                    throw new BadRequestException("Cannot edit item. Update to the latest version of Bitwarden and try again.");
                }
            }
            catch (JsonException)
            {
                // Existing stored data is corrupt — skip Fido2 check so a valid PUT can overwrite it.
                _logger.LogWarning(
                    "Cipher {CipherId} has corrupt Data and could not be deserialized for Fido2 credential validation.",
                    cipher.Id);
            }
        }
    }

    /// <summary>
    /// Validates that the cipher in <paramref name="model"/> was encrypted by the acting user.
    /// <para>
    /// Deprecated in favor of <see cref="ValidateCipherEncryptedByUser"/>, which identifies the key
    /// rather than the user. Only checked when the client sends the field.
    /// </para>
    /// </summary>
    private void ValidateCipherEncryptedForUser(CipherRequestModel model, Guid userId, Guid? cipherId = null)
    {
#pragma warning disable CS0618 // EncryptedFor is deprecated, but is still honored for clients that send it.
        var encryptedFor = model.EncryptedFor;
#pragma warning restore CS0618

        if (encryptedFor != null && encryptedFor != userId)
        {
            _logger.LogError(
                "Cipher was not encrypted for the current user. CipherId: {CipherId}, CurrentUser: {CurrentUserId}, EncryptedFor: {EncryptedFor}",
                cipherId, userId, encryptedFor);
            throw new BadRequestException("Cipher was not encrypted for the current user. Please try again.");
        }
    }

    /// <summary>
    /// Validates that the cipher in <paramref name="model"/> was encrypted by the acting user, with the
    /// key that owns it.
    /// <para>
    /// The key id check only applies to user-owned ciphers. An organization cipher is encrypted with the
    /// organization key, and organizations carry no key id yet, so there is nothing to compare against.
    /// Once organizations have a key id, compare against it here.
    /// </para>
    /// <para>
    /// Even for a user-owned cipher the key id is only compared when both sides are present: the client
    /// may predate the field, and the user may not have a key id recorded yet. This mirrors
    /// <see cref="Core.KeyManagement.Models.Data.MasterPasswordUnlockData.ValidateKeyIdUnchangedForUser"/>.
    /// </para>
    /// </summary>
    private void ValidateCipherEncryptedByUser(CipherRequestModel model, User user, bool isOrganizationCipher,
        Guid? cipherId = null)
    {
        ValidateCipherEncryptedForUser(model, user.Id, cipherId);

        if (isOrganizationCipher)
        {
            return;
        }

        var currentUserKeyId = user.GetUserKeyId();
        var encryptedByKeyId = model.GetEncryptedByKeyId();
        if (currentUserKeyId is null || encryptedByKeyId is null)
        {
            // Either the user has no key id recorded yet, or the client predates the field; nothing to compare.
            return;
        }

        if (!currentUserKeyId.Equals(encryptedByKeyId))
        {
            _logger.LogError(
                "Cipher was not encrypted with the current user key. CipherId: {CipherId}, CurrentUser: {CurrentUserId}, EncryptedByKeyId: {EncryptedByKeyId}",
                cipherId, user.Id, encryptedByKeyId);
            throw new BadRequestException("Cipher was not encrypted with the current user key. Please try again.");
        }
    }

    private async Task<CipherOrganizationDetails> GetByIdAsyncAdmin(Guid cipherId)
    {
        return await _cipherRepository.GetOrganizationDetailsByIdAsync(cipherId);
    }

    private async Task<CipherDetails> GetByIdAsync(Guid cipherId, Guid userId)
    {
        return await _cipherRepository.GetByIdAsync(cipherId, userId);
    }

    private DateTime? GetLastKnownRevisionDateFromForm()
    {
        DateTime? lastKnownRevisionDate = null;
        if (Request.Form.TryGetValue("lastKnownRevisionDate", out var dateValue))
        {
            if (!DateTime.TryParse(dateValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedDate))
            {
                throw new BadRequestException("Invalid lastKnownRevisionDate format.");
            }
            lastKnownRevisionDate = parsedDate;
        }

        return lastKnownRevisionDate;
    }
#nullable enable

    private async Task<OrganizationAbility?> GetOrganizationAbilityAsync(CipherDetails cipher)
    {
        if (cipher.OrganizationId.HasValue)
        {
            return await _organizationAbilityCacheService.GetOrganizationAbilityAsync(cipher.OrganizationId.Value);
        }
        return null;
    }

    private static OrganizationAbility? GetOrganizationAbility(CipherDetails cipher, IDictionary<Guid, OrganizationAbility> organizationAbilities) =>
        cipher.OrganizationId.HasValue && organizationAbilities.TryGetValue(cipher.OrganizationId.Value, out var ability) ? ability : null;

    private async Task<IDictionary<Guid, OrganizationAbility>> GetOrganizationAbilitiesAsync(
        IEnumerable<CipherDetails> ciphers)
    {
        var orgIds = ciphers
            .Where(c => c.OrganizationId.HasValue)
            .Select(c => c.OrganizationId!.Value)
            .Distinct()
            .ToList();

        if (orgIds.Count == 0)
        {
            return new Dictionary<Guid, OrganizationAbility>();
        }

        return await _organizationAbilityCacheService.GetOrganizationAbilitiesAsync(orgIds);
    }

}
