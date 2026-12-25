using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Bit.Api.Auth.Models.Request.Accounts;
using Bit.Api.Test.Vault.AutoFixture;
using Bit.Api.Utilities;
using Bit.Api.Vault.Controllers;
using Bit.Api.Vault.Models;
using Bit.Api.Vault.Models.Request;
using Bit.Api.Vault.Models.Response;
using Bit.Core;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.AdminConsole.OrganizationFeatures.Shared.Authorization;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data;
using Bit.Core.Models.Data.Organizations;
using Bit.Core.Pam.Services;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Vault.Authorization;
using Bit.Core.Vault.Authorization.Ciphers;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Queries;
using Bit.Core.Vault.Repositories;
using Bit.Core.Vault.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NSubstitute.ReturnsExtensions;
using Xunit;
using CipherType = Bit.Core.Vault.Enums.CipherType;

namespace Bit.Api.Test.Controllers;

[ControllerCustomize(typeof(CiphersController))]
[SutProviderCustomize]
// Bypasses PAM credential leasing so these leasing-agnostic tests keep asserting full-data responses;
// the leasing tests re-stub the gate after building the SUT.
[CipherLeaseGateBypassCustomize]
public class CiphersControllerTests
{
    [Theory, BitAutoData]
    public async Task PutPartialShouldReturnCipherWithGivenFolderAndFavoriteValues(User user, Guid folderId, SutProvider<CiphersController> sutProvider)
    {
        var isFavorite = true;
        var cipherId = Guid.NewGuid();

        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        var cipherDetails = new CipherDetails
        {
            UserId = user.Id,
            Favorite = isFavorite,
            FolderId = folderId,
            Type = Core.Vault.Enums.CipherType.SecureNote,
            Data = "{}"
        };

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, user.Id)
            .Returns(Task.FromResult(cipherDetails));

        var result = await sutProvider.Sut.PutPartial(cipherId, new CipherPartialRequestModel { Favorite = isFavorite, FolderId = folderId.ToString() });

