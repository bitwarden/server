using Bit.Api.AdminConsole.Public.Controllers;
using Bit.Api.AdminConsole.Public.Models.Request;
using Bit.Api.AdminConsole.Public.Models.Response;
using Bit.Api.Models.Public.Response;
using Bit.Core.AdminConsole.OrganizationFeatures.Collections.Interfaces;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.AdminConsole.Public.Controllers;

[ControllerCustomize(typeof(SharedFoldersController))]
[SutProviderCustomize]
public class SharedFoldersControllerTests
{
    [Theory]
    [BitAutoData]
    public async Task Get_Success(Guid organizationId, Collection collection, CollectionAccessDetails access,
        SutProvider<SharedFoldersController> sutProvider)
    {
        collection.OrganizationId = organizationId;
        collection.Type = CollectionType.SharedCollection;
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetByIdWithAccessAsync(collection.Id)
            .Returns(new Tuple<Collection?, CollectionAccessDetails>(collection, access));

        var result = await sutProvider.Sut.Get(collection.Id);

        var response = Assert.IsType<SharedFolderResponseModel>(Assert.IsType<JsonResult>(result).Value);
        Assert.Equal("sharedFolder", response.Object);
        Assert.Equal(collection.Id, response.Id);
        Assert.Equal(collection.ExternalId, response.ExternalId);
        Assert.Equal(access.Groups.Select(g => g.Id), response.Groups!.Select(g => g.Id!.Value));
    }

    [Theory]
    [BitAutoData]
    public async Task Get_SharedFolderDoesNotExist_ReturnsNotFound(Guid organizationId, Guid id, CollectionAccessDetails access,
        SutProvider<SharedFoldersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetByIdWithAccessAsync(id)
            .Returns(new Tuple<Collection?, CollectionAccessDetails>(null, access));

        var result = await sutProvider.Sut.Get(id);

        Assert.IsType<NotFoundResult>(result);
    }

    [Theory]
    [BitAutoData]
    public async Task Get_SharedFolderBelongsToAnotherOrganization_ReturnsNotFound(Guid organizationId, Collection collection,
        CollectionAccessDetails access, SutProvider<SharedFoldersController> sutProvider)
    {
        collection.Type = CollectionType.SharedCollection;
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetByIdWithAccessAsync(collection.Id)
            .Returns(new Tuple<Collection?, CollectionAccessDetails>(collection, access));

        var result = await sutProvider.Sut.Get(collection.Id);

        Assert.IsType<NotFoundResult>(result);
    }

    [Theory]
    [BitAutoData]
    public async Task Get_DefaultUserCollection_ReturnsNotFound(Guid organizationId, Collection collection,
        CollectionAccessDetails access, SutProvider<SharedFoldersController> sutProvider)
    {
        collection.OrganizationId = organizationId;
        collection.Type = CollectionType.DefaultUserCollection;
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetByIdWithAccessAsync(collection.Id)
            .Returns(new Tuple<Collection?, CollectionAccessDetails>(collection, access));

        var result = await sutProvider.Sut.Get(collection.Id);

        Assert.IsType<NotFoundResult>(result);
    }

    [Theory]
    [BitAutoData]
    public async Task List_ExcludesDefaultUserCollections(Guid organizationId, Collection sharedCollection,
        Collection defaultUserCollection, CollectionAccessDetails access, SutProvider<SharedFoldersController> sutProvider)
    {
        sharedCollection.Type = CollectionType.SharedCollection;
        defaultUserCollection.Type = CollectionType.DefaultUserCollection;
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetManyByOrganizationIdWithAccessAsync(organizationId)
            .Returns(new List<Tuple<Collection, CollectionAccessDetails>>
            {
                new(sharedCollection, access),
                new(defaultUserCollection, access),
            });

        var result = await sutProvider.Sut.List();

        var response = Assert.IsType<ListResponseModel<SharedFolderResponseModel>>(Assert.IsType<JsonResult>(result).Value);
        var sharedFolder = Assert.Single(response.Data);
        Assert.Equal(sharedCollection.Id, sharedFolder.Id);
    }

