using System.Text.Json;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.Billing.Pricing;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data.Organizations;
using Bit.Core.Pam.Services;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Core.Vault.Authorization.Permissions;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Queries;
using Bit.Core.Vault.Repositories;
namespace Bit.Core.Vault.Services;

public class CipherService : ICipherService
{
    public const long MAX_FILE_SIZE = Constants.FileSize501mb;
    public const string MAX_FILE_SIZE_READABLE = "500 MB";
    private readonly ICipherRepository _cipherRepository;
    private readonly IFolderRepository _folderRepository;
    private readonly ICollectionRepository _collectionRepository;
    private readonly IUserRepository _userRepository;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly ICollectionCipherRepository _collectionCipherRepository;
    private readonly ISecurityTaskRepository _securityTaskRepository;
    private readonly IPushNotificationService _pushService;
    private readonly ICipherSyncPushService _cipherSyncPushService;
    private readonly IAttachmentStorageService _attachmentStorageService;
    private readonly IEventService _eventService;
    private readonly IUserService _userService;
    private readonly GlobalSettings _globalSettings;
    private const long _fileSizeLeeway = 1024L * 1024L; // 1MB
    private readonly IGetCipherPermissionsForUserQuery _getCipherPermissionsForUserQuery;
    private readonly IPolicyRequirementQuery _policyRequirementQuery;
    private readonly IOrganizationAbilityCacheService _organizationAbilityCacheService;
    private readonly IPricingClient _pricingClient;
    private readonly ICipherLeaseGate _cipherLeaseGate;
    private readonly IPartialCipherWriteGuard _partialCipherWriteGuard;
    private readonly ILeasingBypassAudit _leasingBypassAudit;

    public CipherService(
        ICipherRepository cipherRepository,
        IFolderRepository folderRepository,
        ICollectionRepository collectionRepository,
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        ICollectionCipherRepository collectionCipherRepository,
        ISecurityTaskRepository securityTaskRepository,
        IPushNotificationService pushService,
        ICipherSyncPushService cipherSyncPushService,
        IAttachmentStorageService attachmentStorageService,
        IEventService eventService,
        IUserService userService,
        GlobalSettings globalSettings,
        IGetCipherPermissionsForUserQuery getCipherPermissionsForUserQuery,
        IPolicyRequirementQuery policyRequirementQuery,
        IOrganizationAbilityCacheService organizationAbilityCacheService,
        IPricingClient pricingClient,
        ICipherLeaseGate cipherLeaseGate,
        IPartialCipherWriteGuard partialCipherWriteGuard,
        ILeasingBypassAudit leasingBypassAudit)
    {
        _cipherRepository = cipherRepository;
        _folderRepository = folderRepository;
        _collectionRepository = collectionRepository;
        _userRepository = userRepository;
        _organizationRepository = organizationRepository;
        _collectionCipherRepository = collectionCipherRepository;
        _securityTaskRepository = securityTaskRepository;
        _pushService = pushService;
        _cipherSyncPushService = cipherSyncPushService;
        _attachmentStorageService = attachmentStorageService;
        _eventService = eventService;
        _userService = userService;
        _globalSettings = globalSettings;
        _getCipherPermissionsForUserQuery = getCipherPermissionsForUserQuery;
        _policyRequirementQuery = policyRequirementQuery;
        _organizationAbilityCacheService = organizationAbilityCacheService;
        _pricingClient = pricingClient;
        _cipherLeaseGate = cipherLeaseGate;
        _partialCipherWriteGuard = partialCipherWriteGuard;
        _leasingBypassAudit = leasingBypassAudit;
    }

    public async Task SaveAsync(Cipher cipher, Guid savingUserId, DateTime? lastKnownRevisionDate,
        IEnumerable<Guid>? collectionIds = null, bool skipPermissionCheck = false, bool limitCollectionScope = true)
    {
        if (!skipPermissionCheck && !(await UserCanEditAsync(cipher, savingUserId)))
        {
            throw new BadRequestException("You do not have permissions to edit this.");
        }

        // Not under skipPermissionCheck: admin saves can hold a partial too.
        await _partialCipherWriteGuard.EnsureNotPartialShapedAsync(cipher);

        // Editing an existing leasing-gated cipher requires a valid active lease; new ciphers are never gated.
        if (cipher.Id != default(Guid))
        {
            await EnsureLeaseAllowsMutationAsync(savingUserId, cipher, orgAdmin: skipPermissionCheck);
        }

        if (cipher.Id == default(Guid))
        {
            if (cipher.OrganizationId.HasValue && collectionIds != null)
            {
                if (limitCollectionScope)
                {
                    // Set user ID to limit scope of collection ids in the create sproc
                    cipher.UserId = savingUserId;
                }
                else
                {
                    // Without a user scope the create sproc accepts any org collection, including another member's My Items.
                    await EnsureNoForeignDefaultCollectionsAsync(cipher.OrganizationId.Value, collectionIds, savingUserId);
                }
                await _cipherRepository.CreateAsync(cipher, collectionIds);
            }
            else
            {
                await _cipherRepository.CreateAsync(cipher);
            }
            await _eventService.LogCipherEventAsync(cipher, Bit.Core.Enums.EventType.Cipher_Created);

            // push
            await _cipherSyncPushService.PushSyncCipherCreateAsync(cipher, collectionIds ?? Array.Empty<Guid>());
        }
        else
        {
            ValidateCipherLastKnownRevisionDate(cipher, lastKnownRevisionDate);
            cipher.RevisionDate = DateTime.UtcNow;
            await _cipherRepository.ReplaceAsync(cipher);
            await _eventService.LogCipherEventAsync(cipher, Bit.Core.Enums.EventType.Cipher_Updated);

            // push
            await _cipherSyncPushService.PushSyncCipherUpdateAsync(cipher, collectionIds ?? Array.Empty<Guid>());
        }
    }

