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

        await sutProvider.Sut.UpdateAsync(data, requested);

        await sutProvider.GetDependency<ISecretRepository>()
            .DidNotReceiveWithAnyArgs()
            .UpdateAccessPoliciesAsync(Arg.Any<SecretAccessPoliciesUpdates>(), Arg.Any<SecretAccessPolicies>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateAsync_HasUpdates_CallsRepository(
        SutProvider<UpdateSecretAccessPoliciesCommand> sutProvider,
        SecretAccessPoliciesUpdates data,
        SecretAccessPolicies requested)
    {
        await sutProvider.Sut.UpdateAsync(data, requested);

        await sutProvider.GetDependency<ISecretRepository>()
            .Received(1)
            .UpdateAccessPoliciesAsync(data, requested);
    }
}
