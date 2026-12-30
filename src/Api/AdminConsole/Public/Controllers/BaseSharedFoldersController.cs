using Bit.Api.Models.Public.Response;
using Bit.Core.AdminConsole.OrganizationFeatures.Collections.Interfaces;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bit.Api.AdminConsole.Public.Controllers;

/// <summary>
/// Implements the public shared folder endpoints once, so <see cref="SharedFoldersController"/> and the deprecated
/// <see cref="CollectionsController"/> cannot drift apart. Subclasses only add routes, documentation, and the
/// mapping to their own request/response models.
/// </summary>
[Authorize("Organization")]
public abstract class BaseSharedFoldersController(
    ICollectionRepository collectionRepository,
    IUpdateCollectionCommand updateCollectionCommand,
    ICurrentContext currentContext) : Controller
{
    protected async Task<IActionResult> GetSharedFolderAsync<TResponse>(Guid id,
        Func<Collection, IEnumerable<CollectionAccessSelection>?, TResponse> toResponse)
    {
        var (collection, access) = await collectionRepository.GetByIdWithAccessAsync(id);
        if (collection == null || collection.OrganizationId != currentContext.OrganizationId ||
            collection.Type == CollectionType.DefaultUserCollection)
        {
            return new NotFoundResult();
        }
        return new JsonResult(toResponse(collection, access.Groups));
    }

    protected async Task<IActionResult> ListSharedFoldersAsync<TResponse>(
        Func<Collection, IEnumerable<CollectionAccessSelection>?, TResponse> toResponse)
        where TResponse : IResponseModel
    {
        var collections = await collectionRepository.GetManyByOrganizationIdWithAccessAsync(currentContext.OrganizationId!.Value);

        var responses = collections
            .Where(c => c.Item1.Type != CollectionType.DefaultUserCollection)
            .Select(c => toResponse(c.Item1, c.Item2.Groups));

        return new JsonResult(new ListResponseModel<TResponse>(responses));
    }

    protected async Task<IActionResult> UpdateSharedFolderAsync<TResponse>(Guid id, string? externalId,
        List<CollectionAccessSelection>? groups,
        Func<Collection, IEnumerable<CollectionAccessSelection>?, TResponse> toResponse)
    {
        var collection = await collectionRepository.GetByIdAsync(id);
        if (collection == null || collection.OrganizationId != currentContext.OrganizationId)
        {
            return new NotFoundResult();
        }
        collection.ExternalId = externalId;
        await updateCollectionCommand.UpdateAsync(collection, groups, null);
        return new JsonResult(toResponse(collection, groups));
    }

    protected async Task<IActionResult> DeleteSharedFolderAsync(Guid id, string defaultUserCollectionError)
    {
        var collection = await collectionRepository.GetByIdAsync(id);
        if (collection == null || collection.OrganizationId != currentContext.OrganizationId)
        {
            return new NotFoundResult();
        }

        if (collection.Type == CollectionType.DefaultUserCollection)
        {
            return new BadRequestObjectResult(new ErrorResponseModel(defaultUserCollectionError));
        }

        await collectionRepository.DeleteAsync(collection);
        return new OkResult();
    }
}
