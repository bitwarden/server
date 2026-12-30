using Bit.Core.Entities;
using Bit.Core.Test.AutoFixture.CipherFixtures;
using Bit.Core.Vault.Commands;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Repositories;
using Bit.Core.Vault.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Vault.Commands;

[UserCipherCustomize]
[SutProviderCustomize]
public class ArchiveCiphersCommandTest
{
    [Theory]
    [BitAutoData(true, 1, 1, 1)]
    [BitAutoData(false, 1, 0, 1)]
    [BitAutoData(false, 1, 0, 1)]
    [BitAutoData(true, 1, 0, 1)]
    public async Task ArchiveManyAsync_Works(
        bool hasOrganizationId,
        int cipherRepoCalls, int resultCountFromQuery, int pushNotificationsCalls,
        SutProvider<ArchiveCiphersCommand> sutProvider, CipherDetails cipher, User user)
    {
        cipher.OrganizationId = hasOrganizationId ? Guid.NewGuid() : null;

        var cipherList = new List<CipherDetails> { cipher };

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(user.Id).Returns(cipherList);

        // Act
        await sutProvider.Sut.ArchiveManyAsync([cipher.Id], user.Id);

        // Assert
        await sutProvider.GetDependency<ICipherRepository>().Received(cipherRepoCalls).ArchiveAsync(
            Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == resultCountFromQuery
                                             && ids.Count() >= 1
                ? true
                : ids.All(id => cipherList.Contains(cipher))),
            user.Id);
        await sutProvider.GetDependency<ICipherSyncPushService>().Received(pushNotificationsCalls)
            .PushSyncCipherUserFieldsAsync(user.Id, Arg.Any<IReadOnlyCollection<CipherDetails>>(), true);
    }

    [Theory]
    [BitAutoData]
    public async Task ArchiveManyAsync_SetsArchivedDateOnReturnedCiphers(
        SutProvider<ArchiveCiphersCommand> sutProvider,
        CipherDetails cipher,
        User user)
    {
        // Allow organization cipher to be archived in this test
        cipher.OrganizationId = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(new List<CipherDetails> { cipher });

        var originalRevisionDate = cipher.RevisionDate;
        var repoArchiveDate = DateTime.UtcNow;

        sutProvider.GetDependency<ICipherRepository>()
            .ArchiveAsync(Arg.Any<IEnumerable<Guid>>(), user.Id)
            .Returns(repoArchiveDate);

        // Act
        var result = await sutProvider.Sut.ArchiveManyAsync(new[] { cipher.Id }, user.Id);

        // Assert
        var archivedCipher = Assert.Single(result);
        Assert.Equal(originalRevisionDate, archivedCipher.RevisionDate);
        Assert.Equal(repoArchiveDate, archivedCipher.ArchivedDate);
    }

    [Theory]
    [BitAutoData]
    public async Task ArchiveManyAsync_PushesUserFieldsForArchivedCiphers(
        SutProvider<ArchiveCiphersCommand> sutProvider,
        CipherDetails cipher,
        User user)
    {
        cipher.ArchivedDate = null;

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(new List<CipherDetails> { cipher });

        var repoRevisionDate = DateTime.UtcNow;
        sutProvider.GetDependency<ICipherRepository>()
            .ArchiveAsync(Arg.Any<IEnumerable<Guid>>(), user.Id)
            .Returns(repoRevisionDate);

        await sutProvider.Sut.ArchiveManyAsync([cipher.Id], user.Id);

        await sutProvider.GetDependency<ICipherSyncPushService>().Received(1)
            .PushSyncCipherUserFieldsAsync(user.Id,
                Arg.Is<IReadOnlyCollection<CipherDetails>>(c =>
                    c.Count == 1 && c.Single().Id == cipher.Id && c.Single().ArchivedDate == repoRevisionDate),
                true);
    }
}
