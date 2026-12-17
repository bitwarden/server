using Bit.Core.Enums;
using Xunit;

namespace Bit.Core.Test.Dirt.Enums;

public class EventTypeTests
{
    [Theory]
    [InlineData(EventType.ServiceAccount_TrustPolicy_Created, 2308)]
    [InlineData(EventType.ServiceAccount_TrustPolicy_Updated, 2309)]
    [InlineData(EventType.ServiceAccount_TrustPolicy_Deleted, 2310)]
    [InlineData(EventType.ServiceAccount_WorkloadExchange_Succeeded, 2311)]
    [InlineData(EventType.ServiceAccount_WorkloadExchange_Failed_InvalidToken, 2312)]
    [InlineData(EventType.ServiceAccount_WorkloadExchange_Failed_NoMatchingPolicy, 2313)]
    [InlineData(EventType.ServiceAccount_WorkloadExchange_Failed_PolicyDenied, 2314)]
    public void ServiceAccountWorkloadEventTypes_HaveStableValues(EventType type, int expected)
    {
        Assert.Equal(expected, (int)type);
    }
}
