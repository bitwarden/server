using Bit.Core.Entities;
using Bit.Core.Repositories;
using Bit.Pam.Entities;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Services.Pam.Test.Services;

[SutProviderCustomize]
public class GatingCollectionResolverTests
{
    [Theory, BitAutoData]
    public async Task GetGatingCollectionIdsAsync_EnabledRule_ReturnsItsCollections(
        SutProvider<GatingCollectionResolver> sutProvider, Guid organizationId, Guid ruleId,
        Guid firstCollectionId, Guid secondCollectionId)
    {
        Arrange(sutProvider, organizationId,
            [new AccessRule { Id = ruleId, Enabled = true }],
            [new Collection { Id = firstCollectionId, AccessRuleId = ruleId },
             new Collection { Id = secondCollectionId, AccessRuleId = ruleId }]);

        var result = await sutProvider.Sut.GetGatingCollectionIdsAsync(organizationId);

        Assert.Equal(new HashSet<Guid> { firstCollectionId, secondCollectionId }, result);
    }

    [Theory, BitAutoData]
    public async Task GetGatingCollectionIdsAsync_ExcludesUngovernedAndDisabledRuleCollections(
        SutProvider<GatingCollectionResolver> sutProvider, Guid organizationId, Guid enabledRuleId,
        Guid disabledRuleId, Guid gatedCollectionId, Guid disabledCollectionId, Guid plainCollectionId)
    {
        Arrange(sutProvider, organizationId,
            [new AccessRule { Id = enabledRuleId, Enabled = true }, new AccessRule { Id = disabledRuleId, Enabled = false }],
            [new Collection { Id = gatedCollectionId, AccessRuleId = enabledRuleId },
             new Collection { Id = disabledCollectionId, AccessRuleId = disabledRuleId },
             new Collection { Id = plainCollectionId, AccessRuleId = null }]);

        var result = await sutProvider.Sut.GetGatingCollectionIdsAsync(organizationId);

        Assert.Equal(new HashSet<Guid> { gatedCollectionId }, result);
    }

    [Theory, BitAutoData]
    public async Task GetGatingCollectionIdsAsync_NoEnabledRules_ReturnsEmptyWithoutReadingCollections(
        SutProvider<GatingCollectionResolver> sutProvider, Guid organizationId, Guid ruleId)
    {
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetManyByOrganizationIdAsync(organizationId)
            .Returns(new List<AccessRule> { new() { Id = ruleId, Enabled = false } });

        var result = await sutProvider.Sut.GetGatingCollectionIdsAsync(organizationId);

        Assert.Empty(result);
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByOrganizationIdAsync(default);
    }

    private static void Arrange(SutProvider<GatingCollectionResolver> sutProvider, Guid organizationId,
        List<AccessRule> rules, List<Collection> collections)
    {
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetManyByOrganizationIdAsync(organizationId).Returns(rules);
        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByOrganizationIdAsync(organizationId).Returns(collections);
    }

    [Theory, BitAutoData]
    public async Task GetCipherGatingAsync_EveryCollectionGated_IsGated(
        SutProvider<GatingCollectionResolver> sutProvider, Guid organizationId, Guid cipherId,
        Guid firstCollectionId, Guid secondCollectionId)
    {
        CipherGates(sutProvider, organizationId, cipherId, (firstCollectionId, true), (secondCollectionId, true));

        var gating = await sutProvider.Sut.GetCipherGatingAsync(organizationId, cipherId);

        Assert.True(gating.IsGated);
        Assert.Equal([firstCollectionId, secondCollectionId], gating.CollectionIds);
    }

    [Theory, BitAutoData]
    public async Task GetCipherGatingAsync_AlsoInAnUngatedCollection_IsNotGated(
        SutProvider<GatingCollectionResolver> sutProvider, Guid organizationId, Guid cipherId,
        Guid gatedCollectionId, Guid plainCollectionId)
    {
        CipherGates(sutProvider, organizationId, cipherId, (gatedCollectionId, true), (plainCollectionId, false));

        var gating = await sutProvider.Sut.GetCipherGatingAsync(organizationId, cipherId);

        Assert.False(gating.IsGated);
        Assert.Equal([gatedCollectionId, plainCollectionId], gating.CollectionIds);
    }

    [Theory, BitAutoData]
    public async Task GetCipherGatingAsync_InNoCollection_IsNotGated(
        SutProvider<GatingCollectionResolver> sutProvider, Guid organizationId, Guid cipherId)
    {
        CipherGates(sutProvider, organizationId, cipherId);

        var gating = await sutProvider.Sut.GetCipherGatingAsync(organizationId, cipherId);

        Assert.False(gating.IsGated);
        Assert.Empty(gating.CollectionIds);
    }

    [Theory, BitAutoData]
    public async Task GetCipherGatingAsync_ReadsOnlyTheCiphersOwnCollections(
        SutProvider<GatingCollectionResolver> sutProvider, Guid organizationId, Guid cipherId, Guid collectionId)
    {
        CipherGates(sutProvider, organizationId, cipherId, (collectionId, true));

        await sutProvider.Sut.GetCipherGatingAsync(organizationId, cipherId);

        await sutProvider.GetDependency<IAccessRuleRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByOrganizationIdAsync(default);
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByOrganizationIdAsync(default);
    }

    private static void CipherGates(SutProvider<GatingCollectionResolver> sutProvider, Guid organizationId,
        Guid cipherId, params (Guid CollectionId, bool Gated)[] collections) =>
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetCollectionGatesByCipherIdAsync(organizationId, cipherId)
            .Returns(collections
                .Select(c => new CipherCollectionGate { CollectionId = c.CollectionId, HasEnabledAccessRule = c.Gated })
                .ToList());
}
