using Bit.Api.KeyManagement.Validators;
using Bit.Api.Vault.Models.Request;
using Bit.Core.Entities;
using Bit.Core.KeyManagement.Exceptions;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.KeyManagement.Validators;

[SutProviderCustomize]
public class FolderRotationValidatorTests
{
    [Theory]
    [BitAutoData]
    public async Task ValidateAsync_MissingFolder_Throws(SutProvider<FolderRotationValidator> sutProvider, User user,
        IEnumerable<FolderWithIdRequestModel> folders)
    {
        var userFolders = folders.Select(f => new Folder { Id = f.Id!.Value, UserId = user.Id }).ToList();
        userFolders.Add(new Folder { Id = Guid.NewGuid(), Name = "Missing Folder" });
        sutProvider.GetDependency<IFolderRepository>().GetManyByUserIdAsync(user.Id).Returns(userFolders);

        var exception = await Assert.ThrowsAsync<AccountKeyRotationException>(async () =>
            await sutProvider.Sut.ValidateAsync(user, folders));
        Assert.Equal(AccountKeyRotationFailureReason.MissingFolder, exception.Reason);
    }

    [Theory]
    [BitAutoData]
    public async Task ValidateAsync_FolderDoesNotBelongToUser_NotReturned(
        SutProvider<FolderRotationValidator> sutProvider, User user, IEnumerable<FolderWithIdRequestModel> folders)
    {
        var userFolders = folders.Select(f => new Folder { Id = f.Id!.Value, UserId = user.Id }).ToList();
        userFolders.RemoveAt(0);
        sutProvider.GetDependency<IFolderRepository>().GetManyByUserIdAsync(user.Id).Returns(userFolders);

        var result = await sutProvider.Sut.ValidateAsync(user, folders);

        Assert.DoesNotContain(result, c => c.Id == folders.First().Id);
    }

    [Theory]
    [BitAutoData]
    public async Task ValidateAsync_ExistingIconMissingFromRequest_Throws(
        SutProvider<FolderRotationValidator> sutProvider, User user, Folder existing)
    {
        existing.Icon = "old ciphertext";
        sutProvider.GetDependency<IFolderRepository>().GetManyByUserIdAsync(user.Id).Returns([existing]);
        var request = new FolderWithIdRequestModel { Id = existing.Id, Name = "new name ciphertext" };

        await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.ValidateAsync(user, [request]));
    }

    [Theory]
    [BitAutoData]
    public async Task ValidateAsync_ExistingIconReencrypted_GetsReplaced(
        SutProvider<FolderRotationValidator> sutProvider, User user, Folder existing)
    {
        existing.Icon = "old ciphertext";
        sutProvider.GetDependency<IFolderRepository>().GetManyByUserIdAsync(user.Id).Returns([existing]);
        var request = new FolderWithIdRequestModel
        {
            Id = existing.Id,
            Name = "new name ciphertext",
            Icon = "new icon ciphertext"
        };

        var rotated = Assert.Single(await sutProvider.Sut.ValidateAsync(user, [request]));

        Assert.Equal(request.Icon, rotated.Icon);
    }

    [Theory, BitAutoData]
    public async Task ValidateAsync_SentFoldersAreEmptyButDatabaseFoldersAreNot_Throws(
        SutProvider<FolderRotationValidator> sutProvider, User user, IEnumerable<FolderWithIdRequestModel> folders)
    {
        var userFolders = folders.Select(f => new Folder { Id = f.Id!.Value, UserId = user.Id }).ToList();
        sutProvider.GetDependency<IFolderRepository>().GetManyByUserIdAsync(user.Id).Returns(userFolders);

        var exception = await Assert.ThrowsAsync<AccountKeyRotationException>(async () =>
            await sutProvider.Sut.ValidateAsync(user, Enumerable.Empty<FolderWithIdRequestModel>()));
        Assert.Equal(AccountKeyRotationFailureReason.MissingFolder, exception.Reason);
    }
}
