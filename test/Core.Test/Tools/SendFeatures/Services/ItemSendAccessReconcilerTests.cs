using System.Text.Json;
using Bit.Core.Entities;
using Bit.Core.Repositories;
using Bit.Core.Tools.Entities;
using Bit.Core.Tools.Enums;
using Bit.Core.Tools.Models.Data;
using Bit.Core.Tools.Repositories;
using Bit.Core.Tools.SendFeatures.Commands.Interfaces;
using Bit.Core.Tools.SendFeatures.Services;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Tools.SendFeatures.Services;

[SutProviderCustomize]
public class ItemSendAccessReconcilerTests
{
    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_OwnerLostViewPassword_DeletesSend(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId, Guid cipherId)
    {
        var send = ItemSend(userId, cipherId);
        var sendCommand = ArrangeUserSends(sutProvider, userId, send);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId)
            .Returns(OrgCipher(cipherId, edit: true, viewPassword: false));

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userId });

        await sendCommand.Received(1).DeleteSendAsync(send);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_OwnerLostEdit_DeletesSend(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId, Guid cipherId)
    {
        var send = ItemSend(userId, cipherId);
        var sendCommand = ArrangeUserSends(sutProvider, userId, send);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId)
            .Returns(OrgCipher(cipherId, edit: false, viewPassword: true));

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userId });

        await sendCommand.Received(1).DeleteSendAsync(send);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_OwnerNoLongerHasCipher_DeletesSend(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId, Guid cipherId)
    {
        var send = ItemSend(userId, cipherId);
        var sendCommand = ArrangeUserSends(sutProvider, userId, send);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId).Returns((CipherDetails)null);

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userId });

        await sendCommand.Received(1).DeleteSendAsync(send);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_OwnerKeepsEditAndViewPassword_KeepsSend(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId, Guid cipherId)
    {
        var send = ItemSend(userId, cipherId);
        var sendCommand = ArrangeUserSends(sutProvider, userId, send);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId)
            .Returns(OrgCipher(cipherId, edit: true, viewPassword: true));

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userId });

        await sendCommand.DidNotReceiveWithAnyArgs().DeleteSendAsync(default);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_CipherOwnedByOwner_KeepsSend(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId, Guid cipherId)
    {
        var send = ItemSend(userId, cipherId);
        var sendCommand = ArrangeUserSends(sutProvider, userId, send);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId)
            .Returns(new CipherDetails { Id = cipherId, UserId = userId, Type = CipherType.Login });

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userId });

        await sendCommand.DidNotReceiveWithAnyArgs().DeleteSendAsync(default);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_CipherArchivedForOwner_KeepsSend(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId, Guid cipherId)
    {
        var send = ItemSend(userId, cipherId);
        var sendCommand = ArrangeUserSends(sutProvider, userId, send);
        var cipher = OrgCipher(cipherId, edit: true, viewPassword: true);
        cipher.ArchivedDate = DateTime.UtcNow;
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId).Returns(cipher);

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userId });

        await sendCommand.DidNotReceiveWithAnyArgs().DeleteSendAsync(default);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_NonItemSends_AreSkipped(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId, Guid cipherId)
    {
        var textSend = ItemSend(userId, cipherId);
        textSend.Type = SendType.Text;
        var sendCommand = ArrangeUserSends(sutProvider, userId, textSend);

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userId });

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().GetByIdAsync(default, default);
        await sendCommand.DidNotReceiveWithAnyArgs().DeleteSendAsync(default);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_ItemSendWithoutItemId_IsSkipped(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId)
    {
        var send = ItemSend(userId, cipherId: null);
        var sendCommand = ArrangeUserSends(sutProvider, userId, send);

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userId });

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().GetByIdAsync(default, default);
        await sendCommand.DidNotReceiveWithAnyArgs().DeleteSendAsync(default);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_MalformedData_IsSkipped(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId)
    {
        var send = ItemSend(userId, cipherId: null);
        send.Data = "{not valid json";
        var sendCommand = ArrangeUserSends(sutProvider, userId, send);

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userId });

        await sutProvider.GetDependency<ICipherRepository>().DidNotReceiveWithAnyArgs().GetByIdAsync(default, default);
        await sendCommand.DidNotReceiveWithAnyArgs().DeleteSendAsync(default);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_CipherIdColumnIsIgnored_ReadsItemIdFromData(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId, Guid cipherId)
    {
        // The column is unset, so the cipher must come from Data for the owner to be checked and the Send deleted.
        var send = ItemSend(userId, cipherId);
        send.CipherId = null;
        var sendCommand = ArrangeUserSends(sutProvider, userId, send);
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId).Returns((CipherDetails)null);

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userId });

        await sutProvider.GetDependency<ICipherRepository>().Received(1).GetByIdAsync(cipherId, userId);
        await sendCommand.Received(1).DeleteSendAsync(send);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_MultipleUsers_LoadsAllSendsInOneCall(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid cipherId)
    {
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var sendA = ItemSend(userA, cipherId);
        var sendB = ItemSend(userB, cipherId);
        var sendCommand = ArrangeSendCommand(sutProvider);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyItemSendsByUserIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Send> { sendA, sendB });
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userA).Returns(OrgCipher(cipherId, edit: false, viewPassword: true));
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userB).Returns(OrgCipher(cipherId, edit: true, viewPassword: true));

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userA, userB });

        await sutProvider.GetDependency<ISendRepository>().Received(1)
            .GetManyItemSendsByUserIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(new[] { userA, userB })));
        await sendCommand.Received(1).DeleteSendAsync(sendA);
        await sendCommand.DidNotReceive().DeleteSendAsync(sendB);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForUsersAsync_DuplicateUserIds_RequestsEachUserOnce(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId)
    {
        ArrangeSendCommand(sutProvider);

        await sutProvider.Sut.ReconcileForUsersAsync(new[] { userId, userId });

        await sutProvider.GetDependency<ISendRepository>().Received(1)
            .GetManyItemSendsByUserIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(new[] { userId })));
    }

    [Theory, BitAutoData]
    public async Task ReconcileAllAsync_PagesThroughAllSendsAndCountsDeletions(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid cipherId)
    {
        // Two full pages of size 2 followed by an empty page. userB's Sends lose ViewPassword, so they are deleted.
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var first = ItemSend(userA, cipherId);
        var second = ItemSend(userB, cipherId);
        var third = ItemSend(userA, cipherId);
        var fourth = ItemSend(userB, cipherId);

        var commands = ArrangeSendCommand(sutProvider);
        var repository = sutProvider.GetDependency<ISendRepository>();
        repository.GetManyItemSendsPageAsync(null, 2).Returns(new List<Send> { first, second });
        repository.GetManyItemSendsPageAsync(second.Id, 2).Returns(new List<Send> { third, fourth });
        repository.GetManyItemSendsPageAsync(fourth.Id, 2).Returns(new List<Send>());

        var cipherRepository = sutProvider.GetDependency<ICipherRepository>();
        cipherRepository.GetByIdAsync(cipherId, userA).Returns(OrgCipher(cipherId, edit: true, viewPassword: true));
        cipherRepository.GetByIdAsync(cipherId, userB).Returns(OrgCipher(cipherId, edit: true, viewPassword: false));

        var deleted = await sutProvider.Sut.ReconcileAllAsync(batchSize: 2);

        Assert.Equal(2, deleted);
        await repository.Received(1).GetManyItemSendsPageAsync(null, 2);
        await repository.Received(1).GetManyItemSendsPageAsync(second.Id, 2);
        await repository.Received(1).GetManyItemSendsPageAsync(fourth.Id, 2);
        await commands.Received(1).DeleteSendAsync(second);
        await commands.Received(1).DeleteSendAsync(fourth);
    }

    [Theory, BitAutoData]
    public async Task ReconcileForOrganizationUsersAsync_ResolvesUserIdsAndReconciles(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId, Guid organizationUserId, Guid cipherId)
    {
        var send = ItemSend(userId, cipherId);
        var sendCommand = ArrangeUserSends(sutProvider, userId, send);
        sutProvider.GetDependency<IOrganizationUserRepository>().GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<OrganizationUser> { new() { Id = organizationUserId, UserId = userId } });
        sutProvider.GetDependency<ICipherRepository>().GetByIdAsync(cipherId, userId).Returns((CipherDetails)null);

        await sutProvider.Sut.ReconcileForOrganizationUsersAsync(new[] { organizationUserId });

        await sendCommand.Received(1).DeleteSendAsync(send);
    }

    [Theory, BitAutoData]
    public async Task GetUserIdsInOrganizationAsync_ExcludesMembersWithoutUser(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid organizationId, Guid userId)
    {
        sutProvider.GetDependency<IOrganizationUserRepository>().GetManyByOrganizationAsync(organizationId, null)
            .Returns(new List<OrganizationUser>
            {
                new() { OrganizationId = organizationId, UserId = userId },
                new() { OrganizationId = organizationId, UserId = null },
            });

        var result = await sutProvider.Sut.GetUserIdsInOrganizationAsync(organizationId);

        Assert.Equal(new[] { userId }, result);
    }

    [Theory, BitAutoData]
    public async Task GetUserIdsWithCipherAccessAsync_CipherInNoCollections_ReturnsEmpty(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid cipherId)
    {
        var repository = sutProvider.GetDependency<ICollectionCipherRepository>();
        repository.GetManyByCipherIdsAsync(Arg.Any<IEnumerable<Guid>>()).Returns(new List<CollectionCipher>());

        var result = await sutProvider.Sut.GetUserIdsWithCipherAccessAsync(new[] { cipherId });

        Assert.Empty(result);
        await repository.DidNotReceiveWithAnyArgs().GetUserIdsByCollectionIdsAsync(default);
    }

    [Theory, BitAutoData]
    public async Task GetUserIdsWithCipherAccessAsync_ReturnsUsersOfEveryContainingCollection(
        SutProvider<ItemSendAccessReconciler> sutProvider, Guid cipherId, Guid collectionA, Guid collectionB, Guid userId)
    {
        var repository = sutProvider.GetDependency<ICollectionCipherRepository>();
        repository.GetManyByCipherIdsAsync(Arg.Any<IEnumerable<Guid>>()).Returns(new List<CollectionCipher>
        {
            new() { CipherId = cipherId, CollectionId = collectionA },
            new() { CipherId = cipherId, CollectionId = collectionB },
        });
        repository.GetUserIdsByCollectionIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(new[] { collectionA, collectionB })))
            .Returns(new List<Guid> { userId });

        var result = await sutProvider.Sut.GetUserIdsWithCipherAccessAsync(new[] { cipherId });

        Assert.Equal(new[] { userId }, result);
    }

    private static INonAnonymousSendCommand ArrangeUserSends(SutProvider<ItemSendAccessReconciler> sutProvider, Guid userId, params Send[] sends)
    {
        sutProvider.GetDependency<ISendRepository>()
            .GetManyItemSendsByUserIdsAsync(Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(userId)))
            .Returns(sends.ToList());
        return ArrangeSendCommand(sutProvider);
    }

    // The reconciler resolves the send command from a scope, so the scope must hand back the mocked command.
    private static INonAnonymousSendCommand ArrangeSendCommand(SutProvider<ItemSendAccessReconciler> sutProvider)
    {
        var sendCommand = Substitute.For<INonAnonymousSendCommand>();
        var serviceProvider = Substitute.For<IServiceProvider>();
        serviceProvider.GetService(typeof(INonAnonymousSendCommand)).Returns(sendCommand);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(serviceProvider);
        sutProvider.GetDependency<IServiceScopeFactory>().CreateScope().Returns(scope);
        return sendCommand;
    }

    // Mirrors what the server stores: the item id lives in Data's metadata, and the CipherId column is not set.
    private static Send ItemSend(Guid? userId, Guid? cipherId) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Type = SendType.Item,
        Data = cipherId.HasValue
            ? JsonSerializer.Serialize(new SendItemData { Metadata = new SendItemMetadata { ItemId = cipherId.Value } })
            : null,
    };

    private static CipherDetails OrgCipher(Guid cipherId, bool edit, bool viewPassword) => new()
    {
        Id = cipherId,
        UserId = null,
        OrganizationId = Guid.NewGuid(),
        Type = CipherType.Login,
        Edit = edit,
        ViewPassword = viewPassword,
    };
}
