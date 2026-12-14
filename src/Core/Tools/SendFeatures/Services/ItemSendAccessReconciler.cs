using Bit.Core.Repositories;
using Bit.Core.Tools.Entities;
using Bit.Core.Tools.Enums;
using Bit.Core.Tools.Models.Data;
using Bit.Core.Tools.Repositories;
using Bit.Core.Tools.SendFeatures.Commands.Interfaces;
using Bit.Core.Tools.SendFeatures.Services.Interfaces;
using Bit.Core.Tools.Services;
using Bit.Core.Vault.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bit.Core.Tools.SendFeatures.Services;

public class ItemSendAccessReconciler : IItemSendAccessReconciler
{
    private readonly ISendRepository _sendRepository;
    private readonly ICipherRepository _cipherRepository;
    private readonly ICollectionCipherRepository _collectionCipherRepository;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<ItemSendAccessReconciler> _logger;

    public ItemSendAccessReconciler(
        ISendRepository sendRepository,
        ICipherRepository cipherRepository,
        ICollectionCipherRepository collectionCipherRepository,
        IOrganizationUserRepository organizationUserRepository,
        IServiceScopeFactory serviceScopeFactory,
        ILogger<ItemSendAccessReconciler> logger)
    {
        _sendRepository = sendRepository;
        _cipherRepository = cipherRepository;
        _collectionCipherRepository = collectionCipherRepository;
        _organizationUserRepository = organizationUserRepository;
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
    }

    public async Task ReconcileForUsersAsync(IEnumerable<Guid> userIds)
    {
        using var scope = _serviceScopeFactory.CreateScope();
        var sendCommand = scope.ServiceProvider.GetRequiredService<INonAnonymousSendCommand>();

        var sends = await _sendRepository.GetManyItemSendsByUserIdsAsync(userIds.Distinct());
        foreach (var send in sends)
        {
            try
            {
                if (await OwnerLostCipherAccessAsync(send))
                {
                    await sendCommand.DeleteSendAsync(send);
                }
            }
            catch (Exception e)
            {
                // Includes "already deleted" on the EF providers (DbUpdateConcurrencyException).
                _logger.LogWarning(e, "Failed to reconcile item Send {SendId}; the next sweep retries it.", send.Id);
            }
        }
    }

    public async Task ReconcileForOrganizationUsersAsync(IEnumerable<Guid> organizationUserIds)
    {
        var organizationUsers = await _organizationUserRepository.GetManyAsync(organizationUserIds);
        await ReconcileForUsersAsync(organizationUsers.Where(ou => ou.UserId.HasValue).Select(ou => ou.UserId!.Value));
    }

    public async Task<int> ReconcileAllAsync(int batchSize = 500)
    {
        using var scope = _serviceScopeFactory.CreateScope();
        var sendCommand = scope.ServiceProvider.GetRequiredService<INonAnonymousSendCommand>();

        var deleted = 0;
        Guid? afterId = null;
        while (true)
        {
            var batch = await _sendRepository.GetManyItemSendsPageAsync(afterId, batchSize);
            foreach (var send in batch)
            {
                try
                {
                    if (await OwnerLostCipherAccessAsync(send))
                    {
                        await sendCommand.DeleteSendAsync(send);
                        deleted++;
                    }
                }
                catch (Exception e)
                {
                    // Includes "already deleted" on the EF providers (DbUpdateConcurrencyException).
                    _logger.LogWarning(e, "Failed to reconcile item Send {SendId}; the next sweep retries it.", send.Id);
                }
            }

            if (batch.Count < batchSize)
            {
                break;
            }

            // The repository returns the batch in ascending Id order, so the last element is the cursor.
            afterId = batch.Last().Id;
        }

        _logger.LogInformation("Deleted {DeletedCount} item Sends whose owners lost cipher access.", deleted);
        return deleted;
    }

    public Task<ICollection<Guid>> GetUserIdsWithCollectionAccessAsync(IEnumerable<Guid> collectionIds) =>
        _collectionCipherRepository.GetUserIdsByCollectionIdsAsync(collectionIds);

    public async Task<ICollection<Guid>> GetUserIdsWithCipherAccessAsync(IEnumerable<Guid> cipherIds)
    {
        var collectionLinks = await _collectionCipherRepository.GetManyByCipherIdsAsync(cipherIds);
        var collectionIds = collectionLinks.Select(cc => cc.CollectionId).Distinct().ToArray();
        if (collectionIds.Length == 0)
        {
            return [];
        }

        return await _collectionCipherRepository.GetUserIdsByCollectionIdsAsync(collectionIds);
    }

    public async Task<ICollection<Guid>> GetUserIdsInOrganizationAsync(Guid organizationId)
    {
        var organizationUsers = await _organizationUserRepository.GetManyByOrganizationAsync(organizationId, type: null);
        return [.. organizationUsers.Where(ou => ou.UserId.HasValue).Select(ou => ou.UserId!.Value)];
    }

    /// <summary>
    /// Returns <see langword="true"/> when an item-type Send's owner can no longer share the cipher it references.
    /// The cipher is read from the Send's <c>Data</c>, not the <c>CipherId</c> column, so this works before that column is populated.
    /// Sends that are not item-type, have no owner, or have no readable item id are not evaluated and return <see langword="false"/>.
    /// </summary>
    private async Task<bool> OwnerLostCipherAccessAsync(Send send)
    {
        if (send.Type != SendType.Item || send.UserId is not { } userId)
        {
            return false;
        }

        var cipherId = SendItemData.TryGetItemId(send.Data);
        if (!cipherId.HasValue)
        {
            return false;
        }

        return !await OwnerCanShareCipherAsync(userId, cipherId.Value);
    }

    /// <summary>
    /// The owner must still be able to share the cipher, as checked by <see cref="SendValidationService.CanShareItem"/>.
    /// </summary>
    private async Task<bool> OwnerCanShareCipherAsync(Guid userId, Guid cipherId)
    {
        var cipher = await _cipherRepository.GetByIdAsync(cipherId, userId);
        return cipher != null && SendValidationService.HasShareItemAccess(cipher, userId);
    }
}
