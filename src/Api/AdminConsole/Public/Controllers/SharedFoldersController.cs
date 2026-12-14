using System.Net;
using Bit.Api.AdminConsole.Public.Models.Request;
using Bit.Api.AdminConsole.Public.Models.Response;
using Bit.Api.Models.Public.Response;
using Bit.Core.AdminConsole.OrganizationFeatures.Collections.Interfaces;
using Bit.Core.Context;
using Bit.Core.Repositories;
using Microsoft.AspNetCore.Mvc;

namespace Bit.Api.AdminConsole.Public.Controllers;

[Route("public/shared-folders")]
[Tags("Shared Folders")]
public class SharedFoldersController(
    ICollectionRepository collectionRepository,
    IUpdateCollectionCommand updateCollectionCommand,
    ICurrentContext currentContext)
    : BaseSharedFoldersController(collectionRepository, updateCollectionCommand, currentContext)
{
    /// <summary>
    /// Retrieve a shared folder.
    /// </summary>
    /// <remarks>
    /// Retrieves the details of an existing shared folder. You need only supply the unique shared folder identifier
    /// that was returned upon shared folder creation.
    /// </remarks>
    /// <param name="id">The identifier of the shared folder to be retrieved.</param>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(SharedFolderResponseModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    public Task<IActionResult> Get(Guid id) =>
        GetSharedFolderAsync(id, (collection, groups) => new SharedFolderResponseModel(collection, groups));

    /// <summary>
    /// List all shared folders.
    /// </summary>
    /// <remarks>
    /// Returns a list of your organization's shared folders.
    /// Shared folder objects listed in this call do not include information about their associated groups.
    /// </remarks>
    [HttpGet]
    [ProducesResponseType(typeof(ListResponseModel<SharedFolderResponseModel>), (int)HttpStatusCode.OK)]
    public Task<IActionResult> List() =>
        ListSharedFoldersAsync((collection, groups) => new SharedFolderResponseModel(collection, groups));

    /// <summary>
    /// Update a shared folder.
    /// </summary>
    /// <remarks>
    /// Updates the specified shared folder object. If a property is not provided,
    /// the value of the existing property will be reset.
    /// </remarks>
    /// <param name="id">The identifier of the shared folder to be updated.</param>
    /// <param name="model">The request model.</param>
    [HttpPut("{id}")]
    [ProducesResponseType(typeof(SharedFolderResponseModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    public Task<IActionResult> Put(Guid id, [FromBody] SharedFolderUpdateRequestModel model) =>
        UpdateSharedFolderAsync(id, model.ExternalId,
            model.Groups?.Select(g => g.ToCollectionAccessSelection()).ToList(),
            (collection, groups) => new SharedFolderResponseModel(collection, groups));

    /// <summary>
    /// Delete a shared folder.
    /// </summary>
    /// <remarks>
    /// Permanently deletes a shared folder. This cannot be undone.
    /// </remarks>
    /// <param name="id">The identifier of the shared folder to be deleted.</param>
    [HttpDelete("{id}")]
    [ProducesResponseType((int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    public Task<IActionResult> Delete(Guid id) =>
        DeleteSharedFolderAsync(id, "You cannot delete a My Items shared folder.");
}
