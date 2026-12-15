using Bit.Core.Auth.Models;
using Xunit;

namespace Bit.Core.Test.Auth.Models;

public class WebAuthnKeyNameTests
{
    [Fact]
    public void Prefix_IsStoredFormat()
    {
        Assert.Equal("Key", WebAuthnKeyName.Prefix);
    }

    [Theory]
    [InlineData("Key1", true)]
    [InlineData("Key12", true)]
    [InlineData("pending", false)]
    [InlineData("key1", false)]
    [InlineData("", false)]
    public void IsKeyName_ReturnsExpected(string name, bool expected)
    {
        Assert.Equal(expected, WebAuthnKeyName.IsKeyName(name));
    }

    [Fact]
    public void IsKeyName_PendingEntryExcludedFromSavedKeys()
    {
        var metaData = new Dictionary<string, object>
        {
            ["Key1"] = new object(),
            ["Key2"] = new object(),
            ["pending"] = new object(),
        };

        var saved = metaData.Where(k => WebAuthnKeyName.IsKeyName(k.Key)).Select(k => k.Key).ToList();

        Assert.Equal(["Key1", "Key2"], saved);
    }

    [Theory]
    [InlineData(1, "Key1")]
    [InlineData(12, "Key12")]
    public void ToKeyName_BuildsStoredName(int id, string expected)
    {
        Assert.Equal(expected, WebAuthnKeyName.ToKeyName(id));
    }

    [Theory]
    [InlineData("Key1", 1)]
    [InlineData("Key12", 12)]
    public void ToId_ParsesStoredName(string name, int expected)
    {
        Assert.Equal(expected, WebAuthnKeyName.ToId(name));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(12)]
    public void ToKeyName_ToId_RoundTrips(int id)
    {
        Assert.Equal(id, WebAuthnKeyName.ToId(WebAuthnKeyName.ToKeyName(id)));
    }

    [Theory]
    [InlineData("Key")]
    [InlineData("Keyabc")]
    public void ToId_InvalidName_ThrowsFormatException(string name)
    {
        Assert.ThrowsAny<FormatException>(() => WebAuthnKeyName.ToId(name));
    }
}