    [Theory]
    [BitAutoData]
    public async Task Put_Success(Guid organizationId, Collection collection, SharedFolderUpdateRequestModel model,
        SutProvider<SharedFoldersController> sutProvider)
    {
        collection.OrganizationId = organizationId;
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetByIdAsync(collection.Id).Returns(collection);

        var result = await sutProvider.Sut.Put(collection.Id, model);

        await sutProvider.GetDependency<IUpdateCollectionCommand>().Received(1).UpdateAsync(
            Arg.Is<Collection>(c => c.Id == collection.Id && c.ExternalId == model.ExternalId),
            Arg.Is<IEnumerable<CollectionAccessSelection>>(groups =>
                groups.Select(g => g.Id).SequenceEqual(model.Groups!.Select(g => g.Id!.Value))),
            null);
        var response = Assert.IsType<SharedFolderResponseModel>(Assert.IsType<JsonResult>(result).Value);
        Assert.Equal(collection.Id, response.Id);
        Assert.Equal(model.ExternalId, response.ExternalId);
    }

    [Theory]
    [BitAutoData]
    public async Task Put_SharedFolderDoesNotExist_ReturnsNotFound(Guid organizationId, Guid id,
        SharedFolderUpdateRequestModel model, SutProvider<SharedFoldersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetByIdAsync(id).Returns((Collection?)null);

        var result = await sutProvider.Sut.Put(id, model);

        Assert.IsType<NotFoundResult>(result);
        await sutProvider.GetDependency<IUpdateCollectionCommand>().DidNotReceiveWithAnyArgs()
            .UpdateAsync(default!, default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task Put_SharedFolderBelongsToAnotherOrganization_ReturnsNotFound(Guid organizationId, Collection collection,
        SharedFolderUpdateRequestModel model, SutProvider<SharedFoldersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetByIdAsync(collection.Id).Returns(collection);

        var result = await sutProvider.Sut.Put(collection.Id, model);

        Assert.IsType<NotFoundResult>(result);
        await sutProvider.GetDependency<IUpdateCollectionCommand>().DidNotReceiveWithAnyArgs()
            .UpdateAsync(default!, default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task Delete_Success(Guid organizationId, Collection collection,
        SutProvider<SharedFoldersController> sutProvider)
    {
        collection.OrganizationId = organizationId;
        collection.Type = CollectionType.SharedCollection;
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetByIdAsync(collection.Id).Returns(collection);

        var result = await sutProvider.Sut.Delete(collection.Id);

        Assert.IsType<OkResult>(result);
        await sutProvider.GetDependency<ICollectionRepository>().Received(1).DeleteAsync(collection);
    }

    [Theory]
    [BitAutoData]
    public async Task Delete_SharedFolderBelongsToAnotherOrganization_ReturnsNotFound(Guid organizationId, Collection collection,
        SutProvider<SharedFoldersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetByIdAsync(collection.Id).Returns(collection);

        var result = await sutProvider.Sut.Delete(collection.Id);

        Assert.IsType<NotFoundResult>(result);
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().DeleteAsync(default!);
    }

    [Theory]
    [BitAutoData]
    public async Task Delete_DefaultUserCollection_ReturnsBadRequest(Guid organizationId, Collection collection,
        SutProvider<SharedFoldersController> sutProvider)
    {
        collection.OrganizationId = organizationId;
        collection.Type = CollectionType.DefaultUserCollection;
        sutProvider.GetDependency<ICurrentContext>().OrganizationId.Returns(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetByIdAsync(collection.Id).Returns(collection);

        var result = await sutProvider.Sut.Delete(collection.Id);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        var error = Assert.IsType<ErrorResponseModel>(badRequest.Value);
        Assert.Equal("You cannot delete a My Items shared folder.", error.Message);
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().DeleteAsync(default!);
    }
}