        Assert.Equal(folderId, result.FolderId);
        Assert.Equal(isFavorite, result.Favorite);
    }

    [Theory, BitAutoData]
    public async Task PutPartial_PushesUserFieldsToTheActingUser(User user, Guid folderId, SutProvider<CiphersController> sutProvider)
    {
        var cipherId = Guid.NewGuid();

        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            UserId = user.Id,
            Favorite = true,
            FolderId = folderId,
            Type = Core.Vault.Enums.CipherType.SecureNote,
            Data = "{}"
        };

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, user.Id)
            .Returns(cipherDetails);

        await sutProvider.Sut.PutPartial(cipherId, new CipherPartialRequestModel { Favorite = true, FolderId = folderId.ToString() });

        await sutProvider.GetDependency<ICipherSyncPushService>().Received(1)
            .PushSyncCipherUserFieldsAsync(user.Id,
                Arg.Is<IReadOnlyCollection<CipherDetails>>(c => c.Single() == cipherDetails), true);
    }

    [Theory, BitAutoData]
    public async Task Put_BlobEncryptedLoginCipherWithOldClient_SkipsFido2VersionCheck(
        User user,
        SutProvider<CiphersController> sutProvider)
    {
        const string blob = "{\"format_version\":1,\"wrapped_cek\":\"abc\",\"envelope\":\"def\"}";
        var cipherId = Guid.NewGuid();
        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            UserId = user.Id,
            Type = CipherType.Login,
            Data = blob,
            Edit = true,
            ViewPassword = true,
        };

        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, user.Id)
            .Returns(cipherDetails);
        sutProvider.GetDependency<ICurrentContext>()
            .ClientVersion
            .Returns(new Version(2022, 1, 0));

        var model = new CipherRequestModel
        {
            Type = CipherType.Login,
            Name = "2.name|encrypted",
            Data = blob,
        };

        var response = await sutProvider.Sut.Put(cipherId, model);

        Assert.NotNull(response);
        Assert.Equal(blob, response.Data);
        Assert.Null(response.Login);
        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .SaveDetailsAsync(Arg.Any<CipherDetails>(), user.Id, Arg.Any<DateTime?>(), Arg.Any<IEnumerable<Guid>>());
    }

    [Theory, BitAutoData]
    public async Task PutPartialShouldThrowNotFoundExceptionWhenCipherDoesNotExist(User user, Guid folderId, SutProvider<CiphersController> sutProvider)
    {
        var isFavorite = true;
        var cipherId = Guid.NewGuid();

        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, user.Id).ReturnsNull();

        var requestAction = async () => await sutProvider.Sut.PutPartial(cipherId, new CipherPartialRequestModel { Favorite = isFavorite, FolderId = folderId.ToString() });

        await Assert.ThrowsAsync<NotFoundException>(requestAction);

        await sutProvider.GetDependency<ICipherRepository>()
            .DidNotReceive()
            .UpdatePartialAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<bool>());
    }

    [Theory, BitAutoData]
    public async Task PutSharedFolders_vNextShouldThrowExceptionWhenCipherIsNullOrNoOrgValue(Guid id, CipherSharedFoldersRequestModel model, User user,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<ICurrentContext>().OrganizationUser(Guid.NewGuid()).Returns(false);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(id, user.Id).ReturnsNull();

        var requestAction = async () => await sutProvider.Sut.PutSharedFolders_vNext(id, model);

        await Assert.ThrowsAsync<NotFoundException>(requestAction);
    }

    [Theory, BitAutoData]
    public async Task PutSharedFolders_vNextShouldSaveUpdatedCipher(Guid id, CipherSharedFoldersRequestModel model, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        SetupUserAndOrgMocks(id, userId, sutProvider);
        var cipherDetails = CreateCipherDetailsMock(id, userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(id, userId).ReturnsForAnyArgs(cipherDetails);

        sutProvider.GetDependency<ICollectionCipherRepository>().GetManyByUserIdCipherIdAsync(userId, id).Returns((ICollection<CollectionCipher>)new List<CollectionCipher>());
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value).Returns(new OrganizationAbility { Id = cipherDetails.OrganizationId.Value });
        var cipherService = sutProvider.GetDependency<ICipherService>();

        await sutProvider.Sut.PutSharedFolders_vNext(id, model);

        await cipherService.ReceivedWithAnyArgs().SaveCollectionsAsync(default, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task PutSharedFolders_vNextReturnOptionalDetailsCipherUnavailableFalse(Guid id, CipherSharedFoldersRequestModel model, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        SetupUserAndOrgMocks(id, userId, sutProvider);
        var cipherDetails = CreateCipherDetailsMock(id, userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(id, userId).ReturnsForAnyArgs(cipherDetails);

        sutProvider.GetDependency<ICollectionCipherRepository>().GetManyByUserIdCipherIdAsync(userId, id).Returns((ICollection<CollectionCipher>)new List<CollectionCipher>());
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value).Returns(new OrganizationAbility { Id = cipherDetails.OrganizationId.Value });

        var result = await sutProvider.Sut.PutSharedFolders_vNext(id, model);

        Assert.IsType<OptionalCipherDetailsResponseModel>(result);
        Assert.False(result.Unavailable);
    }

    [Theory, BitAutoData]
    public async Task PutSharedFolders_vNextReturnOptionalDetailsCipherUnavailableTrue(Guid id, CipherSharedFoldersRequestModel model, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        SetupUserAndOrgMocks(id, userId, sutProvider);
        var cipherDetails = CreateCipherDetailsMock(id, userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(id, userId).ReturnsForAnyArgs(cipherDetails, [(CipherDetails)null]);

        sutProvider.GetDependency<ICollectionCipherRepository>().GetManyByUserIdCipherIdAsync(userId, id).Returns((ICollection<CollectionCipher>)new List<CollectionCipher>());

        var result = await sutProvider.Sut.PutSharedFolders_vNext(id, model);

        Assert.IsType<OptionalCipherDetailsResponseModel>(result);
        Assert.True(result.Unavailable);
    }

    [Theory, BitAutoData]
    public async Task PutSharedFolders_vNext_ResponseUsesSharedFolderTerms(Guid id, Guid sharedFolderId, Guid userId,
        SutProvider<CiphersController> sutProvider)
    {
        var response = await InvokeVNextAsync(id, userId, sharedFolderId, sutProvider,
            (sut, model) => sut.PutSharedFolders_vNext(id, new CipherSharedFoldersRequestModel { SharedFolderIds = model }));

        Assert.NotNull(response.Cipher);
        Assert.Null(response.Cipher.CollectionIds);
        Assert.Equal([sharedFolderId], response.Cipher.SharedFolderIds);
    }

    [Theory, BitAutoData]
    public async Task PutCollections_vNext_ForwardsRequestAndResponseUsesCollectionTerms(Guid id, Guid collectionId, Guid userId,
        SutProvider<CiphersController> sutProvider)
    {
        var response = await InvokeVNextAsync(id, userId, collectionId, sutProvider,
            (sut, model) => sut.PutCollections_vNext(id, new CipherCollectionsRequestModel { CollectionIds = model }));

        Assert.NotNull(response.Cipher);
        Assert.Null(response.Cipher.SharedFolderIds);
        Assert.Equal([collectionId], response.Cipher.CollectionIds);
        await sutProvider.GetDependency<ICipherService>().Received(1).SaveCollectionsAsync(
            Arg.Any<Cipher>(), Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(new[] { collectionId })), userId, false);
    }

    [Theory, BitAutoData]
    public async Task PostBulkCollections_ForwardsRenamedFieldsToSharedFolders(CipherBulkUpdateCollectionsRequestModel model,
        Guid userId, SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(default).ReturnsNullForAnyArgs();

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostBulkCollections(model));

        await sutProvider.GetDependency<ICipherService>().Received(1).ValidateBulkCollectionAssignmentAsync(
            model.CollectionIds, model.CipherIds, userId, model.RemoveCollections);
    }

    private async Task<OptionalCipherDetailsResponseModel> InvokeVNextAsync(Guid id, Guid userId, Guid folderId,
        SutProvider<CiphersController> sutProvider,
        Func<CiphersController, IEnumerable<string>, Task<OptionalCipherDetailsResponseModel>> act)
    {
        SetupUserAndOrgMocks(id, userId, sutProvider);
        var cipherDetails = CreateCipherDetailsMock(id, userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(id, userId).Returns(cipherDetails);
        sutProvider.GetDependency<ICollectionCipherRepository>().GetManyByUserIdCipherIdAsync(userId, id)
            .Returns((ICollection<CollectionCipher>)new List<CollectionCipher>
            {
                new() { CipherId = id, CollectionId = folderId }
            });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(cipherDetails.OrganizationId.Value)
            .Returns(new OrganizationAbility { Id = cipherDetails.OrganizationId.Value });

        return await act(sutProvider.Sut, [folderId.ToString()]);
    }

    [Theory, BitAutoData]
    public async Task PutSharedFolders_ThrowsNotFoundWhenCipherIsNull(Guid id, CipherSharedFoldersRequestModel model, User user,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(id, user.Id).ReturnsNull();

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutSharedFolders(id, model));
    }

    [Theory, BitAutoData]
    public async Task PostBulkSharedFolders_ThrowsNotFoundWhenUserCannotModify(CipherBulkUpdateSharedFoldersRequestModel model,
        Guid userId, SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(default).ReturnsNullForAnyArgs();

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostBulkSharedFolders(model));
    }

    [Theory]
    [InlineData(nameof(CiphersController.PutCollections), nameof(CiphersController.PutSharedFolders), "{id}/shared-folders")]
    [InlineData(nameof(CiphersController.PutCollections_vNext), nameof(CiphersController.PutSharedFolders_vNext), "{id}/shared-folders_v2")]
    [InlineData(nameof(CiphersController.PutCollectionsAdmin), nameof(CiphersController.PutSharedFoldersAdmin), "{id}/shared-folders-admin")]
    [InlineData(nameof(CiphersController.PostBulkCollections), nameof(CiphersController.PostBulkSharedFolders), "bulk-shared-folders")]
    public void SharedFolderAliasRoutes_AreRoutedAndLegacyRoutesAreObsolete(string legacyName, string aliasName, string expectedTemplate)
    {
        var legacy = typeof(CiphersController).GetMethod(legacyName)!;
        var alias = typeof(CiphersController).GetMethod(aliasName)!;

        var obsolete = Assert.Single(legacy.GetCustomAttributes(typeof(ObsoleteAttribute), false).Cast<ObsoleteAttribute>());
        Assert.Equal($"Replaced by /{expectedTemplate.Replace("{id}/", "")} route; retained for backwards compatibility", obsolete.Message);
        Assert.Empty(alias.GetCustomAttributes(typeof(ObsoleteAttribute), false));

        var legacyVerb = legacy.GetCustomAttributes(typeof(HttpMethodAttribute), false).Cast<HttpMethodAttribute>().Single();
        var aliasVerb = alias.GetCustomAttributes(typeof(HttpMethodAttribute), false).Cast<HttpMethodAttribute>().Single();
        Assert.Equal(legacyVerb.HttpMethods, aliasVerb.HttpMethods);
        Assert.Equal(expectedTemplate, aliasVerb.Template);
    }

    private void SetupUserAndOrgMocks(Guid id, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().OrganizationUser(default).ReturnsForAnyArgs(true);
        sutProvider.GetDependency<ICollectionCipherRepository>().GetManyByUserIdCipherIdAsync(userId, id).Returns(new List<CollectionCipher>());
    }

    private CipherDetails CreateCipherDetailsMock(Guid id, Guid userId)
    {
        return new CipherDetails
        {
            Id = id,
            UserId = userId,
            OrganizationId = Guid.NewGuid(),
            Type = CipherType.Login,
            ViewPassword = true,
            Data = @"
            {
                ""Uris"": [
                    {
                        ""Uri"": ""https://bitwarden.com""
                    }
                ],
                ""Username"": ""testuser"",
                ""Password"": ""securepassword123""
            }"
        };
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Admin, true, true)]
    [BitAutoData(OrganizationUserType.Owner, true, true)]
    [BitAutoData(OrganizationUserType.Custom, false, true)]
    [BitAutoData(OrganizationUserType.Custom, true, true)]
    [BitAutoData(OrganizationUserType.Admin, false, false)]
    [BitAutoData(OrganizationUserType.Owner, false, false)]
    [BitAutoData(OrganizationUserType.Custom, false, false)]
    public async Task CanEditCiphersAsAdminAsync_FlexibleCollections_Success(
        OrganizationUserType userType, bool allowAdminsAccessToAllItems, bool shouldSucceed,
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipherOrgDetails, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.OrganizationId = organization.Id;
        organization.Type = userType;
        if (userType == OrganizationUserType.Custom)
        {
            // Assume custom users have EditAnyCollections for success case
            organization.Permissions.EditAnyCollection = shouldSucceed;
        }
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });

        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);

        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(new List<Cipher> { cipherOrgDetails });

        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(organization.Id).Returns(new OrganizationAbility
        {
            Id = organization.Id,
            AllowAdminAccessToAllCollectionItems = allowAdminsAccessToAllItems
        });

        if (shouldSucceed)
        {
            await sutProvider.Sut.DeleteAdmin(cipherOrgDetails.Id);
            await sutProvider.GetDependency<ICipherService>().ReceivedWithAnyArgs()
                .DeleteAsync(default, default);
        }
        else
        {
            await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteAdmin(cipherOrgDetails.Id));
            await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
                .DeleteAsync(default, default);
        }
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task DeleteAdmin_WithOwnerOrAdmin_WithManagePermission_DeletesCipher(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.UserId = null;
        cipherOrgDetails.OrganizationId = organization.Id;

        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails>
            {
                new CipherDetails(cipherOrgDetails) { Edit = true, Manage = true }
            });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.DeleteAdmin(cipherOrgDetails.Id);

        await sutProvider.GetDependency<ICipherService>().Received(1).DeleteAsync(
            Arg.Is<CipherDetails>(c => c.Id == cipherOrgDetails.Id && c.OrganizationId == cipherOrgDetails.OrganizationId),
            userId,
            true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task DeleteAdmin_WithOwnerOrAdmin_WithoutManagePermission_ThrowsNotFoundException(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.UserId = null;
        cipherOrgDetails.OrganizationId = organization.Id;

        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails>
            {
                new CipherDetails(cipherOrgDetails) { Edit = true, Manage = false }
            });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteAdmin(cipherOrgDetails.Id));

        await sutProvider.GetDependency<ICipherService>().DidNotReceive().DeleteAsync(Arg.Any<CipherDetails>(), Arg.Any<Guid>(), Arg.Any<bool>());
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task DeleteAdmin_WithOwnerOrAdmin_WithAccessToUnassignedCipher_DeletesCipher(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.OrganizationId = organization.Id;
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyUnassignedOrganizationDetailsByOrganizationIdAsync(organization.Id)
            .Returns(new List<CipherOrganizationDetails>
            {
                new() { Id = cipherOrgDetails.Id, OrganizationId = cipherOrgDetails.OrganizationId }
            });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.DeleteAdmin(cipherOrgDetails.Id);

        await sutProvider.GetDependency<ICipherService>().Received(1).DeleteAsync(Arg.Is<CipherDetails>(c => c.Id == cipherOrgDetails.Id && c.OrganizationId == cipherOrgDetails.OrganizationId),
        userId,
        true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task DeleteAdmin_WithAdminOrOwner_WithAccessToAllCollectionItems_DeletesCipher(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {

        organization.Type = organizationUserType;

        cipherOrgDetails.OrganizationId = organization.Id;
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(new List<Cipher> { cipherOrgDetails });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(organization.Id).Returns(new OrganizationAbility
        {
            Id = organization.Id,
            AllowAdminAccessToAllCollectionItems = true
        });

        await sutProvider.Sut.DeleteAdmin(cipherOrgDetails.Id);

        await sutProvider.GetDependency<ICipherService>().Received(1).DeleteAsync(
            Arg.Is<CipherDetails>(c => c.Id == cipherOrgDetails.Id && c.OrganizationId == cipherOrgDetails.OrganizationId),
            userId,
            true);
    }

    [Theory]
    [BitAutoData]
    public async Task DeleteAdmin_WithCustomUser_WithEditAnyCollectionTrue_DeletesCipher(
        CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.OrganizationId = organization.Id;
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = true;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(new List<Cipher> { cipherOrgDetails });

        await sutProvider.Sut.DeleteAdmin(cipherOrgDetails.Id);

        await sutProvider.GetDependency<ICipherService>().Received(1).DeleteAsync(
            Arg.Is<CipherDetails>(c => c.Id == cipherOrgDetails.Id && c.OrganizationId == cipherOrgDetails.OrganizationId),
            userId,
            true);
    }

    [Theory]
    [BitAutoData]
    public async Task DeleteAdmin_WithCustomUser_WithEditAnyCollectionFalse_ThrowsNotFoundException(
        Cipher cipher, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipher.OrganizationId = organization.Id;
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = false;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipher.Id).Returns(cipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteAdmin(cipher.Id));
    }

    [Theory]
    [BitAutoData]
    public async Task DeleteAdmin_WithProviderUser_ThrowsNotFoundException(
        Cipher cipher, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        cipher.OrganizationId = Guid.NewGuid();

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().ProviderUserForOrgAsync(cipher.OrganizationId.Value).Returns(true);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipher.Id).Returns(cipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteAdmin(cipher.Id));
    }





    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task DeleteManyAdmin_WithOwnerOrAdmin_WithManagePermission_DeletesCiphers(
        OrganizationUserType organizationUserType, CipherBulkDeleteRequestModel model, Guid userId, List<Cipher> ciphers,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(ciphers.Select(c => new CipherDetails
            {
                Id = c.Id,
                OrganizationId = organization.Id,
                Edit = true,
                Manage = true
            }).ToList());

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.DeleteManyAdmin(model);

        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .DeleteManyAsync(
                Arg.Is<IEnumerable<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count() == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task DeleteManyAdmin_WithOwnerOrAdmin_WithoutManagePermission_ThrowsNotFoundException(
        OrganizationUserType organizationUserType, CipherBulkDeleteRequestModel model, Guid userId, List<Cipher> ciphers,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(ciphers.Select(c => new CipherDetails
            {
                Id = c.Id,
                OrganizationId = organization.Id,
                Edit = true,
                Manage = false
            }).ToList());

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteManyAdmin(model));
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task DeleteManyAdmin_WithOwnerOrAdmin_WithAccessToUnassignedCiphers_DeletesCiphers(
        OrganizationUserType organizationUserType, CipherBulkDeleteRequestModel model, Guid userId, List<Cipher> ciphers,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyUnassignedOrganizationDetailsByOrganizationIdAsync(organization.Id)
            .Returns(ciphers.Select(c => new CipherOrganizationDetails { Id = c.Id, OrganizationId = organization.Id }).ToList());
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.DeleteManyAdmin(model);

        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .DeleteManyAsync(
                Arg.Is<IEnumerable<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count() == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task DeleteManyAdmin_WithOwnerOrAdmin_WithAccessToAllCollectionItems_DeletesCiphers(
        OrganizationUserType organizationUserType, CipherBulkDeleteRequestModel model, Guid userId, List<Cipher> ciphers,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(ciphers);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(organization.Id).Returns(new OrganizationAbility
        {
            Id = organization.Id,
            AllowAdminAccessToAllCollectionItems = true
        });

        await sutProvider.Sut.DeleteManyAdmin(model);

        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .DeleteManyAsync(
                Arg.Is<IEnumerable<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count() == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData]
    public async Task DeleteManyAdmin_WithCustomUser_WithEditAnyCollectionTrue_DeletesCiphers(
        CipherBulkDeleteRequestModel model,
        Guid userId, List<Cipher> ciphers, CurrentContextOrganization organization,
        SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = true;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(ciphers);

        await sutProvider.Sut.DeleteManyAdmin(model);

        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .DeleteManyAsync(
                Arg.Is<IEnumerable<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count() == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData]
    public async Task DeleteManyAdmin_WithCustomUser_WithEditAnyCollectionFalse_ThrowsNotFoundException(
        CipherBulkDeleteRequestModel model,
        Guid userId, List<Cipher> ciphers, CurrentContextOrganization organization,
        SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = false;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteManyAdmin(model));
    }

    [Theory]
    [BitAutoData]
    public async Task DeleteManyAdmin_WithProviderUser_ThrowsNotFoundException(
        CipherBulkDeleteRequestModel model, SutProvider<CiphersController> sutProvider)
    {
        var organizationId = Guid.NewGuid();
        model.OrganizationId = organizationId.ToString();

        sutProvider.GetDependency<ICurrentContext>().ProviderUserForOrgAsync(organizationId).Returns(true);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteManyAdmin(model));
    }





    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutDeleteAdmin_WithOwnerOrAdmin_WithManagePermission_SoftDeletesCipher(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.UserId = null;
        cipherOrgDetails.OrganizationId = organization.Id;

        var cipherDetails = new CipherDetails(cipherOrgDetails);
        cipherDetails.Edit = true;
        cipherDetails.Manage = true;

        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherDetails.Id).Returns(cipherDetails);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails>
            {
                cipherDetails
            });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.PutDeleteAdmin(cipherDetails.Id);

        await sutProvider.GetDependency<ICipherService>().Received(1).SoftDeleteAsync(
                Arg.Is<CipherDetails>(c => c.OrganizationId.Equals(cipherOrgDetails.OrganizationId)), userId, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutDeleteAdmin_WithOwnerOrAdmin_WithoutManagePermission_ThrowsNotFoundException(
        OrganizationUserType organizationUserType, CipherDetails cipherDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherDetails.UserId = null;
        cipherDetails.OrganizationId = organization.Id;
        cipherDetails.Edit = true;
        cipherDetails.Manage = false;

        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails>
            {
                cipherDetails
            });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutDeleteAdmin(cipherDetails.Id));

        await sutProvider.GetDependency<ICipherService>()
            .DidNotReceiveWithAnyArgs()
            .SoftDeleteManyAsync(default, default, default, default);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutDeleteAdmin_WithOwnerOrAdmin_WithAccessToUnassignedCipher_SoftDeletesCipher(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.OrganizationId = organization.Id;
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyUnassignedOrganizationDetailsByOrganizationIdAsync(organization.Id)
            .Returns(new List<CipherOrganizationDetails> { new() { Id = cipherOrgDetails.Id, OrganizationId = organization.Id } });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.PutDeleteAdmin(cipherOrgDetails.Id);

        await sutProvider.GetDependency<ICipherService>().Received(1).SoftDeleteAsync(
                Arg.Is<CipherDetails>(c => c.OrganizationId.Equals(cipherOrgDetails.OrganizationId)), userId, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutDeleteAdmin_WithOwnerOrAdmin_WithAccessToAllCollectionItems_SoftDeletesCipher(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.OrganizationId = organization.Id;
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(new List<Cipher> { cipherOrgDetails });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(organization.Id).Returns(new OrganizationAbility
        {
            Id = organization.Id,
            AllowAdminAccessToAllCollectionItems = true
        });

        await sutProvider.Sut.PutDeleteAdmin(cipherOrgDetails.Id);

        await sutProvider.GetDependency<ICipherService>().Received(1).SoftDeleteAsync(
                Arg.Is<CipherDetails>(c => c.OrganizationId.Equals(cipherOrgDetails.OrganizationId)), userId, true);
    }

    [Theory]
    [BitAutoData]
    public async Task PutDeleteAdmin_WithCustomUser_WithEditAnyCollectionTrue_SoftDeletesCipher(
        CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.OrganizationId = organization.Id;
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = true;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(new List<Cipher> { cipherOrgDetails });

        await sutProvider.Sut.PutDeleteAdmin(cipherOrgDetails.Id);

        await sutProvider.GetDependency<ICipherService>().Received(1).SoftDeleteAsync(
                Arg.Is<CipherDetails>(c => c.OrganizationId.Equals(cipherOrgDetails.OrganizationId)), userId, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutDeleteAdmin_WithOwnerOrAdmin_WithEditPermission_WithLimitItemDeletionFalse_SoftDeletesCipher(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.UserId = null;
        cipherOrgDetails.OrganizationId = organization.Id;

        var cipherDetails = new CipherDetails(cipherOrgDetails);
        cipherDetails.Edit = true;
        cipherDetails.Manage = false; // Only Edit permission, not Manage

        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherDetails.Id).Returns(cipherDetails);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails> { cipherDetails });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = false
            });

        await sutProvider.Sut.PutDeleteAdmin(cipherDetails.Id);

        await sutProvider.GetDependency<ICipherService>().Received(1).SoftDeleteAsync(
                Arg.Is<CipherDetails>(c => c.OrganizationId.Equals(cipherOrgDetails.OrganizationId)), userId, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutDeleteAdmin_WithOwnerOrAdmin_WithEditPermission_WithLimitItemDeletionTrue_ThrowsNotFoundException(
        OrganizationUserType organizationUserType, CipherDetails cipherDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherDetails.UserId = null;
        cipherDetails.OrganizationId = organization.Id;
        cipherDetails.Edit = true;
        cipherDetails.Manage = false; // Only Edit permission, not Manage
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherDetails.Id).Returns(cipherDetails);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails> { cipherDetails });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutDeleteAdmin(cipherDetails.Id));
    }

    [Theory]
    [BitAutoData]
    public async Task PutDeleteAdmin_WithCustomUser_WithEditAnyCollectionFalse_ThrowsNotFoundException(
        Cipher cipher, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipher.OrganizationId = organization.Id;
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = false;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipher.Id).Returns(cipher);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(new List<Cipher> { cipher });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutDeleteAdmin(cipher.Id));
    }

    [Theory]
    [BitAutoData]
    public async Task PutDeleteAdmin_WithProviderUser_ThrowsNotFoundException(
        Cipher cipher, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        cipher.OrganizationId = Guid.NewGuid();

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().ProviderUserForOrgAsync(cipher.OrganizationId.Value).Returns(true);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipher.Id).Returns(cipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutDeleteAdmin(cipher.Id));
    }





    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutDeleteManyAdmin_WithOwnerOrAdmin_WithManagePermission_SoftDeletesCiphers(
        OrganizationUserType organizationUserType, CipherBulkDeleteRequestModel model, Guid userId, List<Cipher> ciphers,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(ciphers.Select(c => new CipherDetails
            {
                Id = c.Id,
                OrganizationId = organization.Id,
                Edit = true,
                Manage = true
            }).ToList());

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.PutDeleteManyAdmin(model);

        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .SoftDeleteManyAsync(
                Arg.Is<IEnumerable<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count() == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutDeleteManyAdmin_WithOwnerOrAdmin_WithoutManagePermission_ThrowsNotFoundException(
        OrganizationUserType organizationUserType, CipherBulkDeleteRequestModel model, Guid userId, List<Cipher> ciphers,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(ciphers.Select(c => new CipherDetails
            {
                Id = c.Id,
                OrganizationId = organization.Id,
                Edit = true,
                Manage = false
            }).ToList());

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutDeleteManyAdmin(model));
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutDeleteManyAdmin_WithOwnerOrAdmin_WithAccessToUnassignedCiphers_SoftDeletesCiphers(
        OrganizationUserType organizationUserType, CipherBulkDeleteRequestModel model, Guid userId, List<Cipher> ciphers,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyUnassignedOrganizationDetailsByOrganizationIdAsync(organization.Id)
            .Returns(ciphers.Select(c => new CipherOrganizationDetails { Id = c.Id, OrganizationId = organization.Id }).ToList());
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await sutProvider.Sut.PutDeleteManyAdmin(model);

        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .SoftDeleteManyAsync(
                Arg.Is<IEnumerable<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count() == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutDeleteManyAdmin_WithOwnerOrAdmin_WithAccessToAllCollectionItems_SoftDeletesCiphers(
        OrganizationUserType organizationUserType, CipherBulkDeleteRequestModel model, Guid userId, List<Cipher> ciphers,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        // Set organization ID on ciphers to avoid "Cipher needs to belong to a user or an organization" error
        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = organization.Id;
        }

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(ciphers);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(organization.Id).Returns(new OrganizationAbility
        {
            Id = organization.Id,
            AllowAdminAccessToAllCollectionItems = true
        });

        await sutProvider.Sut.PutDeleteManyAdmin(model);

        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .SoftDeleteManyAsync(
                Arg.Is<IEnumerable<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count() == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData]
    public async Task PutDeleteManyAdmin_WithCustomUser_WithEditAnyCollectionTrue_SoftDeletesCiphers(
        CipherBulkDeleteRequestModel model,
        Guid userId, List<Cipher> ciphers, CurrentContextOrganization organization,
        SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = true;

        // Set organization ID on ciphers to avoid "Cipher needs to belong to a user or an organization" error
        foreach (var cipher in ciphers)
        {
            cipher.OrganizationId = organization.Id;
        }

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(ciphers);

        await sutProvider.Sut.PutDeleteManyAdmin(model);

        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .SoftDeleteManyAsync(
                Arg.Is<IEnumerable<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count() == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData]
    public async Task PutDeleteManyAdmin_WithCustomUser_WithEditAnyCollectionFalse_ThrowsNotFoundException(
        CipherBulkDeleteRequestModel model,
        Guid userId, List<Cipher> ciphers, CurrentContextOrganization organization,
        SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id.ToString();
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = false;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutDeleteManyAdmin(model));
    }

    [Theory]
    [BitAutoData]
    public async Task PutDeleteManyAdmin_WithProviderUser_ThrowsNotFoundException(
        CipherBulkDeleteRequestModel model, SutProvider<CiphersController> sutProvider)
    {
        var organizationId = Guid.NewGuid();
        model.OrganizationId = organizationId.ToString();

        sutProvider.GetDependency<ICurrentContext>().ProviderUserForOrgAsync(organizationId).Returns(true);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutDeleteManyAdmin(model));
    }





    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutRestoreAdmin_WithOwnerOrAdmin_WithManagePermission_RestoresCipher(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.UserId = null;
        cipherOrgDetails.OrganizationId = organization.Id;
        cipherOrgDetails.Type = CipherType.Login;
        cipherOrgDetails.Data = JsonSerializer.Serialize(new CipherLoginData());

        var cipherDetails = new CipherDetails(cipherOrgDetails);
        cipherDetails.Edit = true;
        cipherDetails.Manage = true;

        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails> { cipherDetails });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        var result = await sutProvider.Sut.PutRestoreAdmin(cipherOrgDetails.Id);

        Assert.IsAssignableFrom<CipherMiniResponseModel>(result);
        await sutProvider.GetDependency<ICipherService>().Received(1).RestoreAsync(Arg.Is<CipherDetails>(
                    (cd) => cd.OrganizationId.Equals(cipherOrgDetails.OrganizationId)), userId, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutRestoreAdmin_WithOwnerOrAdmin_WithoutManagePermission_ThrowsNotFoundException(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.UserId = null;
        cipherOrgDetails.OrganizationId = organization.Id;

        var cipherDetails = new CipherDetails(cipherOrgDetails);
        cipherDetails.Edit = true;
        cipherDetails.Manage = false;

        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails> { cipherDetails });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutRestoreAdmin(cipherDetails.Id));
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutRestoreAdmin_WithOwnerOrAdmin_WithAccessToUnassignedCipher_RestoresCipher(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.OrganizationId = organization.Id;
        cipherOrgDetails.Type = CipherType.Login;
        cipherOrgDetails.Data = JsonSerializer.Serialize(new CipherLoginData());

        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyUnassignedOrganizationDetailsByOrganizationIdAsync(organization.Id)
            .Returns(new List<CipherOrganizationDetails> { new() { Id = cipherOrgDetails.Id, OrganizationId = organization.Id } });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        var result = await sutProvider.Sut.PutRestoreAdmin(cipherOrgDetails.Id);

        Assert.IsAssignableFrom<CipherMiniResponseModel>(result);
        await sutProvider.GetDependency<ICipherService>().Received(1).RestoreAsync(Arg.Is<CipherDetails>(
                    (cd) => cd.OrganizationId.Equals(cipherOrgDetails.OrganizationId)), userId, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutRestoreAdmin_WithOwnerOrAdmin_WithAccessToAllCollectionItems_RestoresCipher(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.OrganizationId = organization.Id;
        cipherOrgDetails.Type = CipherType.Login;
        cipherOrgDetails.Data = JsonSerializer.Serialize(new CipherLoginData());
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(new List<Cipher> { cipherOrgDetails });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(organization.Id).Returns(new OrganizationAbility
        {
            Id = organization.Id,
            AllowAdminAccessToAllCollectionItems = true
        });

        var result = await sutProvider.Sut.PutRestoreAdmin(cipherOrgDetails.Id);

        Assert.IsAssignableFrom<CipherMiniResponseModel>(result);
        await sutProvider.GetDependency<ICipherService>().Received(1).RestoreAsync(Arg.Is<CipherDetails>(
                    (cd) => cd.OrganizationId.Equals(cipherOrgDetails.OrganizationId)), userId, true);
    }

    [Theory]
    [BitAutoData]
    public async Task PutRestoreAdmin_WithCustomUser_WithEditAnyCollectionTrue_RestoresCipher(
        CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.OrganizationId = organization.Id;
        cipherOrgDetails.Type = CipherType.Login;
        cipherOrgDetails.Data = JsonSerializer.Serialize(new CipherLoginData());
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = true;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id).Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(new List<Cipher> { cipherOrgDetails });

        var result = await sutProvider.Sut.PutRestoreAdmin(cipherOrgDetails.Id);

        Assert.IsAssignableFrom<CipherMiniResponseModel>(result);
        await sutProvider.GetDependency<ICipherService>().Received(1).RestoreAsync(Arg.Is<CipherDetails>(
                    (cd) => cd.OrganizationId.Equals(cipherOrgDetails.OrganizationId)), userId, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutRestoreAdmin_WithOwnerOrAdmin_WithEditPermission_LimitItemDeletionFalse_RestoresCipher(
        OrganizationUserType organizationUserType, CipherOrganizationDetails cipherOrgDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.UserId = null;
        cipherOrgDetails.OrganizationId = organization.Id;
        cipherOrgDetails.Type = CipherType.Login;
        cipherOrgDetails.Data = JsonSerializer.Serialize(new CipherLoginData());

        var cipherDetails = new CipherDetails(cipherOrgDetails);
        cipherDetails.Edit = true;
        cipherDetails.Manage = false; // Only Edit permission, not Manage

        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherDetails.Id).Returns(cipherDetails);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails> { cipherDetails });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = false // Permissive mode - Edit permission should work
            });

        var result = await sutProvider.Sut.PutRestoreAdmin(cipherDetails.Id);

        Assert.IsAssignableFrom<CipherMiniResponseModel>(result);
        await sutProvider.GetDependency<ICipherService>().Received(1).RestoreAsync(Arg.Is<CipherDetails>(
                    (cd) => cd.OrganizationId.Equals(cipherOrgDetails.OrganizationId)), userId, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutRestoreAdmin_WithOwnerOrAdmin_WithEditPermission_LimitItemDeletionTrue_ThrowsNotFoundException(
        OrganizationUserType organizationUserType, CipherDetails cipherDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherDetails.UserId = null;
        cipherDetails.OrganizationId = organization.Id;
        cipherDetails.Type = CipherType.Login;
        cipherDetails.Data = JsonSerializer.Serialize(new CipherLoginData());
        cipherDetails.Edit = true;
        cipherDetails.Manage = false; // Only Edit permission, not Manage
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherDetails.Id).Returns(cipherDetails);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails> { cipherDetails });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true // Restrictive mode - Edit permission should NOT work
            });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutRestoreAdmin(cipherDetails.Id));
    }

    [Theory]
    [BitAutoData]
    public async Task PutRestoreAdmin_WithCustomUser_WithEditAnyCollectionFalse_ThrowsNotFoundException(
        CipherDetails cipherDetails, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherDetails.OrganizationId = organization.Id;
        cipherDetails.Type = CipherType.Login;
        cipherDetails.Data = JsonSerializer.Serialize(new CipherLoginData());
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = false;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherDetails.Id).Returns(cipherDetails);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(new List<Cipher> { cipherDetails });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutRestoreAdmin(cipherDetails.Id));
    }

    [Theory]
    [BitAutoData]
    public async Task PutRestoreAdmin_WithProviderUser_ThrowsNotFoundException(
        CipherDetails cipherDetails, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        cipherDetails.OrganizationId = Guid.NewGuid();

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().ProviderUserForOrgAsync(cipherDetails.OrganizationId.Value).Returns(true);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherDetails.Id).Returns(cipherDetails);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutRestoreAdmin(cipherDetails.Id));
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutRestoreManyAdmin_WithOwnerOrAdmin_WithManagePermission_RestoresCiphers(
        OrganizationUserType organizationUserType, CipherBulkRestoreRequestModel model, Guid userId, List<Cipher> ciphers,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id;
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(ciphers.Select(c => new CipherDetails
            {
                Id = c.Id,
                OrganizationId = organization.Id,
                Edit = true,
                Manage = true
            }).ToList());

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        var cipherOrgDetails = ciphers.Select(c => new CipherOrganizationDetails
        {
            Id = c.Id,
            OrganizationId = organization.Id,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new CipherLoginData())
        }).ToList();

        sutProvider.GetDependency<ICipherService>()
            .RestoreManyAsync(
                Arg.Is<HashSet<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count == model.Ids.Count()),
                userId, organization.Id, true)
            .Returns(cipherOrgDetails);

        var result = await sutProvider.Sut.PutRestoreManyAdmin(model);

        Assert.Equal(ciphers.Count, result.Data.Count());
        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .RestoreManyAsync(
                Arg.Is<HashSet<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutRestoreManyAdmin_WithOwnerOrAdmin_WithoutManagePermission_ThrowsNotFoundException(
        OrganizationUserType organizationUserType, CipherBulkRestoreRequestModel model, Guid userId, List<Cipher> ciphers,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id;
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(ciphers.Select(c => new CipherDetails
            {
                Id = c.Id,
                OrganizationId = organization.Id,
                Edit = true,
                Manage = false,
                Type = CipherType.Login,
                Data = JsonSerializer.Serialize(new CipherLoginData())
            }).ToList());
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutRestoreManyAdmin(model));
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutRestoreManyAdmin_WithOwnerOrAdmin_WithAccessToUnassignedCiphers_RestoresCiphers(
        OrganizationUserType organizationUserType, CipherBulkRestoreRequestModel model, Guid userId,
        List<Cipher> ciphers, CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id;
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);

        var cipherOrgDetails = ciphers.Select(c => new CipherOrganizationDetails
        {
            Id = c.Id,
            OrganizationId = organization.Id,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new CipherLoginData())
        }).ToList();

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyUnassignedOrganizationDetailsByOrganizationIdAsync(organization.Id)
            .Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICipherService>()
            .RestoreManyAsync(Arg.Is<HashSet<Guid>>(ids =>
                ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count() == model.Ids.Count()),
                userId, organization.Id, true)
            .Returns(cipherOrgDetails);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        var result = await sutProvider.Sut.PutRestoreManyAdmin(model);

        Assert.NotNull(result);
        Assert.Equal(model.Ids.Count(), result.Data.Count());
        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .RestoreManyAsync(
                Arg.Is<HashSet<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task PutRestoreManyAdmin_WithOwnerOrAdmin_WithAccessToAllCollectionItems_RestoresCiphers(
        OrganizationUserType organizationUserType, CipherBulkRestoreRequestModel model, Guid userId, List<Cipher> ciphers,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id;
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(ciphers);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(organization.Id).Returns(new OrganizationAbility
        {
            Id = organization.Id,
            AllowAdminAccessToAllCollectionItems = true
        });

        var cipherOrgDetails = ciphers.Select(c => new CipherOrganizationDetails
        {
            Id = c.Id,
            OrganizationId = organization.Id,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new CipherLoginData())
        }).ToList();

        sutProvider.GetDependency<ICipherService>()
            .RestoreManyAsync(Arg.Any<HashSet<Guid>>(), userId, organization.Id, true)
            .Returns(cipherOrgDetails);

        var result = await sutProvider.Sut.PutRestoreManyAdmin(model);

        Assert.NotNull(result);
        Assert.Equal(ciphers.Count, result.Data.Count());
        await sutProvider.GetDependency<ICipherService>().Received(1)
            .RestoreManyAsync(
                Arg.Is<HashSet<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData]
    public async Task PutRestoreManyAdmin_WithCustomUser_WithEditAnyCollectionTrue_RestoresCiphers(
        CipherBulkRestoreRequestModel model,
        Guid userId, List<Cipher> ciphers, CurrentContextOrganization organization,
        SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id;
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = true;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(ciphers);

        var cipherOrgDetails = ciphers.Select(c => new CipherOrganizationDetails
        {
            Id = c.Id,
            OrganizationId = organization.Id,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new CipherLoginData())
        }).ToList();

        sutProvider.GetDependency<ICipherService>()
            .RestoreManyAsync(
                Arg.Is<HashSet<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count == model.Ids.Count()),
                userId, organization.Id, true)
            .Returns(cipherOrgDetails);

        var result = await sutProvider.Sut.PutRestoreManyAdmin(model);

        Assert.NotNull(result);
        Assert.Equal(ciphers.Count, result.Data.Count());
        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .RestoreManyAsync(
                Arg.Is<HashSet<Guid>>(ids =>
                    ids.All(id => model.Ids.Contains(id.ToString())) && ids.Count == model.Ids.Count()),
                userId, organization.Id, true);
    }

    [Theory]
    [BitAutoData]
    public async Task PutRestoreManyAdmin_WithCustomUser_WithEditAnyCollectionFalse_ThrowsNotFoundException(
        CipherBulkRestoreRequestModel model,
        Guid userId, List<Cipher> ciphers, CurrentContextOrganization organization,
        SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = organization.Id;
        model.Ids = ciphers.Select(c => c.Id.ToString()).ToList();
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = false;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id).Returns(ciphers);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutRestoreManyAdmin(model));
    }

    [Theory]
    [BitAutoData]
    public async Task PutRestoreManyAdmin_WithProviderUser_ThrowsNotFoundException(
        CipherBulkRestoreRequestModel model, SutProvider<CiphersController> sutProvider)
    {
        model.OrganizationId = Guid.NewGuid();

        sutProvider.GetDependency<ICurrentContext>()
            .ProviderUserForOrgAsync(new Guid(model.OrganizationId.ToString()))
            .Returns(Task.FromResult(true));

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.PutRestoreManyAdmin(model)
        );
    }

    [Theory]
    [BitAutoData]
    public async Task PutShareMany_ShouldShareCiphersAndReturnRevisionDateMap(
        User user,
        Guid organizationId,
        Guid userId,
        SutProvider<CiphersController> sutProvider)
    {
        var oldDate1 = DateTime.UtcNow.AddDays(-1);
        var oldDate2 = DateTime.UtcNow.AddDays(-2);
        var detail1 = new CipherDetails
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            OrganizationId = organizationId,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new CipherLoginData()),
            RevisionDate = oldDate1
        };
        var detail2 = new CipherDetails
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            OrganizationId = organizationId,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new CipherLoginData()),
            RevisionDate = oldDate2
        };
        var preloadedDetails = new List<CipherDetails> { detail1, detail2 };

        var newDate1 = oldDate1.AddMinutes(5);
        var newDate2 = oldDate2.AddMinutes(5);
        var updatedCipher1 = new CipherDetails { Id = detail1.Id, RevisionDate = newDate1, Type = detail1.Type, Data = detail1.Data };
        var updatedCipher2 = new CipherDetails { Id = detail2.Id, RevisionDate = newDate2, Type = detail2.Type, Data = detail2.Data };

        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationUser(organizationId)
            .Returns(Task.FromResult(true));
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(Task.FromResult(user));
        sutProvider.GetDependency<IUserService>()
            .GetProperUserId(default!)
            .ReturnsForAnyArgs(userId);

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId, withOrganizations: false)
            .Returns(Task.FromResult((ICollection<CipherDetails>)preloadedDetails));

        sutProvider.GetDependency<ICipherService>()
            .ShareManyAsync(
                Arg.Any<IEnumerable<(CipherDetails, DateTime?)>>(),
                organizationId,
                Arg.Any<IEnumerable<Guid>>(),
                userId
            )
            .Returns(Task.FromResult<IEnumerable<CipherDetails>>(new[] { updatedCipher1, updatedCipher2 }));

        var cipherRequests = preloadedDetails.Select(d =>
        {
            var m = new CipherWithIdRequestModel
            {
                Id = d.Id,
                OrganizationId = d.OrganizationId!.Value.ToString(),
                LastKnownRevisionDate = d.RevisionDate,
                Type = d.Type,
            };

            if (d.Type == CipherType.Login)
            {
                m.Login = new CipherLoginModel
                {
                    Username = "",
                    Password = "",
                    Uris = [],
                };
                m.Name = "";
                m.Notes = "";
                m.Fields = Array.Empty<CipherFieldModel>();
                m.PasswordHistory = Array.Empty<CipherPasswordHistoryModel>();
            }

            // similar for SecureNote, Card, etc., if you ever hit those branches
            return m;
        }).ToList();

        var model = new CipherBulkShareRequestModel
        {
            Ciphers = cipherRequests,
            CollectionIds = new[] { Guid.NewGuid().ToString() }
        };

        var result = await sutProvider.Sut.PutShareMany(model);

        Assert.Equal(2, result.Data.Count());
        var revisionDates = result.Data.Select(x => x.RevisionDate).ToList();
        Assert.Contains(newDate1, revisionDates);
        Assert.Contains(newDate2, revisionDates);

        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .ShareManyAsync(
                Arg.Is<IEnumerable<(CipherDetails, DateTime?)>>(list =>
                    list.Select(x => x.Item1.Id).OrderBy(id => id)
                        .SequenceEqual(new[] { detail1.Id, detail2.Id }.OrderBy(id => id))
                ),
                organizationId,
                Arg.Any<IEnumerable<Guid>>(),
                userId
            );
    }

    [Theory, BitAutoData]
    public async Task PutShareMany_OrganizationUserFalse_ThrowsNotFound(
        CipherBulkShareRequestModel model,
        SutProvider<CiphersController> sut)
    {
        model.Ciphers = new[] {
          new CipherWithIdRequestModel { Id = Guid.NewGuid(), OrganizationId = Guid.NewGuid().ToString() }
        };
        sut.GetDependency<ICurrentContext>()
            .OrganizationUser(Arg.Any<Guid>())
            .Returns(Task.FromResult(false));

        await Assert.ThrowsAsync<NotFoundException>(() => sut.Sut.PutShareMany(model));
    }
    [Theory, BitAutoData]
    public async Task PutShareMany_CipherNotOwned_ThrowsBadRequestException(
        Guid organizationId,
        Guid userId,
        CipherWithIdRequestModel request,
        SutProvider<CiphersController> sutProvider)
    {
        // The controller reads the organization off the first cipher, so it has to match the stub below.
        request.OrganizationId = organizationId.ToString();
#pragma warning disable CS0618
        request.EncryptedFor = null;
#pragma warning restore CS0618
        var model = new CipherBulkShareRequestModel
        {
            Ciphers = new[] { request },
            CollectionIds = new[] { Guid.NewGuid().ToString() }
        };

        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationUser(organizationId)
            .Returns(Task.FromResult(true));
        sutProvider.GetDependency<IUserService>()
            .GetProperUserId(default)
            .ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId, withOrganizations: false)
            .Returns(Task.FromResult((ICollection<CipherDetails>)new List<CipherDetails>()));

        await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.PutShareMany(model)
        );
    }

    [Theory, BitAutoData]
    public async Task PutShareMany_EncryptedForWrongUser_ThrowsBadRequestException(
        Guid organizationId,
        Guid userId,
        CipherWithIdRequestModel request,
        SutProvider<CiphersController> sutProvider)
    {
        // The controller reads the organization off the first cipher, so it has to match the stub below.
        request.OrganizationId = organizationId.ToString();
#pragma warning disable CS0618 // Deliberately exercising the deprecated field.
        request.EncryptedFor = Guid.NewGuid(); // not equal to userId
#pragma warning restore CS0618
        var model = new CipherBulkShareRequestModel
        {
            Ciphers = new[] { request },
            CollectionIds = new[] { Guid.NewGuid().ToString() }
        };

        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationUser(organizationId)
            .Returns(Task.FromResult(true));
        sutProvider.GetDependency<IUserService>()
            .GetProperUserId(default)
            .ReturnsForAnyArgs(userId);

        var existing = new CipherDetails { Id = request.Id.Value };
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId, withOrganizations: false)
            .Returns(Task.FromResult((ICollection<CipherDetails>)(new[] { existing })));

        await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.PutShareMany(model)
        );
    }

    [Theory, BitAutoData]
    public async Task PostPurge_WhenUserNotFound_ThrowsUnauthorizedAccessException(
        SecretVerificationRequestModel model,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns((User)null);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sutProvider.Sut.PostPurge(model));
    }

    [Theory, BitAutoData]
    public async Task PostPurge_WhenUserVerificationFails_ThrowsBadRequestException(
        User user,
        SecretVerificationRequestModel model,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<IUserService>()
            .VerifySecretAsync(user, model.Secret)
            .Returns(false);

        await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.PostPurge(model));
    }

    [Theory, BitAutoData]
    public async Task PostPurge_UserPurge_WithClaimedUser_ThrowsBadRequestException(
        User user,
        SecretVerificationRequestModel model,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<IUserService>()
            .VerifySecretAsync(user, model.Secret)
            .Returns(true);
        sutProvider.GetDependency<IUserService>()
            .IsClaimedByAnyOrganizationAsync(user.Id)
            .Returns(true);

        await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.PostPurge(model));
    }

    [Theory, BitAutoData]
    public async Task PostPurge_UserPurge_WithUnclaimedUser_Successful(
        User user,
        SecretVerificationRequestModel model,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<IUserService>()
            .VerifySecretAsync(user, model.Secret)
            .Returns(true);
        sutProvider.GetDependency<IUserService>()
            .IsClaimedByAnyOrganizationAsync(user.Id)
            .Returns(false);

        await sutProvider.Sut.PostPurge(model);

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1)
            .DeleteByUserIdAsync(user.Id);
    }

    /// <summary>
    /// Sets up a verified user for an organization purge and places the caller in the organization
    /// with the given role/permissions. Pass a null <paramref name="organization"/> for a caller
    /// with no membership in the organization.
    /// </summary>
    private static void SetupOrganizationPurge(
        SutProvider<CiphersController> sutProvider,
        User user,
        SecretVerificationRequestModel model,
        Guid organizationId,
        CurrentContextOrganization organization)
    {
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<IUserService>()
            .VerifySecretAsync(user, model.Secret)
            .Returns(true);
        sutProvider.GetDependency<ICurrentContext>()
            .GetOrganization(organizationId)
            .Returns(organization);
    }

    [Theory, BitAutoData]
    public async Task PostPurge_OrganizationPurge_WithOwner_Successful(
        User user,
        SecretVerificationRequestModel model,
        Guid organizationId,
        SutProvider<CiphersController> sutProvider)
    {
        SetupOrganizationPurge(sutProvider, user, model, organizationId,
            new CurrentContextOrganization { Id = organizationId, Type = OrganizationUserType.Owner });

        await sutProvider.Sut.PostPurge(model, organizationId);

        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .PurgeAsync(organizationId);
    }

    [Theory, BitAutoData]
    public async Task PostPurge_OrganizationPurge_WithProviderUser_Successful(
        User user,
        SecretVerificationRequestModel model,
        Guid organizationId,
        SutProvider<CiphersController> sutProvider)
    {
        SetupOrganizationPurge(sutProvider, user, model, organizationId, null);
        sutProvider.GetDependency<ICurrentContext>()
            .ProviderUserForOrgAsync(organizationId)
            .Returns(true);

        await sutProvider.Sut.PostPurge(model, organizationId);

        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .PurgeAsync(organizationId);
    }

    /// <summary>
    /// An Admin must not be able to purge an organization vault regardless of the organization's
    /// "admins can manage all collections and items" setting. Purge is documented as owner-only.
    /// </summary>
    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task PostPurge_OrganizationPurge_WithAdmin_ThrowsNotFoundException(
        bool allowAdminAccessToAllCollectionItems,
        User user,
        SecretVerificationRequestModel model,
        Guid organizationId,
        SutProvider<CiphersController> sutProvider)
    {
        SetupOrganizationPurge(sutProvider, user, model, organizationId,
            new CurrentContextOrganization { Id = organizationId, Type = OrganizationUserType.Admin });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility
            {
                Id = organizationId,
                AllowAdminAccessToAllCollectionItems = allowAdminAccessToAllCollectionItems
            });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostPurge(model, organizationId));

        await sutProvider.GetDependency<ICipherService>()
            .DidNotReceiveWithAnyArgs()
            .PurgeAsync(default);
    }

    /// <summary>
    /// A Custom user with Edit any collection can reach the Admin Console but is not offered purge
    /// there, so the API must refuse it too.
    /// </summary>
    [Theory, BitAutoData]
    public async Task PostPurge_OrganizationPurge_WithEditAnyCollectionPermission_ThrowsNotFoundException(
        User user,
        SecretVerificationRequestModel model,
        Guid organizationId,
        SutProvider<CiphersController> sutProvider)
    {
        SetupOrganizationPurge(sutProvider, user, model, organizationId,
            new CurrentContextOrganization
            {
                Id = organizationId,
                Type = OrganizationUserType.Custom,
                Permissions = new Permissions { EditAnyCollection = true }
            });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostPurge(model, organizationId));

        await sutProvider.GetDependency<ICipherService>()
            .DidNotReceiveWithAnyArgs()
            .PurgeAsync(default);
    }

    [Theory, BitAutoData]
    public async Task PostPurge_OrganizationPurge_WithUser_ThrowsNotFoundException(
        User user,
        SecretVerificationRequestModel model,
        Guid organizationId,
        SutProvider<CiphersController> sutProvider)
    {
        SetupOrganizationPurge(sutProvider, user, model, organizationId,
            new CurrentContextOrganization { Id = organizationId, Type = OrganizationUserType.User });

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostPurge(model, organizationId));

        await sutProvider.GetDependency<ICipherService>()
            .DidNotReceiveWithAnyArgs()
            .PurgeAsync(default);
    }

    [Theory, BitAutoData]
    public async Task PostPurge_OrganizationPurge_WithNonMember_ThrowsNotFoundException(
        User user,
        Guid organizationId,
        SecretVerificationRequestModel model,
        SutProvider<CiphersController> sutProvider)
    {
        SetupOrganizationPurge(sutProvider, user, model, organizationId, null);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostPurge(model, organizationId));

        await sutProvider.GetDependency<ICipherService>()
            .DidNotReceiveWithAnyArgs()
            .PurgeAsync(default);
    }

    [Theory, BitAutoData]
    public async Task PutShare_WithNullFolderAndFalseFavorite_UpdatesFieldsCorrectly(
        Guid cipherId,
        Guid userId,
        Guid organizationId,
        Guid folderId,
        SutProvider<CiphersController> sutProvider)
    {
        var user = new User { Id = userId };
        var userIdKey = userId.ToString().ToUpperInvariant();

        var existingCipher = new Cipher
        {
            Id = cipherId,
            UserId = userId,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new { Username = "test", Password = "test" }),
            Folders = JsonSerializer.Serialize(new Dictionary<string, object> { { userIdKey, folderId.ToString().ToUpperInvariant() } }),
            Favorites = JsonSerializer.Serialize(new Dictionary<string, object> { { userIdKey, true } })
        };

        // Clears folder and favorite when sharing
        var model = new CipherShareRequestModel
        {
            Cipher = new CipherRequestModel
            {
                Type = CipherType.Login,
                OrganizationId = organizationId.ToString(),
                Name = "SharedCipher",
                Data = JsonSerializer.Serialize(new { Username = "test", Password = "test" }),
                FolderId = null,
                Favorite = false
            },
            CollectionIds = [Guid.NewGuid().ToString()]
        };

        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId)
            .Returns(existingCipher);

        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationUser(organizationId)
            .Returns(true);

        var sharedCipher = new CipherDetails
        {
            Id = cipherId,
            OrganizationId = organizationId,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new { Username = "test", Password = "test" }),
            FolderId = null,
            Favorite = false
        };

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, userId)
            .Returns(sharedCipher);

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId });

        var result = await sutProvider.Sut.PutShare(cipherId, model);

        Assert.Null(result.FolderId);
        Assert.False(result.Favorite);
    }

    [Theory, BitAutoData]
    public async Task PutShare_WithFolderAndFavoriteSet_AddsUserSpecificFields(
        Guid cipherId,
        Guid userId,
        Guid organizationId,
        Guid folderId,
        SutProvider<CiphersController> sutProvider)
    {
        var user = new User { Id = userId };
        var userIdKey = userId.ToString().ToUpperInvariant();

        var existingCipher = new Cipher
        {
            Id = cipherId,
            UserId = userId,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new { Username = "test", Password = "test" }),
            Folders = null,
            Favorites = null
        };

        // Sets folder and favorite when sharing
        var model = new CipherShareRequestModel
        {
            Cipher = new CipherRequestModel
            {
                Type = CipherType.Login,
                OrganizationId = organizationId.ToString(),
                Name = "SharedCipher",
                Data = JsonSerializer.Serialize(new { Username = "test", Password = "test" }),
                FolderId = folderId.ToString(),
                Favorite = true
            },
            CollectionIds = [Guid.NewGuid().ToString()]
        };

        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId)
            .Returns(existingCipher);

        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationUser(organizationId)
            .Returns(true);

        var sharedCipher = new CipherDetails
        {
            Id = cipherId,
            OrganizationId = organizationId,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new { Username = "test", Password = "test" }),
            Folders = JsonSerializer.Serialize(new Dictionary<string, object> { { userIdKey, folderId.ToString().ToUpperInvariant() } }),
            Favorites = JsonSerializer.Serialize(new Dictionary<string, object> { { userIdKey, true } }),
            FolderId = folderId,
            Favorite = true
        };

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, userId)
            .Returns(sharedCipher);

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId });

        var result = await sutProvider.Sut.PutShare(cipherId, model);

        Assert.Equal(folderId, result.FolderId);
        Assert.True(result.Favorite);
    }

    [Theory, BitAutoData]
    public async Task PutShare_UpdateExistingFolderAndFavorite_UpdatesUserSpecificFields(
        Guid cipherId,
        Guid userId,
        Guid organizationId,
        Guid oldFolderId,
        Guid newFolderId,
        SutProvider<CiphersController> sutProvider)
    {
        var user = new User { Id = userId };
        var userIdKey = userId.ToString().ToUpperInvariant();

        // Existing cipher with old folder and not favorited
        var existingCipher = new Cipher
        {
            Id = cipherId,
            UserId = userId,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new { Username = "test", Password = "test" }),
            Folders = JsonSerializer.Serialize(new Dictionary<string, object> { { userIdKey, oldFolderId.ToString().ToUpperInvariant() } }),
            Favorites = null
        };

        var model = new CipherShareRequestModel
        {
            Cipher = new CipherRequestModel
            {
                Type = CipherType.Login,
                OrganizationId = organizationId.ToString(),
                Name = "SharedCipher",
                Data = JsonSerializer.Serialize(new { Username = "test", Password = "test" }),
                FolderId = newFolderId.ToString(),  // Update to new folder
                Favorite = true  // Add favorite
            },
            CollectionIds = [Guid.NewGuid().ToString()]
        };

        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId)
            .Returns(existingCipher);

        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationUser(organizationId)
            .Returns(true);

        var sharedCipher = new CipherDetails
        {
            Id = cipherId,
            OrganizationId = organizationId,
            Type = CipherType.Login,
            Data = JsonSerializer.Serialize(new { Username = "test", Password = "test" }),
            Folders = JsonSerializer.Serialize(new Dictionary<string, object> { { userIdKey, newFolderId.ToString().ToUpperInvariant() } }),
            Favorites = JsonSerializer.Serialize(new Dictionary<string, object> { { userIdKey, true } }),
            FolderId = newFolderId,
            Favorite = true
        };

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, userId)
            .Returns(sharedCipher);

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId });

        var result = await sutProvider.Sut.PutShare(cipherId, model);

        Assert.Equal(newFolderId, result.FolderId);
        Assert.True(result.Favorite);
    }

    [Theory, BitAutoData]
    public async Task RenewFileUploadUrl_WithReadOnlyUser_ThrowsBadRequest(
        Guid cipherId, string attachmentId, Guid userId, Guid organizationId,
        SutProvider<CiphersController> sutProvider)
    {
        var attachmentData = new CipherAttachment.MetaData
        {
            Size = 100,
            FileName = "test.txt",
            Validated = false
        };

        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            OrganizationId = organizationId,
            Type = CipherType.Login,
            Data = "{}",
            Edit = false
        };
        cipherDetails.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            { attachmentId, attachmentData }
        });

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId).Returns(cipherDetails);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organizationId).ReturnsNull();
        sutProvider.GetDependency<ICipherService>()
            .ValidateCipherEditForAttachmentAsync(cipherDetails, userId, false, attachmentData.Size)
            .ThrowsAsync(new BadRequestException("You do not have permissions to edit this."));

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.RenewFileUploadUrl(cipherId, attachmentId));
        Assert.Equal("You do not have permissions to edit this.", exception.Message);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task RenewFileUploadUrl_WithOrgAdmin_Success(
        OrganizationUserType userType, Guid cipherId, string attachmentId, Guid userId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        var attachmentData = new CipherAttachment.MetaData
        {
            Size = 100,
            FileName = "test.txt",
            Validated = false
        };

        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            OrganizationId = organization.Id,
            Type = CipherType.Login,
            Data = "{}"
        };
        cipherDetails.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            { attachmentId, attachmentData }
        });

        organization.Type = userType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId).Returns(cipherDetails);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id)
            .Returns(new List<Cipher> { cipherDetails });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility { Id = organization.Id, AllowAdminAccessToAllCollectionItems = true });

        var expectedUrl = "https://example.com/upload";
        sutProvider.GetDependency<IAttachmentStorageService>()
            .GetAttachmentUploadUrlAsync(cipherDetails, Arg.Any<CipherAttachment.MetaData>())
            .Returns(expectedUrl);

        var result = await sutProvider.Sut.RenewFileUploadUrl(cipherId, attachmentId);

        Assert.Equal(expectedUrl, result.Url);
        await sutProvider.GetDependency<ICipherService>().Received(1)
            .ValidateCipherEditForAttachmentAsync(cipherDetails, userId, true, attachmentData.Size);
    }

    [Theory, BitAutoData]
    public async Task RenewFileUploadUrl_WithMissingAttachment_ThrowsNotFoundException(
        Guid cipherId, string attachmentId, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            Type = CipherType.Login,
            Data = "{}"
        };

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId).Returns(cipherDetails);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.RenewFileUploadUrl(cipherId, attachmentId));
    }

    [Theory, BitAutoData]
    public async Task RenewFileUploadUrl_WithValidatedAttachment_ThrowsNotFoundException(
        Guid cipherId, string attachmentId, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        var attachmentData = new CipherAttachment.MetaData
        {
            Size = 100,
            FileName = "test.txt",
            Validated = true
        };

        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            Type = CipherType.Login,
            Data = "{}"
        };
        cipherDetails.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            { attachmentId, attachmentData }
        });

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId).Returns(cipherDetails);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.RenewFileUploadUrl(cipherId, attachmentId));
    }

    [Theory, BitAutoData]
    public async Task PostFileForExistingAttachment_WithInvalidContentType_ThrowsBadRequest(
        Guid cipherId, string attachmentId, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.ContentType = "application/json";
        sutProvider.Sut.ControllerContext = new ControllerContext { HttpContext = httpContext };

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.PostFileForExistingAttachment(cipherId, attachmentId));
        Assert.Equal("Invalid content.", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task PostFileForExistingAttachment_CipherNotFound_ThrowsNotFound(
        Guid cipherId, string attachmentId, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId).Returns((CipherDetails)null);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.ContentType = "multipart/form-data; boundary=test";
        sutProvider.Sut.ControllerContext = new ControllerContext { HttpContext = httpContext };

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostFileForExistingAttachment(cipherId, attachmentId));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .UploadFileForExistingAttachmentAsync(default!, default!, default!, default, default);
    }

    [Theory, BitAutoData]
    public async Task PostFileForExistingAttachment_WithValidatedAttachment_ThrowsNotFound(
        Guid cipherId, string attachmentId, Guid userId, SutProvider<CiphersController> sutProvider)
    {
        var attachmentData = new CipherAttachment.MetaData
        {
            Size = 100,
            FileName = "test.txt",
            Validated = true
        };

        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            UserId = userId,
            Type = CipherType.Login,
            Data = "{}"
        };
        cipherDetails.SetAttachments(new Dictionary<string, CipherAttachment.MetaData>
        {
            { attachmentId, attachmentData }
        });

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId).Returns(cipherDetails);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.ContentType = "multipart/form-data; boundary=test";
        sutProvider.Sut.ControllerContext = new ControllerContext { HttpContext = httpContext };

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostFileForExistingAttachment(cipherId, attachmentId));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .UploadFileForExistingAttachmentAsync(default!, default!, default!, default, default);
    }
    [Theory, BitAutoData]
    public async Task GetAttachmentData_LeasingGatedCipher_ThrowsNotFoundAndDoesNotIssueUrl(
        Guid cipherId, string attachmentId, Guid userId,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs((Guid?)userId);
        var cipherDetails = new CipherDetails { Id = cipherId, UserId = userId, Type = CipherType.Login, Data = "{}" };
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId)
            .Returns(Task.FromResult(cipherDetails));
        // Gated with no active lease.
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeReadAsync(userId, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.GetAttachmentData(cipherId, attachmentId));

        // The URL grants the encrypted attachment, so it must never be minted for a gated cipher.
        await sutProvider.GetDependency<ICipherService>()
            .DidNotReceiveWithAnyArgs()
            .GetAttachmentDownloadDataAsync(default, default);
    }

    [Theory, BitAutoData]
    public async Task Get_LeasingGatedCipher_UnsupportedClient_ThrowsNotFound(
        Guid cipherId, Guid userId, User user,
        SutProvider<CiphersController> sutProvider)
    {
        user.Id = userId;
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        var cipherDetails = new CipherDetails { Id = cipherId, UserId = userId, Type = CipherType.Login, Data = "{}" };
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId)
            .Returns(Task.FromResult(cipherDetails));
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeReadAsync(userId, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        // A mobile client cannot render the partial shape.
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.Android);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Get(cipherId));
    }

    [Theory, BitAutoData]
    public async Task Get_LeasingGatedCipher_WebVault_ReturnsPartialShape(
        Guid cipherId, Guid userId, User user,
        SutProvider<CiphersController> sutProvider)
    {
        user.Id = userId;
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            UserId = userId,
            Type = CipherType.Login,
            Data = """{"Name":"2.name|encrypted","Password":"2.password|encrypted"}""",
        };
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId)
            .Returns(Task.FromResult(cipherDetails));
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeReadAsync(userId, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        var result = await sutProvider.Sut.Get(cipherId);

        Assert.Null(result.Data);
        Assert.NotNull(result.PartialData);
        Assert.DoesNotContain("2.password|encrypted", result.PartialData);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task Get_LeasingGatedCipher_BrowserExtension_FollowsFlag(
        bool flagOn, Guid cipherId, Guid userId, User user,
        SutProvider<CiphersController> sutProvider)
    {
        user.Id = userId;
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            UserId = userId,
            Type = CipherType.Login,
            Data = """{"Name":"2.name|encrypted","Password":"2.password|encrypted"}""",
        };
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId)
            .Returns(Task.FromResult(cipherDetails));
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeReadAsync(userId, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeExtension);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));
        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PamBrowserPartialCiphers).Returns(flagOn);

        if (!flagOn)
        {
            await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Get(cipherId));
            return;
        }

        var result = await sutProvider.Sut.Get(cipherId);

        Assert.Null(result.Data);
        Assert.NotNull(result.PartialData);
        Assert.DoesNotContain("2.password|encrypted", result.PartialData);
    }

    [Theory, BitAutoData]
    public async Task Get_LeasingGatedCipher_BrowserExtensionBelowMinimumVersion_ThrowsNotFound(
        Guid cipherId, Guid userId, User user, SutProvider<CiphersController> sutProvider)
    {
        user.Id = userId;
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            UserId = userId,
            Type = CipherType.Login,
            Data = """{"Name":"2.name|encrypted","Password":"2.password|encrypted"}""",
        };
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId)
            .Returns(Task.FromResult(cipherDetails));
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeReadAsync(userId, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeExtension);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion.Returns(new Version("2026.11.0"));
        sutProvider.GetDependency<Bitwarden.Server.Sdk.Features.IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PamBrowserPartialCiphers).Returns(true);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Get(cipherId));
    }

    [Theory, BitAutoData]
    public async Task GetAll_UnsupportedClient_OmitsGatedCiphers(
        Guid userId, User user, SutProvider<CiphersController> sutProvider)
    {
        user.Id = userId;
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);

        var visible = new CipherDetails { Id = Guid.NewGuid(), UserId = userId, Type = CipherType.Login, Data = "{}" };
        var gated = new CipherDetails { Id = Guid.NewGuid(), UserId = userId, Type = CipherType.Login, Data = "{}" };
        sutProvider.GetDependency<ICurrentContext>().Organizations
            .Returns(new List<CurrentContextOrganization>());
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId, Arg.Any<bool>())
            .Returns(Task.FromResult<ICollection<CipherDetails>>([visible, gated]));

        // Authorize only the non-gated cipher.
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeReadManyAsync(userId, Arg.Any<IEnumerable<Cipher>>(),
                Arg.Any<IDictionary<Guid, IGrouping<Guid, CollectionCipher>>>())
            .Returns(FullCipherAccess.ForCipher(visible.Id));
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.Android);

        var result = await sutProvider.Sut.GetAll();

        // The gated cipher is dropped rather than sent partial: this client would render it as an empty
        // item, and saving it back would clobber the withheld fields.
        Assert.Single(result.Data);
        Assert.Equal(visible.Id, result.Data.First().Id);
    }

    [Theory, BitAutoData]
    public async Task GetAll_WebVault_KeepsGatedCiphersAsPartial(
        Guid userId, User user, SutProvider<CiphersController> sutProvider)
    {
        user.Id = userId;
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);

        var visible = new CipherDetails { Id = Guid.NewGuid(), UserId = userId, Type = CipherType.Login, Data = "{}" };
        var gated = new CipherDetails { Id = Guid.NewGuid(), UserId = userId, Type = CipherType.Login, Data = "{}" };
        sutProvider.GetDependency<ICurrentContext>().Organizations
            .Returns(new List<CurrentContextOrganization>());
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId, Arg.Any<bool>())
            .Returns(Task.FromResult<ICollection<CipherDetails>>([visible, gated]));

        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeReadManyAsync(userId, Arg.Any<IEnumerable<Cipher>>(),
                Arg.Any<IDictionary<Guid, IGrouping<Guid, CollectionCipher>>>())
            .Returns(FullCipherAccess.ForCipher(visible.Id));
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        var result = await sutProvider.Sut.GetAll();

        Assert.Equal(2, result.Data.Count());
        Assert.Null(result.Data.Single(c => c.Id == gated.Id).Data);
        Assert.NotNull(result.Data.Single(c => c.Id == visible.Id).Data);
    }

    [Theory, BitAutoData]
    public async Task GetAll_PassesLoadedMappingsToTheGate(
        Guid userId, User user, Guid organizationId, SutProvider<CiphersController> sutProvider)
    {
        user.Id = userId;
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        var cipher = new CipherDetails
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Type = CipherType.Login,
            Data = "{}",
        };
        sutProvider.GetDependency<ICurrentContext>().Organizations
            .Returns([new CurrentContextOrganization { Id = organizationId }]);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId, Arg.Any<bool>())
            .Returns(Task.FromResult<ICollection<CipherDetails>>([cipher]));
        var collectionId = Guid.NewGuid();
        sutProvider.GetDependency<ICollectionCipherRepository>().GetManyByUserIdAsync(userId)
            .Returns([new CollectionCipher { CipherId = cipher.Id, CollectionId = collectionId }]);
        var gate = sutProvider.GetDependency<ICipherLeaseGate>();
        gate.AuthorizeReadManyAsync(userId, Arg.Any<IEnumerable<Cipher>>(),
                Arg.Any<IDictionary<Guid, IGrouping<Guid, CollectionCipher>>>())
            .Returns(FullCipherAccess.ForCipher(cipher.Id));

        await sutProvider.Sut.GetAll();

        await gate.Received(1).AuthorizeReadManyAsync(userId, Arg.Any<IEnumerable<Cipher>>(),
            Arg.Is<IDictionary<Guid, IGrouping<Guid, CollectionCipher>>>(d =>
                d.Count == 1 && d[cipher.Id].Single().CollectionId == collectionId));
        await gate.DidNotReceive().AuthorizeReadManyAsync(userId, Arg.Any<IEnumerable<Cipher>>());
        await sutProvider.GetDependency<ICollectionCipherRepository>().Received(1).GetManyByUserIdAsync(userId);
    }

    /// <summary>
    /// Sets the outcome of <c>GetAdmin</c>'s <see cref="CipherOrganizationOperations.ReadAnyAsAdmin"/> check.
    /// </summary>
    private static void AuthorizeGetAdmin(
        SutProvider<CiphersController> sutProvider, Guid organizationId, bool authorized = true)
    {
        sutProvider.GetDependency<IAuthorizationService>()
            .AuthorizeAsync(
                Arg.Any<ClaimsPrincipal>(),
                new OrganizationScope(organizationId),
                Arg.Is<IEnumerable<IAuthorizationRequirement>>(reqs =>
                    reqs.Single() == CipherOrganizationOperations.ReadAnyAsAdmin))
            .Returns(authorized ? AuthorizationResult.Success() : AuthorizationResult.Failed());
    }

    private static CipherOrganizationDetailsWithCollections OrganizationCipher(Guid organizationId, string data) =>
        new(
            new CipherOrganizationDetails
            {
                Id = Guid.NewGuid(),
                OrganizationId = organizationId,
                Type = CipherType.Login,
                Data = data,
            },
            new Dictionary<Guid, IGrouping<Guid, CollectionCipher>>());

    [Theory, BitAutoData]
    public async Task GetAdmin_Unauthorized_ThrowsNotFoundException(
        Guid userId, Guid organizationId, SutProvider<CiphersController> sutProvider)
    {
        var cipher = new CipherOrganizationDetails
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            Type = CipherType.Login,
            Data = """{"Name":"2.name|encrypted","Password":"2.password|encrypted"}""",
        };

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        AuthorizeGetAdmin(sutProvider, organizationId, authorized: false);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipher.Id).Returns(cipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.GetAdmin(cipher.Id.ToString()));
    }

    [Theory, BitAutoData]
    public async Task GetAdmin_LeasingGatedCipher_WebVault_ReturnsPartialShape(
        Guid userId, CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        var cipher = new CipherOrganizationDetails
        {
            Id = Guid.NewGuid(),
            OrganizationId = organization.Id,
            Type = CipherType.Login,
            Data = """{"Name":"2.name|encrypted","Password":"2.password|encrypted"}""",
        };

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        AuthorizeGetAdmin(sutProvider, organization.Id);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipher.Id).Returns(cipher);
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetManyByOrganizationIdAsync(organization.Id)
            .Returns(new List<CollectionCipher>());
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeAdminReadAsync(userId, organization.Id, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        var result = await sutProvider.Sut.GetAdmin(cipher.Id.ToString());

        // Reaching an "/admin" endpoint is not standing access to a leased credential.
        Assert.Null(result.Data);
        Assert.NotNull(result.PartialData);
        Assert.DoesNotContain("2.password|encrypted", result.PartialData);
    }

    [Theory, BitAutoData]
    public async Task GetAdmin_LeasingGatedCipher_UnsupportedClient_ThrowsNotFound(
        Guid userId, CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        var cipher = new CipherOrganizationDetails
        {
            Id = Guid.NewGuid(),
            OrganizationId = organization.Id,
            Type = CipherType.Login,
            Data = "{}",
        };

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        AuthorizeGetAdmin(sutProvider, organization.Id);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipher.Id).Returns(cipher);
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetManyByOrganizationIdAsync(organization.Id)
            .Returns(new List<CollectionCipher>());
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeAdminReadAsync(userId, organization.Id, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.Android);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.GetAdmin(cipher.Id.ToString()));
    }

    /// <remarks>
    /// The administrative bulk read strips every gated cipher, so an admin holding a valid lease still
    /// gets the partial shape in the list — full data is only ever released one cipher at a time.
    /// </remarks>
    [Theory, BitAutoData]
    public async Task GetOrganizationCiphers_StripsGatedCiphers(
        Guid userId, CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        organization.Type = OrganizationUserType.Admin;

        var visible = OrganizationCipher(organization.Id, """{"Name":"2.visible|encrypted"}""");
        var gated = OrganizationCipher(organization.Id,
            """{"Name":"2.name|encrypted","Password":"2.password|encrypted"}""");

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationCiphersQuery>()
            .GetAllOrganizationCiphersExcludingDefaultUserCollections(organization.Id)
            .Returns([visible, gated]);
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeAdminReadManyAsync(userId, organization.Id, Arg.Any<IEnumerable<Cipher>>())
            .Returns(FullCipherAccess.ForCipher(visible.Id));
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        var result = await sutProvider.Sut.GetOrganizationCiphers(organization.Id);

        Assert.Equal(2, result.Data.Count());
        Assert.NotNull(result.Data.Single(c => c.Id == visible.Id).Data);
        Assert.Null(result.Data.Single(c => c.Id == gated.Id).Data);
        Assert.DoesNotContain("2.password|encrypted", result.Data.Single(c => c.Id == gated.Id).PartialData);
    }

    /// <remarks>
    /// This endpoint returns the organization's ciphers whatever the caller is assigned to, so resolving
    /// leasing from the caller's own collections would fail open for every cipher outside them: the
    /// member decision reads an absent mapping as "reachable through no collection, not gated".
    /// </remarks>
    [Theory, BitAutoData]
    public async Task GetOrganizationCiphers_DoesNotConsultTheMemberDecision(
        Guid userId, CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        organization.Type = OrganizationUserType.Admin;

        var cipher = OrganizationCipher(organization.Id, "{}");

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationCiphersQuery>()
            .GetAllOrganizationCiphersExcludingDefaultUserCollections(organization.Id)
            .Returns([cipher]);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        await sutProvider.Sut.GetOrganizationCiphers(organization.Id);

        await sutProvider.GetDependency<ICipherLeaseGate>()
            .Received(1)
            .AuthorizeAdminReadManyAsync(userId, organization.Id, Arg.Any<IEnumerable<Cipher>>());
        await sutProvider.GetDependency<ICipherLeaseGate>()
            .DidNotReceiveWithAnyArgs()
            .AuthorizeReadManyAsync(default, default);
    }

    [Theory, BitAutoData]
    public async Task GetOrganizationLoginCiphers_Unauthorized_ThrowsNotFound(
        Guid organizationId, SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organizationId).Returns((CurrentContextOrganization)null);
        sutProvider.GetDependency<ICurrentContext>().ProviderUserForOrgAsync(organizationId).Returns(false);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.GetOrganizationLoginCiphers(organizationId));
    }

    /// <remarks>
    /// The administrative bulk read strips every gated cipher, so an admin holding a valid lease still
    /// gets the partial shape in the list — full data is only ever released one cipher at a time.
    /// </remarks>
    [Theory, BitAutoData]
    public async Task GetOrganizationLoginCiphers_StripsGatedCiphers(
        Guid userId, CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        organization.Type = OrganizationUserType.Admin;

        var visible = OrganizationCipher(organization.Id, """{"Name":"2.visible|encrypted"}""");
        var gated = OrganizationCipher(organization.Id,
            """{"Name":"2.name|encrypted","Password":"2.password|encrypted"}""");

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationCiphersQuery>()
            .GetOrganizationLoginCiphers(organization.Id)
            .Returns([visible, gated]);
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeAdminReadManyAsync(userId, organization.Id, Arg.Any<IEnumerable<Cipher>>())
            .Returns(FullCipherAccess.ForCipher(visible.Id));
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        var result = await sutProvider.Sut.GetOrganizationLoginCiphers(organization.Id);

        Assert.Equal(2, result.Data.Count());
        Assert.NotNull(result.Data.Single(c => c.Id == visible.Id).Data);
        Assert.Null(result.Data.Single(c => c.Id == gated.Id).Data);
        Assert.DoesNotContain("2.password|encrypted", result.Data.Single(c => c.Id == gated.Id).PartialData);
    }

    /// <remarks>
    /// This endpoint returns the organization's Login ciphers regardless of caller collection assignments,
    /// so resolving leasing from the caller's own collections would fail open for every cipher outside them.
    /// </remarks>
    [Theory, BitAutoData]
    public async Task GetOrganizationLoginCiphers_DoesNotConsultTheMemberDecision(
        Guid userId, CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        organization.Type = OrganizationUserType.Admin;

        var cipher = OrganizationCipher(organization.Id, "{}");

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationCiphersQuery>()
            .GetOrganizationLoginCiphers(organization.Id)
            .Returns([cipher]);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        await sutProvider.Sut.GetOrganizationLoginCiphers(organization.Id);

        await sutProvider.GetDependency<ICipherLeaseGate>()
            .Received(1)
            .AuthorizeAdminReadManyAsync(userId, organization.Id, Arg.Any<IEnumerable<Cipher>>());
        await sutProvider.GetDependency<ICipherLeaseGate>()
            .DidNotReceiveWithAnyArgs()
            .AuthorizeReadManyAsync(default, default);
    }

    /// <remarks>
    /// A cipher that did not exist a moment ago can hold no lease, so creating a credential in a
    /// leasing-enabled collection does not confer standing access to it. The create is a write-return, so
    /// the echo would be reduced even if it did.
    /// </remarks>
    [Theory, BitAutoData]
    public async Task PostAdmin_CreatedIntoLeasingEnabledCollection_ReturnsPartialShape(
        Guid userId, CurrentContextOrganization organization, CipherCreateRequestModel model,
        SutProvider<CiphersController> sutProvider)
    {
        organization.Type = OrganizationUserType.Admin;
        model.Cipher.OrganizationId = organization.Id.ToString();
        model.Cipher.Type = CipherType.Login;
        model.Cipher.Data = """{"Name":"2.name|encrypted","Password":"2.password|encrypted"}""";
        model.Cipher.EncryptedFor = userId;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                AllowAdminAccessToAllCollectionItems = true
            });
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeAdminIgnoringLeaseAsync(userId, organization.Id, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        var result = await sutProvider.Sut.PostAdmin(model);

        Assert.Null(result.Data);
        Assert.NotNull(result.PartialData);
    }

    [Theory, BitAutoData]
    public async Task GetAttachmentDataAdmin_LeasingGatedCipher_ThrowsNotFoundAndDoesNotIssueUrl(
        string attachmentId, Guid userId, CurrentContextOrganization organization,
        SutProvider<CiphersController> sutProvider)
    {
        organization.Type = OrganizationUserType.Admin;

        var cipher = new CipherOrganizationDetails
        {
            Id = Guid.NewGuid(),
            OrganizationId = organization.Id,
            Type = CipherType.Login,
            Data = "{}",
        };

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipher.Id).Returns(cipher);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByOrganizationIdAsync(organization.Id)
            .Returns(new List<Cipher> { cipher });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                AllowAdminAccessToAllCollectionItems = true
            });
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeAdminReadAsync(userId, organization.Id, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.GetAttachmentDataAdmin(cipher.Id, attachmentId));

        await sutProvider.GetDependency<ICipherService>()
            .DidNotReceiveWithAnyArgs()
            .GetAttachmentDownloadDataAsync(default, default);
    }

    [Theory, BitAutoData]
    public async Task GetAttachmentData_CipherNotFound_ThrowsNotFoundException(
        Guid cipherId, string attachmentId, Guid userId,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs((Guid?)userId);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId).ReturnsNull();

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.GetAttachmentData(cipherId, attachmentId));
    }

    [Theory, BitAutoData]
    public async Task GetAttachmentData_CipherFound_ReturnsAttachmentResponse(
        Guid cipherId, string attachmentId, Guid userId,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs((Guid?)userId);

        var cipherDetails = new CipherDetails { Id = cipherId, UserId = userId, Type = CipherType.Login, Data = "{}" };
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId)
            .Returns(Task.FromResult(cipherDetails));

        var responseData = new AttachmentResponseData
        {
            Id = attachmentId,
            Url = "https://example.com/download",
            Data = new CipherAttachment.MetaData { FileName = "test.txt" },
            Cipher = cipherDetails,
        };
        sutProvider.GetDependency<ICipherService>()
            .GetAttachmentDownloadDataAsync(cipherDetails, attachmentId)
            .Returns(Task.FromResult(responseData));

        var result = await sutProvider.Sut.GetAttachmentData(cipherId, attachmentId);

        Assert.NotNull(result);
        Assert.Equal(attachmentId, result.Id);
    }

    [Theory, BitAutoData]
    public async Task DownloadAttachmentAsync_EmptyToken_ThrowsNotFoundException(
        SutProvider<CiphersController> sutProvider)
    {
        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.DownloadAttachmentAsync(string.Empty));
    }

    [Theory, BitAutoData]
    public async Task DownloadAttachmentAsync_InvalidToken_ThrowsNotFoundException(
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IAttachmentStorageService>()
            .ParseAttachmentDownloadToken(Arg.Any<string>())
            .Throws(new NotFoundException());

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.DownloadAttachmentAsync("invalid-token"));
    }

    [Theory, BitAutoData]
    public async Task DownloadAttachmentAsync_ValidToken_CipherNotFound_ThrowsNotFoundException(
        Guid cipherId, string attachmentId,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IAttachmentStorageService>()
            .ParseAttachmentDownloadToken(Arg.Any<string>())
            .Returns((cipherId, attachmentId));

        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId).ReturnsNull();

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.DownloadAttachmentAsync("some-token"));
    }

    [Theory, BitAutoData]
    public async Task DownloadAttachmentAsync_ValidToken_NoAttachments_ThrowsNotFoundException(
        Guid cipherId, string attachmentId,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IAttachmentStorageService>()
            .ParseAttachmentDownloadToken(Arg.Any<string>())
            .Returns((cipherId, attachmentId));

        var cipher = new Cipher { Id = cipherId, Attachments = null };
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId).Returns(cipher);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.DownloadAttachmentAsync("some-token"));
    }

    [Theory, BitAutoData]
    public async Task DownloadAttachmentAsync_ValidToken_ReturnsFile(
        Guid cipherId, string attachmentId,
        SutProvider<CiphersController> sutProvider)
    {
        var fileName = "secret-document.txt";
        var fileContent = new byte[] { 1, 2, 3 };
        var stream = new MemoryStream(fileContent);

        var metaData = new CipherAttachment.MetaData
        {
            AttachmentId = attachmentId,
            FileName = fileName,
            Size = fileContent.Length,
        };

        var cipher = new Cipher
        {
            Id = cipherId,
            Attachments = JsonSerializer.Serialize(
                new Dictionary<string, CipherAttachment.MetaData> { { attachmentId, metaData } }),
        };

        sutProvider.GetDependency<IAttachmentStorageService>()
            .ParseAttachmentDownloadToken(Arg.Any<string>())
            .Returns((cipherId, attachmentId));

        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId)
            .Returns(cipher);

        sutProvider.GetDependency<IAttachmentStorageService>()
            .GetAttachmentReadStreamAsync(cipher, Arg.Any<CipherAttachment.MetaData>())
            .Returns(stream);

        var result = await sutProvider.Sut.DownloadAttachmentAsync("valid-token");

        var fileResult = Assert.IsType<FileStreamResult>(result);
        Assert.Equal("application/octet-stream", fileResult.ContentType);
        Assert.Equal(fileName, fileResult.FileDownloadName);
        Assert.Same(stream, fileResult.FileStream);
    }

    [Theory, BitAutoData]
    public async Task AzureValidateFile_WhenCipherNotFound_DeletesOrphanedBlob(
        Guid cipherId,
        string attachmentId,
        SutProvider<CiphersController> sutProvider)
    {
        var eventGridKey = "test-event-grid-key";
        var previousEventGridKey = ApiHelpers.EventGridKey;
        ApiHelpers.EventGridKey = eventGridKey;

        try
        {
            var requestPayload = $$"""
            [
              {
                "id": "{{Guid.NewGuid()}}",
                "eventType": "Microsoft.Storage.BlobCreated",
                "subject": "/blobServices/default/containers/{{AzureAttachmentStorageService.EventGridEnabledContainerName}}/blobs/{{cipherId}}/{{attachmentId}}",
                "eventTime": "{{DateTime.UtcNow:O}}",
                "data": {},
                "dataVersion": "1"
              }
            ]
            """;

            var httpContext = new DefaultHttpContext();
            httpContext.Request.QueryString = new QueryString($"?key={eventGridKey}");
            httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(requestPayload));

            sutProvider.Sut.ControllerContext = new ControllerContext
            {
                HttpContext = httpContext,
            };

            sutProvider.GetDependency<IAttachmentStorageService>().FileUploadType.Returns(FileUploadType.Azure);
            sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId).ReturnsNull();

            await sutProvider.Sut.AzureValidateFile();

            await sutProvider.GetDependency<IAttachmentStorageService>().Received(1)
                .DeleteAttachmentAsync(cipherId, Arg.Is<CipherAttachment.MetaData>(metadata =>
                    metadata.AttachmentId == attachmentId &&
                    metadata.ContainerName == AzureAttachmentStorageService.EventGridEnabledContainerName));
        }
        finally
        {
            ApiHelpers.EventGridKey = previousEventGridKey;
        }
    }

    /// <summary>
    /// A well-formed key id that is never the one <see cref="KeyIdBuilder"/> hands out, so it always
    /// mismatches the user key id on an AutoFixture-generated <see cref="User"/>.
    /// </summary>
    private const string MismatchedKeyId = "ffffffffffffffffffffffffffffffff";

    private static CipherRequestModel SecureNoteRequestModel(string encryptedByKeyId) => new()
    {
        Type = CipherType.SecureNote,
        Name = "test",
        Data = "{}",
        EncryptedByKeyId = encryptedByKeyId
    };

    [Theory, BitAutoData]
    public async Task Post_EncryptedByKeyIdMatchesUserKeyId_SavesCipher(
        User user,
        SutProvider<CiphersController> sutProvider)
    {
        user.UserKeyId = KeyIdBuilder.HexEncodedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        await sutProvider.Sut.Post(SecureNoteRequestModel(KeyIdBuilder.HexEncodedKeyId));

        await sutProvider.GetDependency<ICipherService>().Received(1)
            .SaveDetailsAsync(Arg.Any<CipherDetails>(), user.Id, Arg.Any<DateTime?>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<bool>());
    }

    [Theory, BitAutoData]
    public async Task Post_EncryptedByKeyIdDoesNotMatchUserKeyId_ThrowsBadRequestException(
        User user,
        SutProvider<CiphersController> sutProvider)
    {
        user.UserKeyId = KeyIdBuilder.HexEncodedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.Post(SecureNoteRequestModel(MismatchedKeyId)));
        Assert.Contains("current user key", exception.Message);

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .SaveDetailsAsync(default, default, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task Post_EncryptedByKeyIdNotSent_SavesCipher(
        User user,
        SutProvider<CiphersController> sutProvider)
    {
        // A client that predates the field sends nothing, and must keep working.
        user.UserKeyId = KeyIdBuilder.HexEncodedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        await sutProvider.Sut.Post(SecureNoteRequestModel(null));

        await sutProvider.GetDependency<ICipherService>().Received(1)
            .SaveDetailsAsync(Arg.Any<CipherDetails>(), user.Id, Arg.Any<DateTime?>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<bool>());
    }

    [Theory, BitAutoData]
    public async Task Post_UserHasNoKeyId_DoesNotValidateEncryptedByKeyId(
        User user,
        SutProvider<CiphersController> sutProvider)
    {
        // Nothing to compare against until the user's key id has been backfilled.
        user.UserKeyId = null;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        await sutProvider.Sut.Post(SecureNoteRequestModel(MismatchedKeyId));

        await sutProvider.GetDependency<ICipherService>().Received(1)
            .SaveDetailsAsync(Arg.Any<CipherDetails>(), user.Id, Arg.Any<DateTime?>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<bool>());
    }

    [Theory, BitAutoData]
    public async Task PostCreate_EncryptedByKeyIdDoesNotMatchUserKeyId_ThrowsBadRequestException(
        User user,
        SutProvider<CiphersController> sutProvider)
    {
        user.UserKeyId = KeyIdBuilder.HexEncodedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        var model = new CipherCreateRequestModel
        {
            Cipher = SecureNoteRequestModel(MismatchedKeyId),
            CollectionIds = []
        };

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.PostCreate(model));
        Assert.Contains("current user key", exception.Message);

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .SaveDetailsAsync(default, default, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task Put_EncryptedByKeyIdDoesNotMatchUserKeyId_ThrowsBadRequestException(
        User user,
        Guid cipherId,
        SutProvider<CiphersController> sutProvider)
    {
        user.UserKeyId = KeyIdBuilder.HexEncodedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        // The cipher-not-found check runs before validation, so the cipher has to exist.
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, user.Id)
            .Returns(new CipherDetails
            {
                Id = cipherId,
                UserId = user.Id,
                Type = CipherType.SecureNote,
                Data = "{}"
            });

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.Put(cipherId, SecureNoteRequestModel(MismatchedKeyId)));
        Assert.Contains("current user key", exception.Message);

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .SaveDetailsAsync(default, default, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task PutShare_DoesNotValidateEncryptedByKeyId(
        User user,
        Guid cipherId,
        Guid organizationId,
        SutProvider<CiphersController> sutProvider)
    {
        // Sharing re-encrypts the cipher under the organization key, so the key id the client sends is
        // the organization's, not the user's, and there is nothing to compare it against.
        user.UserKeyId = KeyIdBuilder.HexEncodedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId)
            .Returns(new Cipher
            {
                Id = cipherId,
                UserId = user.Id,
                Type = CipherType.Login,
                Data = "{}"
            });
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, user.Id)
            .Returns(new CipherDetails
            {
                Id = cipherId,
                OrganizationId = organizationId,
                Type = CipherType.Login,
                Data = "{}"
            });
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationUser(organizationId)
            .Returns(true);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId });

        var cipherModel = SecureNoteRequestModel(MismatchedKeyId);
        cipherModel.OrganizationId = organizationId.ToString();
        var model = new CipherShareRequestModel
        {
            Cipher = cipherModel,
            CollectionIds = [Guid.NewGuid().ToString()]
        };

        await sutProvider.Sut.PutShare(cipherId, model);

        await sutProvider.GetDependency<ICipherService>().Received(1)
            .ShareAsync(Arg.Any<Cipher>(), Arg.Any<Cipher>(), organizationId, Arg.Any<IEnumerable<Guid>>(), user.Id,
                Arg.Any<DateTime?>());
    }

    [Theory, BitAutoData]
    public async Task Post_OrganizationCipher_DoesNotValidateEncryptedByKeyId(
        User user,
        Guid organizationId,
        SutProvider<CiphersController> sutProvider)
    {
        // An organization cipher is encrypted with the organization key, which has no key id yet.
        user.UserKeyId = KeyIdBuilder.HexEncodedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationUser(organizationId)
            .Returns(true);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId });

        var model = SecureNoteRequestModel(MismatchedKeyId);
        model.OrganizationId = organizationId.ToString();

        await sutProvider.Sut.Post(model);

        await sutProvider.GetDependency<ICipherService>().Received(1)
            .SaveDetailsAsync(Arg.Any<CipherDetails>(), user.Id, Arg.Any<DateTime?>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<bool>());
    }

    [Theory, BitAutoData]
    public async Task Post_OrganizationCipher_EncryptedForOtherUser_ThrowsBadRequestException(
        User user,
        Guid organizationId,
        SutProvider<CiphersController> sutProvider)
    {
        // The legacy EncryptedFor check identifies the posting user, not a key, so it still applies.
        user.UserKeyId = KeyIdBuilder.HexEncodedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        var model = SecureNoteRequestModel(null);
        model.OrganizationId = organizationId.ToString();
#pragma warning disable CS0618
        model.EncryptedFor = Guid.NewGuid(); // not equal to user.Id
#pragma warning restore CS0618

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.Post(model));
        Assert.Contains("encrypted for the current user", exception.Message);

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .SaveDetailsAsync(default, default, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task PostCreate_OrganizationCipher_DoesNotValidateEncryptedByKeyId(
        User user,
        Guid organizationId,
        SutProvider<CiphersController> sutProvider)
    {
        user.UserKeyId = KeyIdBuilder.HexEncodedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationUser(organizationId)
            .Returns(true);
        // Admin-with-full-access short-circuits CanEditItemsInCollections without needing per-collection grants.
        sutProvider.GetDependency<ICurrentContext>()
            .GetOrganization(organizationId)
            .Returns(new CurrentContextOrganization { Id = organizationId, Type = OrganizationUserType.Owner });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByOrganizationIdAsync(organizationId)
            .Returns(new List<Collection>());
        // PostCreate re-reads the saved cipher to build its response.
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(Arg.Any<Guid>(), user.Id)
            .Returns(new CipherDetails
            {
                OrganizationId = organizationId,
                Type = CipherType.SecureNote,
                Data = "{}"
            });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId, AllowAdminAccessToAllCollectionItems = true });

        var cipherModel = SecureNoteRequestModel(MismatchedKeyId);
        cipherModel.OrganizationId = organizationId.ToString();
        var model = new CipherCreateRequestModel
        {
            Cipher = cipherModel,
            CollectionIds = []
        };

        await sutProvider.Sut.PostCreate(model);

        await sutProvider.GetDependency<ICipherService>().Received(1)
            .SaveDetailsAsync(Arg.Any<CipherDetails>(), user.Id, Arg.Any<DateTime?>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<bool>());
    }

    [Theory, BitAutoData]
    public async Task PostCreate_OrganizationCipher_UserCannotEditRequestedCollection_ThrowsNotFoundException(
        User user,
        Guid organizationId,
        Guid restrictedCollectionId,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<IUserService>()
            .GetProperUserId(Arg.Any<ClaimsPrincipal>())
            .Returns(user.Id);
        sutProvider.GetDependency<ICurrentContext>()
            .OrganizationUser(organizationId)
            .Returns(true);
        // A regular (non-admin) member relationship, with no access to restrictedCollectionId.
        sutProvider.GetDependency<ICurrentContext>()
            .GetOrganization(organizationId)
            .Returns(new CurrentContextOrganization { Id = organizationId, Type = OrganizationUserType.User });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(new List<CollectionDetails>());

        var cipherModel = SecureNoteRequestModel(null);
        cipherModel.OrganizationId = organizationId.ToString();
        var model = new CipherCreateRequestModel
        {
            Cipher = cipherModel,
            CollectionIds = [restrictedCollectionId]
        };

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostCreate(model));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .SaveDetailsAsync(default, default, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task Put_OrganizationCipher_DoesNotValidateEncryptedByKeyId(
        User user,
        Guid cipherId,
        Guid organizationId,
        SutProvider<CiphersController> sutProvider)
    {
        user.UserKeyId = KeyIdBuilder.HexEncodedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        // Organization ownership is read off the cipher we hold, not off the model.
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, user.Id)
            .Returns(new CipherDetails
            {
                Id = cipherId,
                OrganizationId = organizationId,
                Type = CipherType.SecureNote,
                Data = "{}"
            });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId });

        var model = SecureNoteRequestModel(MismatchedKeyId);
        model.OrganizationId = organizationId.ToString();

        await sutProvider.Sut.Put(cipherId, model);

        await sutProvider.GetDependency<ICipherService>().Received(1)
            .SaveDetailsAsync(Arg.Any<CipherDetails>(), user.Id, Arg.Any<DateTime?>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<bool>());
    }

    [Theory, BitAutoData]
    public async Task PutAdmin_EncryptedForWrongUser_ThrowsBadRequestExceptionBeforeAuthorizationCheck(
        Guid userId,
        Guid cipherId,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>()
            .GetProperUserId(default)
            .ReturnsForAnyArgs(userId);

        var model = SecureNoteRequestModel(null);
#pragma warning disable CS0618
        model.EncryptedFor = Guid.NewGuid(); // not equal to userId
#pragma warning restore CS0618

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.PutAdmin(cipherId, model));
        Assert.Contains("encrypted for the current user", exception.Message);
    }

    /// <remarks>
    /// The write-return the read decision used to answer. Favouriting is not the act of using a credential,
    /// but the client persists whatever comes back, so a held lease must not widen this echo.
    /// </remarks>
    [Theory, BitAutoData]
    public async Task PutPartial_LeasingGatedCipherUnderActiveLease_ReturnsPartialShape(
        User user, Guid folderId, Guid cipherId, SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            UserId = user.Id,
            Type = CipherType.Login,
            Data = """{"Name":"2.name|encrypted","Password":"2.password|encrypted"}""",
        };
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, user.Id)
            .Returns(Task.FromResult(cipherDetails));
        // A held lease authorizes the mutation, and would authorize a read of the same cipher.
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeReadAsync(user.Id, Arg.Any<Cipher>())
            .Returns(FullCipherAccess.ForCipher(cipherId));
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeIgnoringLeaseAsync(user.Id, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        var result = await sutProvider.Sut.PutPartial(
            cipherId, new CipherPartialRequestModel { Favorite = true, FolderId = folderId.ToString() });

        Assert.Null(result.Data);
        Assert.NotNull(result.PartialData);
        Assert.DoesNotContain("2.password|encrypted", result.PartialData);
    }

    /// <remarks>
    /// Such a client has gated ciphers withheld rather than reduced, so the echo is withheld too — the
    /// mutation stands, unacknowledged, and the item stays invisible to it.
    /// </remarks>
    [Theory, BitAutoData]
    public async Task PutPartial_LeasingGatedCipher_ClientWithoutPartialSupport_WithholdsTheCipher(
        User user, Guid folderId, Guid cipherId, SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            UserId = user.Id,
            Type = CipherType.Login,
            Data = """{"Name":"2.name|encrypted","Password":"2.password|encrypted"}""",
        };
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, user.Id)
            .Returns(Task.FromResult(cipherDetails));
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeIgnoringLeaseAsync(user.Id, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.Android);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutPartial(
            cipherId, new CipherPartialRequestModel { Favorite = true, FolderId = folderId.ToString() }));

        // The mutation was authorized and applied; only the echo is withheld.
        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1).UpdatePartialAsync(cipherId, user.Id, folderId, true);
    }

    [Theory, BitAutoData]
    public async Task Put_LeasingGatedCipherUnderActiveLease_ReturnsPartialShape(
        User user, Guid cipherId, Guid organizationId, SutProvider<CiphersController> sutProvider)
    {
        user.UserKeyId = KeyIdBuilder.HexEncodedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, user.Id)
            .Returns(new CipherDetails
            {
                Id = cipherId,
                OrganizationId = organizationId,
                Type = CipherType.SecureNote,
                Data = "{}"
            });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId });
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeReadAsync(user.Id, Arg.Any<Cipher>())
            .Returns(FullCipherAccess.ForCipher(cipherId));
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeIgnoringLeaseAsync(user.Id, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        var model = SecureNoteRequestModel(MismatchedKeyId);
        model.OrganizationId = organizationId.ToString();

        var result = await sutProvider.Sut.Put(cipherId, model);

        Assert.Null(result.Data);
    }

    [Theory, BitAutoData]
    public async Task PutRestore_LeasingGatedCipherUnderActiveLease_ReturnsPartialShape(
        User user, Guid cipherId, SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, user.Id)
            .Returns(new CipherDetails
            {
                Id = cipherId,
                UserId = user.Id,
                Type = CipherType.Login,
                Data = """{"Name":"2.name|encrypted","Password":"2.password|encrypted"}""",
            });
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeReadAsync(user.Id, Arg.Any<Cipher>())
            .Returns(FullCipherAccess.ForCipher(cipherId));
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeIgnoringLeaseAsync(user.Id, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        var result = await sutProvider.Sut.PutRestore(cipherId);

        Assert.Null(result.Data);
        Assert.DoesNotContain("2.password|encrypted", result.PartialData);
    }

    /// <remarks>
    /// Sharing into a leasing-enabled collection gates the cipher the moment it lands, so the echo of the
    /// share is reduced even though the sharer supplied the secret a moment earlier.
    /// </remarks>
    [Theory, BitAutoData]
    public async Task PutShare_TargetCollectionGatesCipher_ReturnsPartialShape(
        Guid cipherId, Guid userId, Guid organizationId, SutProvider<CiphersController> sutProvider)
    {
        var user = new User { Id = userId };
        var data = JsonSerializer.Serialize(new { Username = "test", Password = "test" });
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId)
            .Returns(new Cipher { Id = cipherId, UserId = userId, Type = CipherType.Login, Data = data });
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, userId)
            .Returns(new CipherDetails
            {
                Id = cipherId,
                OrganizationId = organizationId,
                Type = CipherType.Login,
                Data = data
            });
        sutProvider.GetDependency<ICurrentContext>().OrganizationUser(organizationId).Returns(true);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organizationId)
            .Returns(new OrganizationAbility { Id = organizationId });
        // Gated the instant it lands in the collection, and the sharer holds no lease.
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeReadAsync(userId, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICipherLeaseGate>()
            .AuthorizeIgnoringLeaseAsync(userId, Arg.Any<Cipher>())
            .Returns((FullCipherAccess)null);
        sutProvider.GetDependency<ICurrentContext>().DeviceType.Returns(DeviceType.ChromeBrowser);
        sutProvider.GetDependency<ICurrentContext>().ClientVersion
            .Returns(new Version(Constants.PamPartialCipherMinimumVersion));

        var model = new CipherShareRequestModel
        {
            Cipher = new CipherRequestModel
            {
                Type = CipherType.Login,
                OrganizationId = organizationId.ToString(),
                Name = "SharedCipher",
                Data = data
            },
            CollectionIds = [Guid.NewGuid().ToString()]
        };

        var result = await sutProvider.Sut.PutShare(cipherId, model);

        Assert.Equal(cipherId, result.Id);
        Assert.Null(result.Data);
        Assert.NotNull(result.PartialData);
    }

    [Theory]
    [BitAutoData]
    public async Task DeleteAttachmentAdmin_PreservesArchives(
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipherOrgDetails,
        string attachmentId, SutProvider<CiphersController> sutProvider)
    {
        cipherOrgDetails.OrganizationId = organization.Id;
        cipherOrgDetails.Type = CipherType.Login;
        cipherOrgDetails.Data = "{}";
        cipherOrgDetails.Archives = "{\"archived\":true}";
        organization.Type = OrganizationUserType.Owner;

        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherOrgDetails.Id)
            .Returns(cipherOrgDetails);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id)
            .Returns(new List<Cipher> { cipherOrgDetails });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                AllowAdminAccessToAllCollectionItems = true
            });
        sutProvider.GetDependency<ICipherService>()
            .DeleteAttachmentAsync(Arg.Any<CipherDetails>(), attachmentId, userId, true)
            .Returns(new DeleteAttachmentResponseData(cipherOrgDetails));

        await sutProvider.Sut.DeleteAttachmentAdmin(cipherOrgDetails.Id, attachmentId);

        // Cipher_Update writes [Archives] = @Archives, and the CipherDetails copy constructor does not
        // copy Archives, so the controller must carry it across or the column is nulled.
        await sutProvider.GetDependency<ICipherService>()
            .Received(1)
            .DeleteAttachmentAsync(
                Arg.Is<CipherDetails>(c => c.Archives == cipherOrgDetails.Archives),
                attachmentId, userId, true);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    public async Task DeleteAttachmentAdmin_WithLimitItemDeletion_WithoutManagePermission_ThrowsNotFoundException(
        OrganizationUserType organizationUserType, CipherDetails cipherDetails, Guid userId, string attachmentId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        cipherDetails.UserId = null;
        cipherDetails.OrganizationId = organization.Id;
        cipherDetails.Edit = true;
        cipherDetails.Manage = false;

        organization.Type = organizationUserType;

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(cipherDetails.Id)
            .Returns(cipherDetails);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails>
            {
                cipherDetails
            });
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility
            {
                Id = organization.Id,
                LimitItemDeletion = true
            });

        // The admin route skips the service permission check, so this gate is the whole control:
        // it must reject for the same reason the sibling item-delete admin routes do.
        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.DeleteAttachmentAdmin(cipherDetails.Id, attachmentId));

        await sutProvider.GetDependency<ICipherService>()
            .DidNotReceiveWithAnyArgs()
            .DeleteAttachmentAsync(default, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task PutPartial_UpdatesWithoutTheLeaseGate(
        User user, Guid folderId, Guid cipherId, SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);
        var cipherDetails = new CipherDetails
        {
            Id = cipherId,
            UserId = user.Id,
            Type = Core.Vault.Enums.CipherType.SecureNote,
            Data = "{}",
        };
        sutProvider.GetDependency<ICipherRepository>()
            .GetByIdAsync(cipherId, user.Id)
            .Returns(Task.FromResult(cipherDetails));

        // Folder and favorite are per user and leave Data unchanged, so they need no lease.
        await sutProvider.Sut.PutPartial(
            cipherId, new CipherPartialRequestModel { Favorite = true, FolderId = folderId.ToString() });

        await sutProvider.GetDependency<ICipherRepository>()
            .Received(1).UpdatePartialAsync(cipherId, user.Id, folderId, true);
        await sutProvider.GetDependency<ICipherLeaseGate>()
            .DidNotReceiveWithAnyArgs().EnsureCanMutateAsync(default, default!);
    }

    [Theory]
    [BitAutoData(false)]
    [BitAutoData(true)]
    public async Task PostBulkCollections_LeasingGatedCipher_ThrowsAndDoesNotWrite(
        bool removeCollections, Guid userId, Guid organizationId, Guid cipherId, Guid collectionId,
        SutProvider<CiphersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>()
            .GetOrganization(organizationId)
            .Returns(new CurrentContextOrganization { Id = organizationId, Type = OrganizationUserType.User });
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CipherDetails>
            {
                new() { Id = cipherId, OrganizationId = organizationId, Edit = true, ViewPassword = true },
            });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CollectionDetails>
            {
                new() { Id = collectionId, OrganizationId = organizationId, ReadOnly = false },
            });
        sutProvider.GetDependency<ICipherLeaseGate>()
            .EnsureCanMutateManyAsync(userId, Arg.Is<IEnumerable<Cipher>>(c =>
                c.Single().Id == cipherId && c.Single().OrganizationId == organizationId))
            .ThrowsAsync(new NotFoundException());

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostBulkCollections(
            new CipherBulkUpdateCollectionsRequestModel
            {
                OrganizationId = organizationId,
                CipherIds = [cipherId],
                CollectionIds = [collectionId],
                RemoveCollections = removeCollections,
            }));

        await sutProvider.GetDependency<ICollectionCipherRepository>()
            .DidNotReceiveWithAnyArgs().AddCollectionsForManyCiphersAsync(default, default, default);
        await sutProvider.GetDependency<ICollectionCipherRepository>()
            .DidNotReceiveWithAnyArgs().RemoveCollectionsForManyCiphersAsync(default, default, default);
    }

    /// <remarks>
    /// Edit any collection reaches unassigned ciphers, which the member decision reads as not gated.
    /// </remarks>
    [Theory, BitAutoData]
    public async Task PostBulkCollections_CallerCanEditAllCiphers_TakesTheAdminDecision(
        Guid userId, Guid organizationId, Guid cipherId, Guid collectionId,
        CurrentContextOrganization organization, SutProvider<CiphersController> sutProvider)
    {
        organization.Id = organizationId;
        organization.Type = OrganizationUserType.Custom;
        organization.Permissions.EditAnyCollection = true;
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organizationId).Returns(organization);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByOrganizationIdAsync(organizationId)
            .Returns(new List<Cipher> { new() { Id = cipherId, OrganizationId = organizationId } });
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByOrganizationIdAsync(organizationId)
            .Returns(new List<Collection> { new() { Id = collectionId, OrganizationId = organizationId } });
        sutProvider.GetDependency<ICipherLeaseGate>()
            .EnsureCanMutateManyAsAdminAsync(userId, organizationId,
                Arg.Is<IEnumerable<Cipher>>(c => c.Single().Id == cipherId))
            .ThrowsAsync(new NotFoundException());

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostBulkCollections(
            new CipherBulkUpdateCollectionsRequestModel
            {
                OrganizationId = organizationId,
                CipherIds = [cipherId],
                CollectionIds = [collectionId],
            }));

        await sutProvider.GetDependency<ICollectionCipherRepository>()
            .DidNotReceiveWithAnyArgs().AddCollectionsForManyCiphersAsync(default, default, default);
        await sutProvider.GetDependency<ICipherLeaseGate>()
            .DidNotReceiveWithAnyArgs().EnsureCanMutateManyAsync(default, default!);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    [BitAutoData(OrganizationUserType.Custom)]
    public async Task PutAdmin_CipherPersonalToAnotherMember_ThrowsNotFound(
        OrganizationUserType userType, CurrentContextOrganization organization, Guid userId,
        CipherOrganizationDetails cipher, SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, userType, organization, userId, cipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutAdmin(cipher.Id,
            new CipherRequestModel { Type = CipherType.Login, Name = "name", Data = "{}" }));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .SaveAsync(default!, default, default, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task PostPutAdmin_CipherPersonalToAnotherMember_ThrowsNotFound(
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipher,
        SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, OrganizationUserType.Custom, organization, userId, cipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostPutAdmin(cipher.Id,
            new CipherRequestModel { Type = CipherType.Login, Name = "name", Data = "{}" }));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .SaveAsync(default!, default, default, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task PutDeleteAdmin_CipherPersonalToAnotherMember_ThrowsSameNotFoundAsMissingCipher(
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipher,
        SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, OrganizationUserType.Custom, organization, userId, cipher);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutDeleteAdmin(cipher.Id));
        var missingCipherException = await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutDeleteAdmin(Guid.NewGuid()));

        Assert.Equal(missingCipherException.Message, exception.Message);

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs().SoftDeleteAsync(default!, default, default);
    }

    [Theory, BitAutoData]
    public async Task PutRestoreAdmin_CipherPersonalToAnotherMember_ThrowsNotFound(
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipher,
        SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, OrganizationUserType.Custom, organization, userId, cipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutRestoreAdmin(cipher.Id));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs().RestoreAsync(default!, default, default);
    }

    [Theory, BitAutoData]
    public async Task DeleteAdmin_CipherPersonalToAnotherMember_ThrowsNotFound(
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipher,
        SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, OrganizationUserType.Custom, organization, userId, cipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteAdmin(cipher.Id));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs().DeleteAsync(default!, default, default);
    }

    [Theory, BitAutoData]
    public async Task PutDeleteManyAdmin_RequestIncludesCipherPersonalToAnotherMember_ThrowsNotFound(
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipher, Cipher otherCipher,
        SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, OrganizationUserType.Custom, organization, userId, cipher, otherCipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutDeleteManyAdmin(new CipherBulkDeleteRequestModel
        {
            Ids = [otherCipher.Id.ToString(), cipher.Id.ToString()],
            OrganizationId = organization.Id.ToString()
        }));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .SoftDeleteManyAsync(default!, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task PutRestoreManyAdmin_RequestIncludesCipherPersonalToAnotherMember_ThrowsNotFound(
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipher, Cipher otherCipher,
        SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, OrganizationUserType.Custom, organization, userId, cipher, otherCipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PutRestoreManyAdmin(new CipherBulkRestoreRequestModel
        {
            Ids = [otherCipher.Id.ToString(), cipher.Id.ToString()],
            OrganizationId = organization.Id
        }));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .RestoreManyAsync(default!, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task DeleteManyAdmin_RequestIncludesCipherPersonalToAnotherMember_ThrowsNotFound(
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipher, Cipher otherCipher,
        SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, OrganizationUserType.Custom, organization, userId, cipher, otherCipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteManyAdmin(new CipherBulkDeleteRequestModel
        {
            Ids = [otherCipher.Id.ToString(), cipher.Id.ToString()],
            OrganizationId = organization.Id.ToString()
        }));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .DeleteManyAsync(default!, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task PostAttachment_AdminRequest_CipherPersonalToAnotherMember_ThrowsNotFound(
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipher,
        SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, OrganizationUserType.Custom, organization, userId, cipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostAttachment(cipher.Id,
            new AttachmentRequestModel { AdminRequest = true, FileName = "file", Key = "key", FileSize = 1 }));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .CreateAttachmentForDelayedUploadAsync(default!, default!, default!, default, default, default, default);
    }

    [Theory, BitAutoData]
    public async Task PostAttachmentAdmin_CipherPersonalToAnotherMember_ThrowsNotFound(
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipher,
        SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, OrganizationUserType.Custom, organization, userId, cipher);
        var httpContext = new DefaultHttpContext();
        httpContext.Request.ContentType = "multipart/form-data; boundary=boundary";
        sutProvider.Sut.ControllerContext = new ControllerContext { HttpContext = httpContext };

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.PostAttachmentAdmin(cipher.Id.ToString()));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .CreateAttachmentAsync(default!, default!, default!, default!, default, default, default, default);
    }

    [Theory]
    [BitAutoData(OrganizationUserType.Owner)]
    [BitAutoData(OrganizationUserType.Admin)]
    [BitAutoData(OrganizationUserType.Custom)]
    public async Task GetAttachmentDataAdmin_CipherPersonalToAnotherMember_ThrowsNotFoundAndDoesNotIssueUrl(
        OrganizationUserType userType, CurrentContextOrganization organization, Guid userId,
        CipherOrganizationDetails cipher, string attachmentId, SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, userType, organization, userId, cipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.GetAttachmentDataAdmin(cipher.Id, attachmentId));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .GetAttachmentDownloadDataAsync(default!, default!);
    }

    [Theory, BitAutoData]
    public async Task DeleteAttachmentAdmin_CipherPersonalToAnotherMember_ThrowsNotFound(
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails cipher, string attachmentId,
        SutProvider<CiphersController> sutProvider)
    {
        ArrangeAdminCallerWithPersonalCipher(sutProvider, OrganizationUserType.Custom, organization, userId, cipher);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteAttachmentAdmin(cipher.Id, attachmentId));

        await sutProvider.GetDependency<ICipherService>().DidNotReceiveWithAnyArgs()
            .DeleteAttachmentAsync(default!, default!, default, default);
    }

    /// <summary>
    /// Arranges a caller who can edit every organization cipher, and makes <paramref name="personalCipher"/>
    /// personal to another member (it lives only in that member's default "My Items" collection).
    /// </summary>
    private static void ArrangeAdminCallerWithPersonalCipher(
        SutProvider<CiphersController> sutProvider, OrganizationUserType userType,
        CurrentContextOrganization organization, Guid userId, CipherOrganizationDetails personalCipher,
        params Cipher[] otherCiphers)
    {
        organization.Type = userType;
        organization.Permissions.EditAnyCollection = userType == OrganizationUserType.Custom;
        personalCipher.OrganizationId = organization.Id;
        personalCipher.UserId = null;
        personalCipher.Type = CipherType.Login;
        personalCipher.Data = "{}";
        foreach (var cipher in otherCiphers)
        {
            cipher.OrganizationId = organization.Id;
            cipher.UserId = null;
        }

        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs(userId);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(new User { Id = userId });
        sutProvider.GetDependency<ICurrentContext>().GetOrganization(organization.Id).Returns(organization);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>().GetOrganizationAbilityAsync(organization.Id)
            .Returns(new OrganizationAbility { Id = organization.Id, AllowAdminAccessToAllCollectionItems = true });
        sutProvider.GetDependency<ICipherRepository>().GetOrganizationDetailsByIdAsync(personalCipher.Id)
            .Returns(personalCipher);
        sutProvider.GetDependency<ICipherRepository>().GetManyByOrganizationIdAsync(organization.Id)
            .Returns(otherCiphers.Append(personalCipher).ToList());
        sutProvider.GetDependency<IDefaultUserCollectionOwnershipQuery>()
            .AnyCipherIsPersonalToAnotherMemberAsync(userId, Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(personalCipher.Id)))
            .Returns(true);
    }
}