    public async Task SaveDetailsAsync(CipherDetails cipher, Guid savingUserId, DateTime? lastKnownRevisionDate,
        IEnumerable<Guid>? collectionIds = null, bool skipPermissionCheck = false)
    {
        if (!skipPermissionCheck && !(await UserCanEditAsync(cipher, savingUserId)))
        {
            throw new BadRequestException("You do not have permissions to edit this.");
        }

        // Not under skipPermissionCheck: admin saves can hold a partial too.
        await _partialCipherWriteGuard.EnsureNotPartialShapedAsync(cipher);

        // Editing an existing leasing-gated cipher requires a valid active lease; new ciphers are never gated.
        if (cipher.Id != default(Guid))
        {
            await EnsureLeaseAllowsMutationAsync(savingUserId, cipher, orgAdmin: skipPermissionCheck);
        }

        cipher.UserId = savingUserId;
        if (cipher.Id == default(Guid))
        {
            if (cipher.OrganizationId.HasValue && collectionIds != null)
            {
                var existingCollectionIds = (await _collectionRepository.GetManyByOrganizationIdAsync(cipher.OrganizationId.Value)).Select(c => c.Id);
                if (collectionIds.Except(existingCollectionIds).Any())
                {
                    throw new BadRequestException("Specified CollectionId does not exist on the specified Organization.");
                }
                await _cipherRepository.CreateAsync(cipher, collectionIds);
            }
            else
            {
                var organizationDataOwnershipPolicyRequirement =
                    await _policyRequirementQuery.GetAsync<OrganizationDataOwnershipPolicyRequirement>(savingUserId);

                if (organizationDataOwnershipPolicyRequirement.State == OrganizationDataOwnershipState.Enabled)
                {
                    throw new BadRequestException("Due to an Enterprise Policy, you are restricted from saving items to your personal vault.");
                }
                await _cipherRepository.CreateAsync(cipher);
            }
            await _eventService.LogCipherEventAsync(cipher, Bit.Core.Enums.EventType.Cipher_Created);

            if (cipher.OrganizationId.HasValue)
            {
                var org = await _organizationRepository.GetByIdAsync(cipher.OrganizationId.Value);
                if (org != null)
                {
                    cipher.OrganizationUseTotp = org.UseTotp;
                }
            }

            // push
            await _cipherSyncPushService.PushSyncCipherCreateAsync(cipher, collectionIds ?? Array.Empty<Guid>());
        }
        else
        {
            ValidateCipherLastKnownRevisionDate(cipher, lastKnownRevisionDate);
            cipher.RevisionDate = DateTime.UtcNow;
            await ValidateChangeInCollectionsAsync(cipher, collectionIds, savingUserId);
            await _cipherRepository.ReplaceAsync(cipher);
            await _eventService.LogCipherEventAsync(cipher, Bit.Core.Enums.EventType.Cipher_Updated);

            // push
            await _cipherSyncPushService.PushSyncCipherUpdateAsync(cipher, collectionIds ?? Array.Empty<Guid>());
        }
    }

    public async Task UploadFileForExistingAttachmentAsync(Stream stream, Cipher cipher, CipherAttachment.MetaData attachment, Guid savingUserId, bool orgAdmin = false)
    {
        if (attachment == null)
        {
            throw new BadRequestException("Cipher attachment does not exist");
        }

        // Only a pending upload may receive file content. Accepting a validated attachment would let a
        // member who can edit, but not delete, overwrite its content or trigger the size-mismatch cleanup.
        if (attachment.Validated)
        {
            throw new BadRequestException("Cipher attachment has already been uploaded.");
        }

        await ValidateCipherEditForAttachmentAsync(cipher, savingUserId, orgAdmin, attachment.Size);

        await _attachmentStorageService.UploadNewAttachmentAsync(stream, cipher, attachment);

        if (!await ValidateCipherAttachmentFile(cipher, attachment))
        {
            throw new BadRequestException("File received does not match expected file length.");
        }
    }

    public async Task<(string attachmentId, string uploadUrl)> CreateAttachmentForDelayedUploadAsync(Cipher cipher,
        string key, string fileName, long fileSize, bool adminRequest, Guid savingUserId, DateTime? lastKnownRevisionDate = null)
    {
        ValidateCipherLastKnownRevisionDate(cipher, lastKnownRevisionDate);
        await ValidateCipherEditForAttachmentAsync(cipher, savingUserId, adminRequest, fileSize);

        var attachmentId = Utilities.CoreHelpers.SecureRandomString(32, upper: false, special: false);
        var data = new CipherAttachment.MetaData
        {
            AttachmentId = attachmentId,
            FileName = fileName,
            Key = key,
            Size = fileSize,
            Validated = false,
        };

        var uploadUrl = await _attachmentStorageService.GetAttachmentUploadUrlAsync(cipher, data);

        await _cipherRepository.UpdateAttachmentAsync(new CipherAttachment
        {
            Id = cipher.Id,
            UserId = cipher.UserId,
            OrganizationId = cipher.OrganizationId,
            AttachmentId = attachmentId,
            AttachmentData = JsonSerializer.Serialize(data)
        });
        cipher.AddAttachment(attachmentId, data);

        await _eventService.LogCipherEventAsync(cipher, Bit.Core.Enums.EventType.Cipher_AttachmentCreated);

        // Update the revision date when an attachment is added
        cipher.RevisionDate = DateTime.UtcNow;
        await _cipherRepository.ReplaceAsync((CipherDetails)cipher);

        await _cipherSyncPushService.PushSyncCipherUpdateAsync(cipher, Array.Empty<Guid>());

        return (attachmentId, uploadUrl);
    }

    public async Task CreateAttachmentAsync(Cipher cipher, Stream stream, string fileName, string key,
        long requestLength, Guid savingUserId, bool orgAdmin = false, DateTime? lastKnownRevisionDate = null)
    {
        ValidateCipherLastKnownRevisionDate(cipher, lastKnownRevisionDate);
        await ValidateCipherEditForAttachmentAsync(cipher, savingUserId, orgAdmin, requestLength);

        var attachmentId = Utilities.CoreHelpers.SecureRandomString(32, upper: false, special: false);
        var data = new CipherAttachment.MetaData
        {
            AttachmentId = attachmentId,
            FileName = fileName,
            Key = key,
            // Pending until ValidateCipherAttachmentFile confirms the size, so a mismatch cleans up the record.
            Validated = false,
        };

        await _attachmentStorageService.UploadNewAttachmentAsync(stream, cipher, data);
        // Must read stream length after it has been saved, otherwise it's 0
        data.Size = stream.Length;

        try
        {
            var attachment = new CipherAttachment
            {
                Id = cipher.Id,
                UserId = cipher.UserId,
                OrganizationId = cipher.OrganizationId,
                AttachmentId = attachmentId,
                AttachmentData = JsonSerializer.Serialize(data)
            };

            await _cipherRepository.UpdateAttachmentAsync(attachment);
            cipher.AddAttachment(attachmentId, data);

            if (!await ValidateCipherAttachmentFile(cipher, data))
            {
                throw new Exception("Content-Length does not match uploaded file size");
            }

            // AddAttachment serialized the pending state into cipher.Attachments; re-serialize now that the
            // attachment is validated so ReplaceAsync does not overwrite Validated = true with false.
            var attachments = cipher.GetAttachments();
            attachments[attachmentId] = data;
            cipher.SetAttachments(attachments);
        }
        catch
        {
            // Clean up since this is not transactional
            await _attachmentStorageService.DeleteAttachmentAsync(cipher.Id, data);
            throw;
        }

        await _eventService.LogCipherEventAsync(cipher, Bit.Core.Enums.EventType.Cipher_AttachmentCreated);

        // Update the revision date when an attachment is added
        cipher.RevisionDate = DateTime.UtcNow;
        await _cipherRepository.ReplaceAsync((CipherDetails)cipher);

        // push
        await _cipherSyncPushService.PushSyncCipherUpdateAsync(cipher, Array.Empty<Guid>());
    }

