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
public class UnarchiveCiphersCommandTest
{
    [Theory]
    [BitAutoData(true, 1, 1, 1)]
    [BitAutoData(false, 1, 0, 1)]
    [BitAutoData(false, 1, 0, 1)]
    [BitAutoData(true, 1, 1, 1)]
    public async Task UnarchiveAsync_Works(
        bool hasOrganizationId,
        int cipherRepoCalls, int resultCountFromQuery, int pushNotificationsCalls,
        SutProvider<UnarchiveCiphersCommand> sutProvider, CipherDetails cipher, User user)
    {
        cipher.OrganizationId = hasOrganizationId ? Guid.NewGuid() : null;

        var cipherList = new List<CipherDetails> { cipher };

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(user.Id).Returns(cipherList);

        // Act
        await sutProvider.Sut.UnarchiveManyAsync([cipher.Id], user.Id);

        // Assert
        await sutProvider.GetDependency<ICipherRepository>().Received(cipherRepoCalls).UnarchiveAsync(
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
    public async Task UnarchiveAsync_ClearsArchivedDateOnReturnedCiphers(
        SutProvider<UnarchiveCiphersCommand> sutProvider,
        CipherDetails cipher,
        User user)
    {
        cipher.OrganizationId = null;
        cipher.ArchivedDate = DateTime.UtcNow;

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(new List<CipherDetails> { cipher });

        var originalRevisionDate = cipher.RevisionDate;
        var repoUnarchiveDate = DateTime.UtcNow.AddMinutes(1);

        sutProvider.GetDependency<ICipherRepository>()
            .UnarchiveAsync(Arg.Any<IEnumerable<Guid>>(), user.Id)
            .Returns(repoUnarchiveDate);

        // Act
        var result = await sutProvider.Sut.UnarchiveManyAsync(new[] { cipher.Id }, user.Id);

        // Assert
        var unarchivedCipher = Assert.Single(result);
        Assert.Equal(originalRevisionDate, unarchivedCipher.RevisionDate);
        Assert.Null(unarchivedCipher.ArchivedDate);
    }

    [Theory]
    [BitAutoData]
    public async Task UnarchiveManyAsync_PushesUserFieldsForUnarchivedCiphers(
        SutProvider<UnarchiveCiphersCommand> sutProvider,
        CipherDetails cipher,
        User user)
    {
        cipher.ArchivedDate = DateTime.UtcNow;

        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(new List<CipherDetails> { cipher });

        await sutProvider.Sut.UnarchiveManyAsync([cipher.Id], user.Id);

        await sutProvider.GetDependency<ICipherSyncPushService>().Received(1)
            .PushSyncCipherUserFieldsAsync(user.Id,
                Arg.Is<IReadOnlyCollection<CipherDetails>>(c =>
                    c.Count == 1 && c.Single().Id == cipher.Id && c.Single().ArchivedDate == null),
                true);
    }
}
