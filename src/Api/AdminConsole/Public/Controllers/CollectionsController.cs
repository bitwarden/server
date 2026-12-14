using System.Net;
using Bit.Api.AdminConsole.Public.Models.Request;
using Bit.Api.AdminConsole.Public.Models.Response;
using Bit.Api.Models.Public.Response;
using Bit.Core.AdminConsole.OrganizationFeatures.Collections.Interfaces;
using Bit.Core.Context;
using Bit.Core.Repositories;
using Microsoft.AspNetCore.Mvc;

namespace Bit.Api.AdminConsole.Public.Controllers;

/// <summary>
/// **Deprecated:** collections are now called shared folders. These endpoints remain available for backwards
/// compatibility; use the equivalent Shared Folders endpoints instead.
/// </summary>
[Route("public/collections")]
[Obsolete("Superseded by SharedFoldersController (/public/shared-folders).")]
public class CollectionsController(
    ICollectionRepository collectionRepository,
    IUpdateCollectionCommand updateCollectionCommand,
    ICurrentContext currentContext)
    : BaseSharedFoldersController(collectionRepository, updateCollectionCommand, currentContext)
{
    /// <summary>
    /// Retrieve a collection.
    /// </summary>
    /// <remarks>
    /// Retrieves the details of an existing collection. You need only supply the unique collection identifier
    /// that was returned upon collection creation.
    ///
    /// **Deprecated:** collections are now called shared folders. Use `GET /public/shared-folders/{id}` instead.
    /// </remarks>
    /// <param name="id">The identifier of the collection to be retrieved.</param>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(CollectionResponseModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    public Task<IActionResult> Get(Guid id) =>
        GetSharedFolderAsync(id, (collection, groups) => new CollectionResponseModel(collection, groups));

    /// <summary>
    /// List all collections.
    /// </summary>
    /// <remarks>
    /// Returns a list of your organization's collections.
    /// Collection objects listed in this call do not include information about their associated groups.
    ///
    /// **Deprecated:** collections are now called shared folders. Use `GET /public/shared-folders` instead.
    /// </remarks>
    [HttpGet]
    [ProducesResponseType(typeof(ListResponseModel<CollectionResponseModel>), (int)HttpStatusCode.OK)]
    public Task<IActionResult> List() =>
        ListSharedFoldersAsync((collection, groups) => new CollectionResponseModel(collection, groups));

    /// <summary>
    /// Update a collection.
    /// </summary>
    /// <remarks>
    /// Updates the specified collection object. If a property is not provided,
    /// the value of the existing property will be reset.
    ///
    /// **Deprecated:** collections are now called shared folders. Use `PUT /public/shared-folders/{id}` instead.
    /// </remarks>
    /// <param name="id">The identifier of the collection to be updated.</param>
    /// <param name="model">The request model.</param>
    [HttpPut("{id}")]
    [ProducesResponseType(typeof(CollectionResponseModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    public Task<IActionResult> Put(Guid id, [FromBody] CollectionUpdateRequestModel model) =>
        UpdateSharedFolderAsync(id, model.ExternalId,
            model.Groups?.Select(g => g.ToCollectionAccessSelection()).ToList(),
            (collection, groups) => new CollectionResponseModel(collection, groups));

    /// <summary>
    /// Delete a collection.
    /// </summary>
    /// <remarks>
    /// Permanently deletes a collection. This cannot be undone.
    ///
    /// **Deprecated:** collections are now called shared folders. Use `DELETE /public/shared-folders/{id}` instead.
    /// </remarks>
    /// <param name="id">The identifier of the collection to be deleted.</param>
    [HttpDelete("{id}")]
    [ProducesResponseType((int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    public Task<IActionResult> Delete(Guid id) =>
        DeleteSharedFolderAsync(id, "You cannot delete a collection with the type as DefaultUserCollection.");
}