    public async Task CreateAttachmentShareAsync(Cipher cipher, Stream stream, string fileName, string key,
        long requestLength, string attachmentId, Guid organizationId)
    {
        try
        {
            if (requestLength < 1)
            {
                throw new BadRequestException("No data to attach.");
            }

            if (cipher.Id == default(Guid))
            {
                throw new BadRequestException(nameof(cipher.Id));
            }

            if (cipher.OrganizationId.HasValue)
            {
                throw new BadRequestException("Cipher belongs to an organization already.");
            }

            var org = await _organizationRepository.GetByIdAsync(organizationId);
            if (org == null || !org.MaxStorageGb.HasValue)
            {
                throw new BadRequestException("This organization cannot use attachments.");
            }

            var storageBytesRemaining = org.StorageBytesRemaining();
            if (storageBytesRemaining < requestLength)
            {
                throw new BadRequestException("Not enough storage available for this organization.");
            }

            var attachments = cipher.GetAttachments();
            if (!attachments.TryGetValue(attachmentId, out var originalAttachmentMetadata))
            {
                throw new BadRequestException($"Cipher does not own specified attachment");
            }

            if (originalAttachmentMetadata.TempMetadata != null)
            {
                throw new BadRequestException("Another process is trying to migrate this attachment");
            }

            // Clone metadata to be modified and saved into the TempMetadata,
            // we cannot change the metadata here directly because if the subsequent endpoint fails
            // to be called, then the metadata would stay corrupted.
            var attachmentMetadata = CoreHelpers.CloneObject(originalAttachmentMetadata);
            attachmentMetadata.AttachmentId = originalAttachmentMetadata.AttachmentId;
            originalAttachmentMetadata.TempMetadata = attachmentMetadata;

            if (key != null)
            {
                attachmentMetadata.Key = key;
                attachmentMetadata.FileName = fileName;
            }

            await _attachmentStorageService.UploadShareAttachmentAsync(stream, cipher.Id, organizationId,
                attachmentMetadata);

            // Previous call may alter metadata
            var updatedAttachment = new CipherAttachment
            {
                Id = cipher.Id,
                UserId = cipher.UserId,
                OrganizationId = cipher.OrganizationId,
                AttachmentId = attachmentId,
                AttachmentData = JsonSerializer.Serialize(originalAttachmentMetadata)
            };

            await _cipherRepository.UpdateAttachmentAsync(updatedAttachment);
        }
        catch
        {
            await _attachmentStorageService.CleanupAsync(cipher.Id);
            throw;
        }
    }

    public async Task<bool> ValidateCipherAttachmentFile(Cipher cipher, CipherAttachment.MetaData attachmentData)
    {
        var (valid, realSize) = await _attachmentStorageService.ValidateFileAsync(cipher, attachmentData, _fileSizeLeeway);

        if (!valid || realSize > MAX_FILE_SIZE)
        {
            // File reported differs in size from that promised. Must be a rogue client. Clean up the
            // pending attachment, but never delete one that was already validated: this path performs no
            // delete-permission check.
            if (!attachmentData.Validated)
            {
                await DeleteAttachmentAsync(cipher, attachmentData, false);
            }

            return false;
        }
        // Update Send data if necessary
        if (realSize.HasValue && realSize != attachmentData.Size)
        {
            attachmentData.Size = realSize.Value;
        }
        attachmentData.Validated = true;

        var updatedAttachment = new CipherAttachment
        {
            Id = cipher.Id,
            UserId = cipher.UserId,
            OrganizationId = cipher.OrganizationId,
            AttachmentId = attachmentData.AttachmentId,
            AttachmentData = JsonSerializer.Serialize(attachmentData)
        };


        await _cipherRepository.UpdateAttachmentAsync(updatedAttachment);

        return valid;
    }

    public async Task<AttachmentResponseData> GetAttachmentDownloadDataAsync(Cipher? cipher, string attachmentId)
    {
        if (cipher == null)
        {
            throw new NotFoundException();
        }

        var attachments = cipher.GetAttachments() ?? new Dictionary<string, CipherAttachment.MetaData>();

        if (!attachments.TryGetValue(attachmentId, out var data))
        {
            throw new NotFoundException();
        }

        var url = await _attachmentStorageService.GetAttachmentDownloadUrlAsync(cipher, data);

        var response = new AttachmentResponseData
        {
            Cipher = cipher,
            Data = data,
            Id = attachmentId,
            Url = url,
        };

        return response;
    }

    public async Task DeleteAsync(CipherDetails cipherDetails, Guid deletingUserId, bool orgAdmin = false)
    {
        if (!orgAdmin && !await UserCanDeleteAsync(cipherDetails, deletingUserId))
        {
            throw new BadRequestException("You do not have permissions to delete this.");
        }

        await EnsureLeaseAllowsMutationAsync(deletingUserId, cipherDetails, orgAdmin);

        var collectionIds = await GetCollectionIdsForPushAsync(cipherDetails);

        await _cipherRepository.DeleteAsync(cipherDetails);
        await _attachmentStorageService.DeleteAttachmentsForCipherAsync(cipherDetails.Id);
        await _eventService.LogCipherEventAsync(cipherDetails, EventType.Cipher_Deleted);

        // push
        await _cipherSyncPushService.PushSyncCipherDeleteAsync(cipherDetails, collectionIds);
    }

    public async Task DeleteManyAsync(IEnumerable<Guid> cipherIds, Guid deletingUserId, Guid? organizationId = null, bool orgAdmin = false)
    {
        var cipherIdsSet = new HashSet<Guid>(cipherIds);
        var deletingCiphers = new List<Cipher>();

        if (orgAdmin && organizationId.HasValue)
        {
            var ciphers = await _cipherRepository.GetManyByOrganizationIdAsync(organizationId.Value);
            deletingCiphers = ciphers.Where(c => cipherIdsSet.Contains(c.Id)).ToList();
            await _cipherLeaseGate.EnsureCanMutateManyAsAdminAsync(deletingUserId, organizationId.Value, deletingCiphers);
            await _cipherRepository.DeleteByIdsOrganizationIdAsync(deletingCiphers.Select(c => c.Id), organizationId.Value);
        }
        else
        {
            var ciphers = await _cipherRepository.GetManyByUserIdAsync(deletingUserId);
            var filteredCiphers = await FilterCiphersByDeletePermission(ciphers, cipherIdsSet, deletingUserId);
            deletingCiphers = filteredCiphers.Select(c => (Cipher)c).ToList();
            await _cipherLeaseGate.EnsureCanMutateManyAsync(deletingUserId, deletingCiphers);
            await _cipherRepository.DeleteAsync(deletingCiphers.Select(c => c.Id), deletingUserId);
        }

        // Clean up attachment files from storage
        foreach (var cipher in deletingCiphers)
        {
            await _attachmentStorageService.DeleteAttachmentsForCipherAsync(cipher.Id);
        }

        var events = deletingCiphers.Select(c =>
            new Tuple<Cipher, EventType, DateTime?>(c, EventType.Cipher_Deleted, null));
        foreach (var eventsBatch in events.Chunk(100))
        {
            await _eventService.LogCipherEventsAsync(eventsBatch);
        }

        // push
        await _pushService.PushSyncCiphersAsync(deletingUserId);
    }

