using Bit.Api.SecretsManager.Models.Request;
using Bit.Core.Exceptions;
using Xunit;

namespace Bit.Api.Test.SecretsManager.Models.Request;

public class SecretAccessPoliciesRequestsModelTests
{
    private static AccessPolicyRequest Valid() => new() { GranteeId = Guid.NewGuid(), Read = true, Write = false };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ToSecretAccessPolicies_NullElement_ThrowsBadRequest(int listIndex)
    {
        var lists = new List<AccessPolicyRequest>[] { [Valid()], [Valid()], [Valid()] };
        lists[listIndex].Add(null!);
        var model = new SecretAccessPoliciesRequestsModel
        {
            UserAccessPolicyRequests = lists[0],
            GroupAccessPolicyRequests = lists[1],
            ServiceAccountAccessPolicyRequests = lists[2]
        };

        Assert.Throws<BadRequestException>(() => model.ToSecretAccessPolicies(Guid.NewGuid(), Guid.NewGuid()));
    }
}
