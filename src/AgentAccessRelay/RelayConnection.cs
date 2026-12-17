using System.Threading.Channels;

namespace Bit.AgentAccessRelay;

internal enum RelayRole
{
    /// <summary>
    /// Holds the credentials: a Bitwarden client, signed in to an account.
    /// </summary>
    User,

    /// <summary>
    /// Requests credentials, for example an agent. Anonymous apart from its identity key.
    /// </summary>
    Remote,
}

/// <summary>
/// An authenticated client connection. Frames for it are queued here and written to its socket by one loop.
/// </summary>
internal sealed class RelayConnection
{
    private const int OutboundCapacity = 256;

    private readonly Channel<string> _outbound = Channel.CreateBounded<string>(
        new BoundedChannelOptions(OutboundCapacity) { SingleReader = true });

    public required long Id { get; init; }
    public required RelayRole Role { get; init; }

    /// <summary>
    /// The lowercase hex SHA-256 of the identity's public key.
    /// </summary>
    public required string Fingerprint { get; init; }

    public required byte[] CoseKey { get; init; }

    /// <summary>
    /// The Bitwarden account, set for <see cref="RelayRole.User"/> connections only.
    /// </summary>
    public Guid? UserId { get; init; }

    public ChannelReader<string> Outbound => _outbound.Reader;

    /// <summary>
    /// Queues a frame; returns <see langword="false"/> when the client is too slow to keep up and the frame is dropped.
    /// </summary>
    public bool TrySend(string frame) => _outbound.Writer.TryWrite(frame);

    public void Complete() => _outbound.Writer.TryComplete();
}
