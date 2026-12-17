using Bit.AgentAccessRelay;
using Xunit;

namespace AgentAccessRelay.Test;

public class RelayMessageCodecTests
{
    [Theory]
    [InlineData("authChallenge")]
    [InlineData("authResponse")]
    [InlineData("getRendezvous")]
    [InlineData("rendezvousInfo")]
    [InlineData("getIdentity")]
    [InlineData("identityInfo")]
    [InlineData("sendFromClient")]
    [InlineData("sendFromRelay")]
    public void Serialize_RoundTripsRustFrames(string name)
    {
        var frame = RustFixtures.Ed25519.Message(name);

        var message = RelayMessageCodec.Parse(frame);

        Assert.NotNull(message);
        Assert.Equal(frame, RelayMessageCodec.Serialize(message));
    }

    [Theory]
    [InlineData("authResponse")]
    [InlineData("identityInfo")]
    public void Serialize_RoundTripsRustMlDsa65Frames(string name)
    {
        var frame = RustFixtures.MlDsa65.Message(name);

        Assert.Equal(frame, RelayMessageCodec.Serialize(RelayMessageCodec.Parse(frame)!));
    }

    [Fact]
    public void Parse_SendFromClient_HasNoSource()
    {
        var message = Assert.IsType<Send>(RelayMessageCodec.Parse(RustFixtures.Ed25519.Message("sendFromClient")));

        Assert.Null(message.Source);
        Assert.Equal(Enumerable.Repeat((byte)7, 32), message.Destination);
        Assert.Equal([1, 2, 3], message.Payload);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("\"Unknown\"")]
    [InlineData("{\"Unknown\":1}")]
    [InlineData("{\"Send\":{\"destination\":[256],\"payload\":[]}}")]
    [InlineData("{\"Send\":{\"payload\":[]}}")]
    [InlineData("{\"AuthResponse\":[]}")]
    [InlineData("{\"GetIdentity\":{}}")]
    public void Parse_InvalidFrame_ReturnsNull(string frame)
    {
        Assert.Null(RelayMessageCodec.Parse(frame));
    }
}
