using Bit.Commercial.Core.SecretsManager.Commands.AccessPolicies;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Models.Data.AccessPolicyUpdates;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Test.SecretsManager.AutoFixture.ProjectsFixture;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Commercial.Core.Test.SecretsManager.Commands.AccessPolicies;

[SutProviderCustomize]
[ProjectCustomize]
public class UpdateSecretAccessPoliciesCommandTests
{
    [Theory]
    [BitAutoData]
    public async Task UpdateAsync_NoUpdates_DoesNotCallRepository(
        SutProvider<UpdateSecretAccessPoliciesCommand> sutProvider,
        SecretAccessPoliciesUpdates data,
        SecretAccessPolicies requested)
    {
        data.UserAccessPolicyUpdates = [];
        data.GroupAccessPolicyUpdates = [];
        data.ServiceAccountAccessPolicyUpdates = [];

        var result = await sutProvider.Sut.UpdateAsync(data, requested);

        Assert.False(result.HasUpdates());
        await sutProvider.GetDependency<ISecretRepository>()
            .DidNotReceiveWithAnyArgs()
            .UpdateAccessPoliciesAsync(Arg.Any<SecretAccessPoliciesUpdates>(), Arg.Any<SecretAccessPolicies>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateAsync_HasUpdates_ReturnsChangesAppliedByRepository(
        SutProvider<UpdateSecretAccessPoliciesCommand> sutProvider,
        SecretAccessPoliciesUpdates data,
        SecretAccessPolicies requested,
        SecretAccessPoliciesUpdates applied)
    {
        sutProvider.GetDependency<ISecretRepository>()
            .UpdateAccessPoliciesAsync(data, requested)
            .Returns(applied);

        var result = await sutProvider.Sut.UpdateAsync(data, requested);

        Assert.Same(applied, result);
        await sutProvider.GetDependency<ISecretRepository>()
            .Received(1)
            .UpdateAccessPoliciesAsync(data, requested);
    }
}