    public async Task<DeleteAttachmentResponseData> DeleteAttachmentAsync(CipherDetails cipherDetails, string attachmentId, Guid deletingUserId,
        bool orgAdmin = false)
    {
        if (!orgAdmin && !await UserCanDeleteAsync(cipherDetails, deletingUserId))
        {
            throw new BadRequestException("You do not have permissions to delete this.");
        }

        await EnsureLeaseAllowsMutationAsync(deletingUserId, cipherDetails, orgAdmin);

        if (!cipherDetails.ContainsAttachment(attachmentId))
        {
            throw new NotFoundException();
        }

        return await DeleteAttachmentAsync(cipherDetails, cipherDetails.GetAttachments()[attachmentId], orgAdmin)
            ?? throw new NotFoundException();
    }

    public async Task PurgeAsync(Guid organizationId)
    {
        var org = await _organizationRepository.GetByIdAsync(organizationId);
        if (org == null)
        {
            throw new NotFoundException();
        }


        await DeleteAttachmentsForOrganizationAsync(organizationId, excludeDefaultUserCollectionCiphers: true);

        await _cipherRepository.DeleteByOrganizationIdAsync(organizationId);

        await _eventService.LogOrganizationEventAsync(org, EventType.Organization_PurgedVault);
    }

    public async Task DeleteAttachmentsForOrganizationAsync(Guid organizationId, bool excludeDefaultUserCollectionCiphers = false)
    {
        var ciphers = await _cipherRepository.GetManyByOrganizationIdAsync(organizationId);

        if (excludeDefaultUserCollectionCiphers)
        {
            var defaultCollectionIds = (await _collectionRepository.GetManyByOrganizationIdAsync(organizationId))
                .Where(c => c.Type == CollectionType.DefaultUserCollection)
                .Select(c => c.Id)
                .ToHashSet();

            var cipherIdsInDefaultCollection = (await _collectionCipherRepository.GetManyByOrganizationIdAsync(organizationId))
                .Where(cc => defaultCollectionIds.Contains(cc.CollectionId))
                .Select(cc => cc.CipherId)
                .ToHashSet();

            ciphers = ciphers.Where(c => !cipherIdsInDefaultCollection.Contains(c.Id)).ToList();
        }

        var cipherIdsWithAttachments = ciphers.Where(c => c.GetAttachments()?.Count > 0).Select(c => c.Id);

        foreach (var cipherId in cipherIdsWithAttachments)
        {
            await _attachmentStorageService.DeleteAttachmentsForCipherAsync(cipherId);
        }
    }

    public async Task MoveManyAsync(IEnumerable<Guid> cipherIds, Guid? destinationFolderId, Guid movingUserId)
    {
        if (destinationFolderId.HasValue)
        {
            var folder = await _folderRepository.GetByIdAsync(destinationFolderId.Value);
            if (folder == null || folder.UserId != movingUserId)
            {
                throw new BadRequestException("Invalid folder.");
            }
        }

        await _cipherRepository.MoveAsync(cipherIds, destinationFolderId, movingUserId);
        // push
        await _pushService.PushSyncCiphersAsync(movingUserId);
    }

    public async Task SaveFolderAsync(Folder folder)
    {
        if (folder.Id == default(Guid))
        {
            await _folderRepository.CreateAsync(folder);

            // push
            await _pushService.PushSyncFolderCreateAsync(folder);
        }
        else
        {
            folder.RevisionDate = DateTime.UtcNow;
            await _folderRepository.UpsertAsync(folder);

            // push
            await _pushService.PushSyncFolderUpdateAsync(folder);
        }
    }

    public async Task DeleteFolderAsync(Folder folder)
    {
        await _folderRepository.DeleteAsync(folder);

        // push
        await _pushService.PushSyncFolderDeleteAsync(folder);
    }

    public async Task ShareAsync(Cipher originalCipher, Cipher cipher, Guid organizationId,
        IEnumerable<Guid> collectionIds, Guid sharingUserId, DateTime? lastKnownRevisionDate)
    {
        var attachments = cipher.GetAttachments() ?? new Dictionary<string, CipherAttachment.MetaData>();
        var hasOldAttachments = attachments.Values.Any(a => a.Key == null);
        var updatedCipher = false;
        var migratedAttachments = false;
        var originalAttachments = CoreHelpers.CloneObject(originalCipher.GetAttachments()) ?? new Dictionary<string, CipherAttachment.MetaData>();

        try
        {
            await ValidateCipherCanBeShared(cipher, sharingUserId, organizationId, lastKnownRevisionDate);
            await ValidateChangeInCollectionsAsync(cipher, collectionIds, sharingUserId);

            // Sproc will not save this UserId on the cipher. It is used limit scope of the collectionIds.
            cipher.UserId = sharingUserId;
            cipher.OrganizationId = organizationId;
            cipher.RevisionDate = DateTime.UtcNow;

            if (hasOldAttachments)
            {
                var attachmentsWithUpdatedMetadata = originalCipher.GetAttachments() ?? new Dictionary<string, CipherAttachment.MetaData>();
                var attachmentsToUpdateMetadata = CoreHelpers.CloneObject(attachments);
                foreach (var updatedMetadata in attachmentsWithUpdatedMetadata.Where(a => a.Value?.TempMetadata != null))
                {
                    if (attachmentsToUpdateMetadata.ContainsKey(updatedMetadata.Key))
                    {
                        attachmentsToUpdateMetadata[updatedMetadata.Key] = updatedMetadata.Value.TempMetadata;
                    }
                }
                cipher.SetAttachments(attachmentsToUpdateMetadata);
            }

            if (!await _cipherRepository.ReplaceAsync(cipher, collectionIds))
            {
                throw new BadRequestException("Unable to save.");
            }

            updatedCipher = true;
            await _eventService.LogCipherEventAsync(cipher, Bit.Core.Enums.EventType.Cipher_Shared);

            if (hasOldAttachments)
            {
                // migrate old attachments
                foreach (var attachment in attachments.Values.Where(a => a.TempMetadata != null).Select(a => a.TempMetadata!))
                {
                    await _attachmentStorageService.StartShareAttachmentAsync(cipher.Id, organizationId,
                        attachment);
                    migratedAttachments = true;
                }

                // commit attachment migration
                await _attachmentStorageService.CleanupAsync(cipher.Id);
            }
        }
        catch
        {
            // roll everything back
            if (updatedCipher)
            {
                if (hasOldAttachments)
                {
                    foreach (var item in originalAttachments)
                    {
                        item.Value.TempMetadata = null;
                    }
                    originalCipher.SetAttachments(originalAttachments);
                }

                var currentCollectionsForCipher = await _collectionCipherRepository.GetManyByUserIdCipherIdAsync(sharingUserId, originalCipher.Id);
                var currentCollectionIdsForCipher = currentCollectionsForCipher.Select(c => c.CollectionId).ToList();
                currentCollectionIdsForCipher.RemoveAll(id => collectionIds.Contains(id));

                await _collectionCipherRepository.UpdateCollectionsAsync(originalCipher.Id, sharingUserId, currentCollectionIdsForCipher);
                await _cipherRepository.ReplaceAsync(originalCipher);
            }

            if (!hasOldAttachments || !migratedAttachments)
            {
                throw;
            }

            if (updatedCipher)
            {
                await _userRepository.UpdateStorageAsync(sharingUserId);
                await _organizationRepository.UpdateStorageAsync(organizationId);
            }

            foreach (var attachment in attachments.Where(a => a.Value.Key == null))
            {
                await _attachmentStorageService.RollbackShareAttachmentAsync(cipher.Id, organizationId,
                    attachment.Value, originalAttachments[attachment.Key].ContainerName);
            }

            await _attachmentStorageService.CleanupAsync(cipher.Id);
            throw;
        }

        // push
        await _cipherSyncPushService.PushSyncCipherUpdateAsync(cipher, collectionIds);
    }

