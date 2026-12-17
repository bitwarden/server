using Bit.Commercial.Core.SecretsManager.Commands.TrustPolicies;
using Bit.Core.Exceptions;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Commercial.Core.Test.SecretsManager.Commands.TrustPolicies;

[SutProviderCustomize]
public class DeleteServiceAccountTrustPolicyCommandTests
{
    [Theory, BitAutoData]
    public async Task DeleteAsync_OwnPolicy_Deletes(
        SutProvider<DeleteServiceAccountTrustPolicyCommand> sutProvider, ServiceAccount serviceAccount,
        ServiceAccountTrustPolicy policy)
    {
        policy.ServiceAccountId = serviceAccount.Id;
        var repo = sutProvider.GetDependency<IServiceAccountTrustPolicyRepository>();
        repo.GetByIdAsync(policy.Id).Returns(policy);

        await sutProvider.Sut.DeleteAsync(serviceAccount, policy.Id);

        await repo.Received(1).DeleteAsync(policy);
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_PolicyOfOtherServiceAccount_ThrowsNotFound(
        SutProvider<DeleteServiceAccountTrustPolicyCommand> sutProvider, ServiceAccount serviceAccount,
        ServiceAccountTrustPolicy policy)
    {
        var repo = sutProvider.GetDependency<IServiceAccountTrustPolicyRepository>();
        repo.GetByIdAsync(policy.Id).Returns(policy);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteAsync(serviceAccount, policy.Id));
        await repo.DidNotReceiveWithAnyArgs().DeleteAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_Missing_ThrowsNotFound(
        SutProvider<DeleteServiceAccountTrustPolicyCommand> sutProvider, ServiceAccount serviceAccount, Guid id)
    {
        sutProvider.GetDependency<IServiceAccountTrustPolicyRepository>().GetByIdAsync(id)
            .Returns((ServiceAccountTrustPolicy?)null);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.DeleteAsync(serviceAccount, id));
    }
}
