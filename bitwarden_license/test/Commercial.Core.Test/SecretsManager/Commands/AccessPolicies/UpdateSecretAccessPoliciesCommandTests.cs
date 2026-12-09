using Bit.Commercial.Core.SecretsManager.Commands.AccessPolicies;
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
        SecretAccessPoliciesUpdates data)
    {
        data.UserAccessPolicyUpdates = [];
        data.GroupAccessPolicyUpdates = [];
        data.ServiceAccountAccessPolicyUpdates = [];

        await sutProvider.Sut.UpdateAsync(data);

        await sutProvider.GetDependency<ISecretRepository>()
            .DidNotReceiveWithAnyArgs()
            .UpdateAccessPoliciesAsync(Arg.Any<SecretAccessPoliciesUpdates>());
    }

    [Theory]
    [BitAutoData]
    public async Task UpdateAsync_HasUpdates_CallsRepository(
        SutProvider<UpdateSecretAccessPoliciesCommand> sutProvider,
        SecretAccessPoliciesUpdates data)
    {
        await sutProvider.Sut.UpdateAsync(data);

        await sutProvider.GetDependency<ISecretRepository>()
            .Received(1)
            .UpdateAccessPoliciesAsync(data);
    }
}
