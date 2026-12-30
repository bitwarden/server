using Bit.Core.Models.Data;
using Xunit;

namespace Bit.Core.Test.Dirt.Models.Data;

public class EventChangeDetailsTests
{
    [Fact]
    public void Serialize_Numbers_WritesCamelCaseNumbers()
    {
        var details = new EventChangeDetails(10, 20);

        Assert.Equal("""{"from":10,"to":20}""", details.Serialize());
    }

    [Fact]
    public void Serialize_Strings_WritesCamelCaseStrings()
    {
        var details = new EventChangeDetails("ProviderAdmin", "ServiceUser");

        Assert.Equal("""{"from":"ProviderAdmin","to":"ServiceUser"}""", details.Serialize());
    }
}
