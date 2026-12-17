using Bit.Commercial.Core.SecretsManager.Queries.TrustPolicies;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Commercial.Core.Test.SecretsManager.Queries.TrustPolicies;

[SutProviderCustomize]
public class GetServiceAccountTrustPoliciesQueryTests
{
    [Theory, BitAutoData]
    public async Task GetByServiceAccountAsync_ReturnsRepositoryResultsForServiceAccount(
        SutProvider<GetServiceAccountTrustPoliciesQuery> sutProvider, ServiceAccount serviceAccount,
        List<ServiceAccountTrustPolicy> policies)
    {
        sutProvider.GetDependency<IServiceAccountTrustPolicyRepository>()
            .GetManyByServiceAccountIdAsync(serviceAccount.Id).Returns(policies);

        var result = await sutProvider.Sut.GetByServiceAccountAsync(serviceAccount);

        Assert.Equal(policies, result);
    }
}