    public async Task<IEnumerable<CipherDetails>> ShareManyAsync(IEnumerable<(CipherDetails cipher, DateTime? lastKnownRevisionDate)> cipherInfos,
        Guid organizationId, IEnumerable<Guid> collectionIds, Guid sharingUserId)
    {
        var cipherIds = new List<Guid>();
        foreach (var (cipher, lastKnownRevisionDate) in cipherInfos)
        {
            await ValidateCipherCanBeShared(cipher, sharingUserId, organizationId, lastKnownRevisionDate);

            cipher.UserId = null;
            cipher.OrganizationId = organizationId;
            cipher.RevisionDate = DateTime.UtcNow;
            cipherIds.Add(cipher.Id);
        }

        await _cipherRepository.UpdateCiphersAsync(sharingUserId, cipherInfos.Select(c => c.cipher));
        await _collectionCipherRepository.UpdateCollectionsForCiphersAsync(cipherIds, sharingUserId,
            organizationId, collectionIds);

        var events = cipherInfos.Select(c =>
            new Tuple<Cipher, EventType, DateTime?>(c.cipher, EventType.Cipher_Shared, null));
        foreach (var eventsBatch in events.Chunk(100))
        {
            await _eventService.LogCipherEventsAsync(eventsBatch);
        }

        // push
        await _pushService.PushSyncCiphersAsync(sharingUserId);
        return cipherInfos.Select(c => c.cipher);
    }

    public async Task SaveCollectionsAsync(Cipher cipher, IEnumerable<Guid> collectionIds, Guid savingUserId,
        bool orgAdmin)
    {
        if (cipher.Id == default(Guid))
        {
            throw new BadRequestException(nameof(cipher.Id));
        }

        if (!cipher.OrganizationId.HasValue)
        {
            throw new BadRequestException("Cipher must belong to an organization.");
        }

        // Another member's personal cipher may not be shared, even by an admin.
        var unsharedDefaultCollectionIds = await GetUnsharedDefaultCollectionIdsAsync(cipher);
        if (unsharedDefaultCollectionIds.Count > 0)
        {
            var ownedDefaultCollectionIds = await GetOwnedDefaultCollectionIdsAsync(savingUserId);
            if (unsharedDefaultCollectionIds.Any(id => !ownedDefaultCollectionIds.Contains(id)))
            {
                throw new NotFoundException();
            }
        }

        await ValidateChangeInCollectionsAsync(cipher, collectionIds, savingUserId);

        cipher.RevisionDate = DateTime.UtcNow;

        // The sprocs will validate that all collections belong to this org/user and that they have
        // proper write permissions.
        if (orgAdmin)
        {
            await _cipherLeaseGate.EnsureCanMutateAsAdminAsync(savingUserId, cipher);
            await _leasingBypassAudit.AuditCollectionChangeAsync(cipher.OrganizationId.Value, savingUserId,
                [cipher.Id], () => _collectionCipherRepository.UpdateCollectionsForAdminAsync(cipher.Id,
                    cipher.OrganizationId.Value, collectionIds));
        }
        else
        {
            if (!(await UserCanEditAsync(cipher, savingUserId)))
            {
                throw new BadRequestException("You do not have permissions to edit this.");
            }
            await _cipherLeaseGate.EnsureCanMutateAsync(savingUserId, cipher);
            await _leasingBypassAudit.AuditCollectionChangeAsync(cipher.OrganizationId.Value, savingUserId,
                [cipher.Id], () => _collectionCipherRepository.UpdateCollectionsAsync(cipher.Id, savingUserId,
                    collectionIds));
        }

        await _eventService.LogCipherEventAsync(cipher, EventType.Cipher_UpdatedCollections);

        // push
        await _cipherSyncPushService.PushSyncCipherUpdateAsync(cipher, collectionIds);
    }

    public async Task SoftDeleteAsync(CipherDetails cipherDetails, Guid deletingUserId, bool orgAdmin = false)
    {
        if (!orgAdmin && !await UserCanDeleteAsync(cipherDetails, deletingUserId))
        {
            throw new BadRequestException("You do not have permissions to soft delete this.");
        }

        await EnsureLeaseAllowsMutationAsync(deletingUserId, cipherDetails, orgAdmin);

        if (cipherDetails.DeletedDate.HasValue)
        {
            // Already soft-deleted, we can safely ignore this
            return;
        }

        cipherDetails.DeletedDate = cipherDetails.RevisionDate = DateTime.UtcNow;

        await _securityTaskRepository.MarkAsCompleteByCipherIds([cipherDetails.Id]);
        await _cipherRepository.UpsertAsync(cipherDetails);
        await _eventService.LogCipherEventAsync(cipherDetails, EventType.Cipher_SoftDeleted);

        // push
        await _cipherSyncPushService.PushSyncCipherUpdateAsync(cipherDetails, Array.Empty<Guid>());
    }

    public async Task SoftDeleteManyAsync(IEnumerable<Guid> cipherIds, Guid deletingUserId, Guid? organizationId, bool orgAdmin)
    {
        var cipherIdsSet = new HashSet<Guid>(cipherIds);
        var deletingCiphers = new List<Cipher>();

        if (orgAdmin && organizationId.HasValue)
        {
            var ciphers = await _cipherRepository.GetManyByOrganizationIdAsync(organizationId.Value);
            deletingCiphers = ciphers.Where(c => cipherIdsSet.Contains(c.Id)).ToList();
            await _cipherLeaseGate.EnsureCanMutateManyAsAdminAsync(deletingUserId, organizationId.Value, deletingCiphers);
            await _cipherRepository.SoftDeleteByIdsOrganizationIdAsync(deletingCiphers.Select(c => c.Id), organizationId.Value);
        }
        else
        {
            var ciphers = await _cipherRepository.GetManyByUserIdAsync(deletingUserId);
            var filteredCiphers = await FilterCiphersByDeletePermission(ciphers, cipherIdsSet, deletingUserId);
            deletingCiphers = filteredCiphers.Select(c => (Cipher)c).ToList();
            await _cipherLeaseGate.EnsureCanMutateManyAsync(deletingUserId, deletingCiphers);
            await _cipherRepository.SoftDeleteAsync(deletingCiphers.Select(c => c.Id), deletingUserId);
        }

        await _securityTaskRepository.MarkAsCompleteByCipherIds(deletingCiphers.Select(c => c.Id));

        var events = deletingCiphers.Select(c =>
            new Tuple<Cipher, EventType, DateTime?>(c, EventType.Cipher_SoftDeleted, null));
        foreach (var eventsBatch in events.Chunk(100))
        {
            await _eventService.LogCipherEventsAsync(eventsBatch);
        }

        // push
        await _pushService.PushSyncCiphersAsync(deletingUserId);
    }

