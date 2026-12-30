using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Repositories;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Governance.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Services;

[SutProviderCustomize]
public class GovernanceInventoryLoaderTests
{
    private static readonly DateTime _deletedDate = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);

    private static SutProvider<GovernanceInventoryLoader> Setup(
        Guid organizationId, Collection[] collections, CollectionCipher[] collectionCiphers, Cipher[] ciphers)
    {
        var sutProvider = new SutProvider<GovernanceInventoryLoader>().Create();
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByOrganizationIdAsync(organizationId).Returns(collections);
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetManyDetailsByOrganizationIdAsync(organizationId)
            .Returns([Rule(10, true, 1), Rule(11, false, 2)]);
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetManyByOrganizationIdAsync(organizationId).Returns(collectionCiphers);
        sutProvider.GetDependency<ICipherRepository>()
            .GetManyByOrganizationIdAsync(organizationId).Returns(ciphers);
        return sutProvider;
    }

    private static Collection Collection(byte id, CollectionType type = CollectionType.SharedCollection) =>
        new() { Id = Id(id), Type = type };

    private static CollectionCipher Link(byte cipher, byte collection) =>
        new() { CipherId = Id(cipher), CollectionId = Id(collection) };

    private static Cipher Item(byte id, DateTime? deleted = null) => new() { Id = Id(id), DeletedDate = deleted };

    [Theory, BitAutoData]
    public async Task LoadAsync_KeepsOnlySharedCollections_AndEveryRule(Guid organizationId)
    {
        var sutProvider = Setup(organizationId,
            [Collection(1), Collection(2), Collection(3, CollectionType.DefaultUserCollection)], [], []);

        var inventory = await sutProvider.Sut.LoadAsync(organizationId);

        Assert.Equal([Id(1), Id(2)], inventory.SharedCollectionIds.OrderBy(i => i));
        Assert.Equal([Id(10), Id(11)], inventory.Rules.Select(r => r.Id).OrderBy(i => i));
    }

    [Theory, BitAutoData]
    public async Task LoadAsync_KeepsDefaultUserCollectionsAmongAnItemsCollections(Guid organizationId)
    {
        var sutProvider = Setup(organizationId,
            [Collection(1), Collection(3, CollectionType.DefaultUserCollection)],
            [Link(100, 1), Link(100, 3)],
            [Item(100)]);

        var inventory = await sutProvider.Sut.LoadAsync(organizationId);

        Assert.Equal([Id(1), Id(3)], inventory.CollectionIdsByCipherId[Id(100)].OrderBy(i => i));
    }

    [Theory, BitAutoData]
    public async Task LoadAsync_GroupsDistinctCollectionsByItem_AndKeepsUnassignedItemsWithNoCollections(
        Guid organizationId)
    {
        var sutProvider = Setup(organizationId,
            [Collection(1), Collection(2)],
            [Link(100, 1), Link(100, 2), Link(100, 2), Link(101, 1)],
            [Item(100), Item(101), Item(102)]);

        var inventory = await sutProvider.Sut.LoadAsync(organizationId);

        Assert.Equal(3, inventory.CollectionIdsByCipherId.Count);
        Assert.Equal([Id(1), Id(2)], inventory.CollectionIdsByCipherId[Id(100)].OrderBy(i => i));
        Assert.Equal([Id(1)], inventory.CollectionIdsByCipherId[Id(101)]);
        Assert.Empty(inventory.CollectionIdsByCipherId[Id(102)]);
    }

    [Theory, BitAutoData]
    public async Task LoadAsync_ExcludesTrashedItems_EvenThoughTheirCollectionLinksRemain(Guid organizationId)
    {
        var sutProvider = Setup(organizationId,
            [Collection(1)],
            [Link(100, 1), Link(101, 1)],
            [Item(100), Item(101, deleted: _deletedDate)]);

        var inventory = await sutProvider.Sut.LoadAsync(organizationId);

        Assert.Equal([Id(100)], inventory.CollectionIdsByCipherId.Keys);
    }

    [Theory, BitAutoData]
    public async Task LoadAsync_IssuesOneSetBasedReadPerSource(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, [Collection(1)], [Link(100, 1)], [Item(100)]);

        await sutProvider.Sut.LoadAsync(organizationId);

        await sutProvider.GetDependency<ICollectionRepository>().Received(1).GetManyByOrganizationIdAsync(organizationId);
        await sutProvider.GetDependency<IAccessRuleRepository>().Received(1).GetManyDetailsByOrganizationIdAsync(organizationId);
        await sutProvider.GetDependency<ICollectionCipherRepository>().Received(1).GetManyByOrganizationIdAsync(organizationId);
        await sutProvider.GetDependency<ICipherRepository>().Received(1).GetManyByOrganizationIdAsync(organizationId);
    }
}
