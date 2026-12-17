using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyEventHandlers;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.Policies.PolicyEventHandlers;

public class AutotypeGaPolicyEventHandlerTests
{
    [Fact]
    public void Type_ReturnsAutotypeGaPolicy()
    {
        var handler = new AutotypeGaPolicyEventHandler();

        Assert.Equal(PolicyType.AutotypeGaPolicy, handler.Type);
    }

    [Fact]
    public void RequiredPolicies_ContainsOnlySingleOrg()
    {
        var handler = new AutotypeGaPolicyEventHandler();

        Assert.Equal([PolicyType.SingleOrg], handler.RequiredPolicies);
    }
}
