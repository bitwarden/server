using Bit.Core.SecretsManager.Entities;
using Xunit;

namespace Bit.Core.Test.SecretsManager.Entities;

public class ServiceAccountTrustPolicyTests
{
    [Fact]
    public void SetNewId_WhenIdIsEmpty_GeneratesId()
    {
        var policy = new ServiceAccountTrustPolicy();

        policy.SetNewId();

        Assert.NotEqual(Guid.Empty, policy.Id);
    }

    [Fact]
    public void SetNewId_WhenIdIsSet_KeepsExistingId()
    {
        var id = Guid.NewGuid();
        var policy = new ServiceAccountTrustPolicy { Id = id };

        policy.SetNewId();

        Assert.Equal(id, policy.Id);
    }
}
