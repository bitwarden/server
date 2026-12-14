using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Vault.Queries;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Vault.Queries;

[SutProviderCustomize]
public class DefaultUserCollectionOwnershipQueryTests
{
    [Theory, BitAutoData]
    public async Task GetOwnedDefaultCollectionIdsAsync_ReturnsOnlyDefaultCollections(
        SutProvider<DefaultUserCollectionOwnershipQuery> sutProvider, Guid userId, Guid defaultId, Guid sharedId)
    {
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(new List<CollectionDetails>
            {
                new() { Id = defaultId, Type = CollectionType.DefaultUserCollection },
                new() { Id = sharedId, Type = CollectionType.SharedCollection }
            });

        var result = await sutProvider.Sut.GetOwnedDefaultCollectionIdsAsync(userId);

        Assert.Equal([defaultId], result);
    }

    [Theory, BitAutoData]
    public async Task AnyCipherIsPersonalToAnotherMemberAsync_CipherOnlyInAnotherMembersDefaultCollection_ReturnsTrue(
        SutProvider<DefaultUserCollectionOwnershipQuery> sutProvider, Guid userId, Guid cipherId, Guid foreignDefaultId)
    {
        Arrange(sutProvider, userId, ownedDefaultIds: [],
            (cipherId, foreignDefaultId, CollectionType.DefaultUserCollection));

        Assert.True(await sutProvider.Sut.AnyCipherIsPersonalToAnotherMemberAsync(userId, [cipherId]));
    }

    [Theory, BitAutoData]
    public async Task AnyCipherIsPersonalToAnotherMemberAsync_CipherInOwnDefaultCollection_ReturnsFalse(
        SutProvider<DefaultUserCollectionOwnershipQuery> sutProvider, Guid userId, Guid cipherId, Guid ownDefaultId)
    {
        Arrange(sutProvider, userId, ownedDefaultIds: [ownDefaultId],
            (cipherId, ownDefaultId, CollectionType.DefaultUserCollection));

        Assert.False(await sutProvider.Sut.AnyCipherIsPersonalToAnotherMemberAsync(userId, [cipherId]));
    }

    [Theory, BitAutoData]
    public async Task AnyCipherIsPersonalToAnotherMemberAsync_CipherAlsoInSharedCollection_ReturnsFalseWithoutOwnershipLookup(
        SutProvider<DefaultUserCollectionOwnershipQuery> sutProvider, Guid userId, Guid cipherId, Guid foreignDefaultId, Guid sharedId)
    {
        Arrange(sutProvider, userId, ownedDefaultIds: [],
            (cipherId, foreignDefaultId, CollectionType.DefaultUserCollection),
            (cipherId, sharedId, CollectionType.SharedCollection));

        Assert.False(await sutProvider.Sut.AnyCipherIsPersonalToAnotherMemberAsync(userId, [cipherId]));
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().GetManyByUserIdAsync(default);
    }

    [Theory, BitAutoData]
    public async Task AnyCipherIsPersonalToAnotherMemberAsync_CipherInNoCollection_ReturnsFalseWithoutCollectionLookup(
        SutProvider<DefaultUserCollectionOwnershipQuery> sutProvider, Guid userId, Guid cipherId)
    {
        Arrange(sutProvider, userId, ownedDefaultIds: []);

        Assert.False(await sutProvider.Sut.AnyCipherIsPersonalToAnotherMemberAsync(userId, [cipherId]));
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs().GetManyByManyIdsAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task AnyCipherIsPersonalToAnotherMemberAsync_OnePersonalCipherAmongMany_ReturnsTrueWithOneLookupPerRepository(
        SutProvider<DefaultUserCollectionOwnershipQuery> sutProvider, Guid userId,
        Guid sharedCipherId, Guid ownCipherId, Guid foreignCipherId,
        Guid sharedId, Guid ownDefaultId, Guid foreignDefaultId)
    {
        Arrange(sutProvider, userId, ownedDefaultIds: [ownDefaultId],
            (sharedCipherId, sharedId, CollectionType.SharedCollection),
            (ownCipherId, ownDefaultId, CollectionType.DefaultUserCollection),
            (foreignCipherId, foreignDefaultId, CollectionType.DefaultUserCollection));

        Assert.True(await sutProvider.Sut.AnyCipherIsPersonalToAnotherMemberAsync(
            userId, [sharedCipherId, ownCipherId, foreignCipherId]));

        await sutProvider.GetDependency<ICollectionCipherRepository>().ReceivedWithAnyArgs(1).GetManyByCipherIdsAsync(default!);
        await sutProvider.GetDependency<ICollectionRepository>().ReceivedWithAnyArgs(1).GetManyByManyIdsAsync(default!);
        await sutProvider.GetDependency<ICollectionRepository>().ReceivedWithAnyArgs(1).GetManyByUserIdAsync(default);
    }

    private static void Arrange(
        SutProvider<DefaultUserCollectionOwnershipQuery> sutProvider,
        Guid userId,
        Guid[] ownedDefaultIds,
        params (Guid CipherId, Guid CollectionId, CollectionType Type)[] memberships)
    {
        sutProvider.GetDependency<ICollectionCipherRepository>()
            .GetManyByCipherIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(memberships.Select(m => new CollectionCipher { CipherId = m.CipherId, CollectionId = m.CollectionId }).ToList());
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(memberships.Select(m => new Collection { Id = m.CollectionId, Type = m.Type }).ToList());
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByUserIdAsync(userId)
            .Returns(ownedDefaultIds
                .Select(id => new CollectionDetails { Id = id, Type = CollectionType.DefaultUserCollection })
                .ToList());
    }
}
