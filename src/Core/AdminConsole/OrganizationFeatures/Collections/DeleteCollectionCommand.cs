using Bit.Core.AdminConsole.OrganizationFeatures.Collections.Interfaces;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Tools.SendFeatures.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Collections;

public class DeleteCollectionCommand : IDeleteCollectionCommand
{
    private readonly ICollectionRepository _collectionRepository;
    private readonly IEventService _eventService;
    private readonly ICollectionCipherRepository _collectionCipherRepository;
    private readonly IItemSendAccessReconciler _itemSendAccessReconciler;
    private readonly ILogger<DeleteCollectionCommand> _logger;

    public DeleteCollectionCommand(
        ICollectionRepository collectionRepository,
        IEventService eventService,
        ICollectionCipherRepository collectionCipherRepository,
        IItemSendAccessReconciler itemSendAccessReconciler,
        ILogger<DeleteCollectionCommand> logger)
    {
        _collectionRepository = collectionRepository;
        _eventService = eventService;
        _collectionCipherRepository = collectionCipherRepository;
        _itemSendAccessReconciler = itemSendAccessReconciler;
        _logger = logger;
    }

    public async Task DeleteAsync(Collection collection)
    {
        if (collection.Type == CollectionType.DefaultUserCollection)
        {
            throw new BadRequestException("You cannot delete a collection with the type as DefaultUserCollection.");
        }

        var previousUserIds = await _collectionCipherRepository.GetUserIdsByCollectionIdsAsync(new[] { collection.Id });
        await _collectionRepository.DeleteAsync(collection);
        await _itemSendAccessReconciler.ReconcileForUsersAsync(previousUserIds);

        try
        {
            await _eventService.LogCollectionEventAsync(collection, EventType.Collection_Deleted, DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to log collection deletion event for collection {CollectionId}", collection.Id);
        }
    }

    public async Task DeleteManyAsync(IEnumerable<Guid> collectionIds)
    {
        var ids = collectionIds as Guid[] ?? collectionIds.ToArray();
        var collectionsToDelete = await _collectionRepository.GetManyByManyIdsAsync(ids);
        await this.DeleteManyAsync(collectionsToDelete);
    }

    public async Task DeleteManyAsync(IEnumerable<Collection> collections)
    {
        if (collections.Any(c => c.Type == CollectionType.DefaultUserCollection))
        {
            throw new BadRequestException("You cannot delete collections with the type as DefaultUserCollection.");
        }

        var deletedCollectionIds = collections.Select(c => c.Id).ToArray();
        var previousUserIds = await _collectionCipherRepository.GetUserIdsByCollectionIdsAsync(deletedCollectionIds);
        await _collectionRepository.DeleteManyAsync(deletedCollectionIds);
        await _itemSendAccessReconciler.ReconcileForUsersAsync(previousUserIds);

        try
        {
            await _eventService.LogCollectionEventsAsync(collections.Select(c => (c, EventType.Collection_Deleted, (DateTime?)DateTime.UtcNow)));
        }
        catch (Exception ex)
        {
            var collectionIds = string.Join(", ", collections.Select(c => c.Id));
            _logger.LogError(ex, "Failed to log collection deletion events for collections: {CollectionIds}", collectionIds);
        }
    }
}