    public async Task RestoreAsync(CipherDetails cipherDetails, Guid restoringUserId, bool orgAdmin = false)
    {
        if (!orgAdmin && !await UserCanRestoreAsync(cipherDetails, restoringUserId))
        {
            throw new BadRequestException("You do not have permissions to delete this.");
        }

        await EnsureLeaseAllowsMutationAsync(restoringUserId, cipherDetails, orgAdmin);

        if (!cipherDetails.DeletedDate.HasValue)
        {
            // Already restored, we can safely ignore this
            return;
        }

        cipherDetails.DeletedDate = null;
        cipherDetails.RevisionDate = DateTime.UtcNow;

        await _cipherRepository.UpsertAsync(cipherDetails);
        await _eventService.LogCipherEventAsync(cipherDetails, EventType.Cipher_Restored);

        // push
        await _cipherSyncPushService.PushSyncCipherUpdateAsync(cipherDetails, Array.Empty<Guid>());
    }

    public async Task<ICollection<CipherOrganizationDetails>> RestoreManyAsync(IEnumerable<Guid> cipherIds, Guid restoringUserId, Guid? organizationId = null, bool orgAdmin = false)
    {
        if (cipherIds == null || !cipherIds.Any())
        {
            return new List<CipherOrganizationDetails>();
        }

        var cipherIdsSet = new HashSet<Guid>(cipherIds);
        List<CipherOrganizationDetails> restoringCiphers;
        DateTime? revisionDate; // TODO: Make this not nullable

        if (orgAdmin && organizationId.HasValue)
        {
            var ciphers = await _cipherRepository.GetManyOrganizationDetailsByOrganizationIdAsync(organizationId.Value);
            restoringCiphers = ciphers.Where(c => cipherIdsSet.Contains(c.Id)).ToList();
            await _cipherLeaseGate.EnsureCanMutateManyAsAdminAsync(restoringUserId, organizationId.Value, restoringCiphers);
            revisionDate = await _cipherRepository.RestoreByIdsOrganizationIdAsync(restoringCiphers.Select(c => c.Id), organizationId.Value);
        }
        else
        {
            var ciphers = await _cipherRepository.GetManyByUserIdAsync(restoringUserId);
            var filteredCiphers = await FilterCiphersByDeletePermission(ciphers, cipherIdsSet, restoringUserId);
            restoringCiphers = filteredCiphers.Select(c => (CipherOrganizationDetails)c).ToList();
            await _cipherLeaseGate.EnsureCanMutateManyAsync(restoringUserId, restoringCiphers);
            revisionDate = await _cipherRepository.RestoreAsync(restoringCiphers.Select(c => c.Id), restoringUserId);
        }

        var events = restoringCiphers.Select(c =>
        {
            c.RevisionDate = revisionDate.Value;
            c.DeletedDate = null;
            return new Tuple<Cipher, EventType, DateTime?>(c, EventType.Cipher_Restored, null);
        });
        foreach (var eventsBatch in events.Chunk(100))
        {
            await _eventService.LogCipherEventsAsync(eventsBatch);
        }

        // push
        await _pushService.PushSyncCiphersAsync(restoringUserId);

        return restoringCiphers;
    }

    public async Task ValidateBulkCollectionAssignmentAsync(IEnumerable<Guid> collectionIds, IEnumerable<Guid> cipherIds, Guid userId, bool removeCollections = false)
    {
        // A default ("My Items") collection is personal to its owner. Loaded once per request.
        var ownedDefaultCollectionIds = await GetOwnedDefaultCollectionIdsAsync(userId);

        var newCollectionIds = collectionIds.ToList();

        // The target collection set is identical for every cipher, so resolve it once instead of
        // re-querying it inside the per-cipher validation.
        var targetDefaultCollectionIds = (await _collectionRepository.GetManyByManyIdsAsync(newCollectionIds))
            .Where(c => c.Type == CollectionType.DefaultUserCollection)
            .Select(c => c.Id)
            .ToList();

        var targetContainsDefault = targetDefaultCollectionIds.Count > 0;

        // Adding or removing only touches the collections named in the request. Block either when it names
        // another member's default collection. This runs before the caller's authorization check, so it throws
        // the same NotFound that check does and reveals nothing about the collection.
        if (targetContainsDefault
            && targetDefaultCollectionIds.Any(id => !ownedDefaultCollectionIds.Contains(id)))
        {
            throw new NotFoundException();
        }

        foreach (var cipherId in cipherIds)
        {
            var cipher = await _cipherRepository.GetByIdAsync(cipherId);
            if (cipher == null)
            {
                throw new NotFoundException();
            }

            // Adding collections shares the cipher, which is not allowed for another member's personal cipher.
            if (!removeCollections && cipher.OrganizationId.HasValue)
            {
                var unsharedDefaultCollectionIds = await GetUnsharedDefaultCollectionIdsAsync(cipher);
                if (unsharedDefaultCollectionIds.Any(id => !ownedDefaultCollectionIds.Contains(id)))
                {
                    throw new NotFoundException();
                }
            }

            await ValidateChangeInCollectionsAsync(cipher, newCollectionIds, userId, targetContainsDefault);
        }
    }

    /// <summary>
    /// The lease gate's write decision; the "/admin" one when <paramref name="orgAdmin" /> is set.
    /// </summary>
    private Task EnsureLeaseAllowsMutationAsync(Guid userId, Cipher cipher, bool orgAdmin) =>
        orgAdmin
            ? _cipherLeaseGate.EnsureCanMutateAsAdminAsync(userId, cipher)
            : _cipherLeaseGate.EnsureCanMutateAsync(userId, cipher);

    private async Task<bool> UserCanEditAsync(Cipher cipher, Guid userId)
    {
        if (!cipher.OrganizationId.HasValue && cipher.UserId.HasValue && cipher.UserId.Value == userId)
        {
            return true;
        }

        return await _cipherRepository.GetCanEditByIdAsync(userId, cipher.Id);
    }

    private async Task<bool> UserCanDeleteAsync(CipherDetails cipher, Guid userId)
    {
        var user = await _userService.GetUserByIdAsync(userId);
        var organizationAbility = cipher.OrganizationId.HasValue ?
            await _organizationAbilityCacheService.GetOrganizationAbilityAsync(cipher.OrganizationId.Value) : null;

        return NormalCipherPermissions.CanDelete(user, cipher, organizationAbility);
    }

    private async Task<bool> UserCanRestoreAsync(CipherDetails cipher, Guid userId)
    {
        var user = await _userService.GetUserByIdAsync(userId);
        var organizationAbility = cipher.OrganizationId.HasValue ?
            await _organizationAbilityCacheService.GetOrganizationAbilityAsync(cipher.OrganizationId.Value) : null;

        return NormalCipherPermissions.CanRestore(user, cipher, organizationAbility);
    }

    private void ValidateCipherLastKnownRevisionDate(Cipher cipher, DateTime? lastKnownRevisionDate)
    {
        if (cipher.Id == default || !lastKnownRevisionDate.HasValue)
        {
            return;
        }

        if ((cipher.RevisionDate - lastKnownRevisionDate.Value).Duration() > TimeSpan.FromSeconds(1))
        {
            throw new BadRequestException(
                "The item cannot be saved because it is out of date. To edit this item, first sync your vault, or log out and back in."
            );
        }
    }

    private async Task<DeleteAttachmentResponseData?> DeleteAttachmentAsync(Cipher cipher, CipherAttachment.MetaData attachmentData, bool orgAdmin)
    {
        if (attachmentData == null || string.IsNullOrWhiteSpace(attachmentData.AttachmentId))
        {
            return null;
        }

        await _cipherRepository.DeleteAttachmentAsync(cipher.Id, attachmentData.AttachmentId);
        cipher.DeleteAttachment(attachmentData.AttachmentId);
        await _attachmentStorageService.DeleteAttachmentAsync(cipher.Id, attachmentData);
        await _eventService.LogCipherEventAsync(cipher, Bit.Core.Enums.EventType.Cipher_AttachmentDeleted);

        // Update the revision date when an attachment is deleted
        cipher.RevisionDate = DateTime.UtcNow;
        if (orgAdmin)
        {
            // Cipher_Update accepts only Cipher's own properties, and Dapper builds its parameters
            // from the runtime type, so clone to a plain Cipher rather than passing a descendant.
            await _cipherRepository.ReplaceAsync(cipher.Clone());
        }
        else
        {
            await _cipherRepository.ReplaceAsync((CipherDetails)cipher);
        }

        // push
        await _cipherSyncPushService.PushSyncCipherUpdateAsync(cipher, Array.Empty<Guid>());

        return new DeleteAttachmentResponseData(cipher);
    }

    public async Task ValidateCipherEditForAttachmentAsync(Cipher cipher, Guid savingUserId, bool orgAdmin,
        long requestLength)
    {
        if (!orgAdmin && !(await UserCanEditAsync(cipher, savingUserId)))
        {
            throw new BadRequestException("You do not have permissions to edit this.");
        }

        await EnsureLeaseAllowsMutationAsync(savingUserId, cipher, orgAdmin);

        if (requestLength < 1)
        {
            throw new BadRequestException("No data to attach.");
        }

        var storageBytesRemaining = await StorageBytesRemainingForCipherAsync(cipher);

        if (storageBytesRemaining < requestLength)
        {
            throw new BadRequestException("Not enough storage available.");
        }
    }

    private async Task<long> StorageBytesRemainingForCipherAsync(Cipher cipher)
    {
        var storageBytesRemaining = 0L;
        if (cipher.UserId.HasValue)
        {
            var user = await _userRepository.GetByIdAsync(cipher.UserId.Value);
            if (user == null)
            {
                throw new NotFoundException();
            }

            if (!(await _userService.CanAccessPremium(user)))
            {
                throw new BadRequestException("You must have premium status to use attachments.");
            }

            if (user.Premium)
            {
                storageBytesRemaining = user.StorageBytesRemaining();
            }
            else
            {
                // Users that get access to file storage/premium from their organization get storage
                // based on the current premium plan from the pricing service
                short provided;
                if (_globalSettings.SelfHosted)
                {
                    provided = Constants.SelfHostedMaxStorageGb;
                }
                else
                {
                    var premiumPlan = await _pricingClient.GetAvailablePremiumPlan();
                    provided = (short)premiumPlan.Storage.Provided;
                }
                storageBytesRemaining = user.StorageBytesRemaining(provided);
            }
        }
        else if (cipher.OrganizationId.HasValue)
        {
            var org = await _organizationRepository.GetByIdAsync(cipher.OrganizationId.Value);
            if (org == null)
            {
                throw new NotFoundException();
            }

            if (!org.MaxStorageGb.HasValue)
            {
                throw new BadRequestException("This organization cannot use attachments.");
            }

            storageBytesRemaining = org.StorageBytesRemaining();
        }

        return storageBytesRemaining;
    }

    private async Task<ICollection<Guid>?> GetCollectionIdsForPushAsync(Cipher cipher)
    {
        if (!cipher.OrganizationId.HasValue)
        {
            return null;
        }

        return await _collectionCipherRepository.GetCollectionIdsByCipherIdAsync(cipher.Id);
    }

    private async Task ValidateCipherCanBeShared(
        Cipher cipher,
        Guid sharingUserId,
        Guid organizationId,
        DateTime? lastKnownRevisionDate)
    {
        if (cipher.Id == default(Guid))
        {
            throw new BadRequestException("Cipher must already exist.");
        }

        if (cipher.OrganizationId.HasValue)
        {
            throw new BadRequestException("One or more ciphers already belong to an organization.");
        }

        if (!cipher.UserId.HasValue || cipher.UserId.Value != sharingUserId)
        {
            throw new BadRequestException("One or more ciphers do not belong to you.");
        }

        var attachments = cipher.GetAttachments();
        var hasAttachments = attachments?.Any() ?? false;
        var org = await _organizationRepository.GetByIdAsync(organizationId);

        if (org == null)
        {
            throw new BadRequestException("Could not find organization.");
        }

        if (!await IgnoreStorageLimitsOnMigrationAsync(sharingUserId, org))
        {
            if (hasAttachments && !org.MaxStorageGb.HasValue)
            {
                throw new BadRequestException("This organization cannot use attachments.");
            }

            var storageAdjustment = attachments?.Sum(a => a.Value.Size) ?? 0;
            if (org.StorageBytesRemaining() < storageAdjustment)
            {
                throw new BadRequestException("Not enough storage available for this organization.");
            }
        }

        ValidateCipherLastKnownRevisionDate(cipher, lastKnownRevisionDate);
    }

    /// <summary>
    /// Checks if the storage limit for the org should be ignored due to the Organization Data Ownership Policy
    /// </summary>
    private async Task<bool> IgnoreStorageLimitsOnMigrationAsync(Guid userId, Organization organization)
    {
        if (!organization.UsePolicies)
        {
            return false;
        }

        var requirement = await _policyRequirementQuery.GetAsync<OrganizationDataOwnershipPolicyRequirement>(userId);

        return requirement.IgnoreStorageLimitsOnMigration(organization.Id);
    }

    private async Task<HashSet<Guid>> GetOwnedDefaultCollectionIdsAsync(Guid userId)
    {
        return (await _collectionRepository.GetManyByUserIdAsync(userId))
            .Where(c => c.Type == CollectionType.DefaultUserCollection)
            .Select(c => c.Id)
            .ToHashSet();
    }

    // Throws if any of the collections is another member's default ("My Items") collection in the organization.
    // The message is the generic permission error so the response reveals nothing about the collection.
    private async Task EnsureNoForeignDefaultCollectionsAsync(Guid organizationId, IEnumerable<Guid> collectionIds, Guid userId)
    {
        var defaultCollectionIds = (await _collectionRepository.GetManyByManyIdsAsync(collectionIds))
            .Where(c => c.OrganizationId == organizationId && c.Type == CollectionType.DefaultUserCollection)
            .Select(c => c.Id)
            .ToList();

        if (defaultCollectionIds.Count == 0)
        {
            return;
        }

        var ownedDefaultCollectionIds = await GetOwnedDefaultCollectionIdsAsync(userId);
        if (defaultCollectionIds.Any(id => !ownedDefaultCollectionIds.Contains(id)))
        {
            throw new BadRequestException("You do not have permissions to edit this.");
        }
    }

    // A cipher that lives only in default ("My Items") collections is personal to their owners. Returns those
    // default collection ids, or an empty list once the cipher is also in a shared collection (it is then
    // already shared and may be assigned to other collections).
    private async Task<List<Guid>> GetUnsharedDefaultCollectionIdsAsync(Cipher cipher)
    {
        var cipherCollections = await _collectionRepository.GetManyByManyIdsAsync(
            await _collectionCipherRepository.GetCollectionIdsByCipherIdAsync(cipher.Id));

        if (cipherCollections.Any(c => c.Type != CollectionType.DefaultUserCollection))
        {
            return [];
        }

        return cipherCollections
            .Where(c => c.Type == CollectionType.DefaultUserCollection)
            .Select(c => c.Id)
            .ToList();
    }

    // Validates collection changes for a cipher:
    //  - A cipher cannot be added to a default collection when it is only currently in shared collections.
    // <paramref name="newCollectionsContainDefault"/> lets a bulk caller resolve whether the (shared) target
    // set contains a default collection once, instead of re-querying it for every cipher.
    private async Task ValidateChangeInCollectionsAsync(Cipher updatedCipher, IEnumerable<Guid>? newCollectionIds, Guid userId, bool? newCollectionsContainDefault = null)
    {
        if (updatedCipher.Id == Guid.Empty || !updatedCipher.OrganizationId.HasValue)
        {
            return;
        }

        if (newCollectionIds == null)
        {
            return;
        }

        var currentCollectionsForCipher = await _collectionCipherRepository.GetManyByUserIdCipherIdAsync(userId, updatedCipher.Id);

        if (!currentCollectionsForCipher.Any())
        {
            // When a cipher is not currently in any collections it can be assigned to any type of collection
            return;
        }

        var currentCollections = await _collectionRepository.GetManyByManyIdsAsync(currentCollectionsForCipher.Select(c => c.CollectionId));

        var currentCollectionsContainDefault = currentCollections.Any(c => c.Type == CollectionType.DefaultUserCollection);

        // When the current cipher already contains the default collection, no check is needed for if they added or removed
        // a default collection, because it is already there.
        if (currentCollectionsContainDefault)
        {
            return;
        }

        newCollectionsContainDefault ??= (await _collectionRepository.GetManyByManyIdsAsync(newCollectionIds))
            .Any(c => c.Type == CollectionType.DefaultUserCollection);

        if (newCollectionsContainDefault.Value)
        {
            // User is trying to add the default collection when the cipher is only in shared collections
            throw new BadRequestException("The cipher(s) cannot be assigned to a default collection when only assigned to non-default collections.");
        }
    }

    private string SerializeCipherData(CipherData data)
    {
        return data switch
        {
            CipherLoginData loginData => JsonSerializer.Serialize(loginData),
            CipherIdentityData identityData => JsonSerializer.Serialize(identityData),
            CipherCardData cardData => JsonSerializer.Serialize(cardData),
            CipherSecureNoteData noteData => JsonSerializer.Serialize(noteData),
            CipherSSHKeyData sshKeyData => JsonSerializer.Serialize(sshKeyData),
            CipherBankAccountData bankAccountData => JsonSerializer.Serialize(bankAccountData),
            CipherDriversLicenseData driversLicenseData => JsonSerializer.Serialize(driversLicenseData),
            CipherPassportData passportData => JsonSerializer.Serialize(passportData),
            _ => throw new ArgumentException("Unsupported cipher data type.", nameof(data))
        };
    }

    private CipherData DeserializeCipherData(Cipher cipher)
    {
        return cipher.Type switch
        {
            CipherType.Login => JsonSerializer.Deserialize<CipherLoginData>(cipher.Data)!,
            CipherType.Identity => JsonSerializer.Deserialize<CipherIdentityData>(cipher.Data)!,
            CipherType.Card => JsonSerializer.Deserialize<CipherCardData>(cipher.Data)!,
            CipherType.SecureNote => JsonSerializer.Deserialize<CipherSecureNoteData>(cipher.Data)!,
            CipherType.SSHKey => JsonSerializer.Deserialize<CipherSSHKeyData>(cipher.Data)!,
            CipherType.BankAccount => JsonSerializer.Deserialize<CipherBankAccountData>(cipher.Data)!,
            CipherType.DriversLicense => JsonSerializer.Deserialize<CipherDriversLicenseData>(cipher.Data)!,
            CipherType.Passport => JsonSerializer.Deserialize<CipherPassportData>(cipher.Data)!,
            _ => throw new ArgumentException("Unsupported cipher type.", nameof(cipher))
        };
    }

    // This method is used to filter ciphers based on the user's permissions to delete them.
    private async Task<List<T>> FilterCiphersByDeletePermission<T>(
        IEnumerable<T> ciphers,
        HashSet<Guid> cipherIdsSet,
        Guid userId) where T : CipherDetails
    {
        var user = await _userService.GetUserByIdAsync(userId);

        var groupedCiphers = ciphers
            .Where(c => cipherIdsSet.Contains(c.Id))
            .GroupBy(c => c.OrganizationId)
            .ToList();

        var organizationAbilities = await GetOrganizationAbilitiesAsync(groupedCiphers);

        var filteredCiphers = groupedCiphers
            .SelectMany(group =>
            {
                var organizationAbility = group.Key.HasValue &&
                    organizationAbilities.TryGetValue(group.Key.Value, out var ability) ?
                    ability : null;

                return group.Where(c => NormalCipherPermissions.CanDelete(user, c, organizationAbility));
            })
            .ToList();

        return filteredCiphers;
    }

    private async Task<IDictionary<Guid, OrganizationAbility>> GetOrganizationAbilitiesAsync<T>(IEnumerable<IGrouping<Guid?, T>> groupedCiphers) where T : CipherDetails
    {
        var organizationIds = groupedCiphers
            .Select(group => group.Key)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .ToList();

        var organizationAbilities = await _organizationAbilityCacheService.GetOrganizationAbilitiesAsync(organizationIds);
        return organizationAbilities;
    }
}
