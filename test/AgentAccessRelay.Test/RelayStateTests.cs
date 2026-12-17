using System.Security.Cryptography;
using Bit.AgentAccessRelay;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AgentAccessRelay.Test;

public class RelayStateTests
{
    private static long _nextId;

    private readonly FakeTimeProvider _time = new();
    private readonly RelayState _state;

    public RelayStateTests()
    {
        _state = new RelayState(_time);
    }

    [Fact]
    public void Route_RemoteToAccountKey_ReachesEveryDeviceOfTheAccount()
    {
        var userId = Guid.NewGuid();
        var phone = Connect(User(userId));
        var desktop = Connect(User(userId));
        var otherAccount = Connect(User(Guid.NewGuid()));
        var agent = Connect(Remote());

        var result = _state.Route(agent, Address(phone), [1, 2, 3]);

        Assert.Equal(2, result.DeliveredTo);
        foreach (var device in new[] { phone, desktop })
        {
            var send = Assert.IsType<Send>(RelayMessageCodec.Parse(Received(device)!));
            Assert.Equal(Address(agent), send.Source);
            Assert.Equal(Address(phone), send.Destination);
            Assert.Equal([1, 2, 3], send.Payload);
        }

        Assert.Null(Received(otherAccount));
    }

    [Fact]
    public void Route_RemoteToRemote_IsDropped()
    {
        var agent = Connect(Remote());
        var otherAgent = Connect(Remote());

        var result = _state.Route(agent, Address(otherAgent), [1]);

        Assert.NotNull(result.DropReason);
        Assert.Null(Received(otherAgent));
    }

    [Fact]
    public void Route_UserToRemote_ReachesTheRemote()
    {
        var device = Connect(User(Guid.NewGuid()));
        var agent = Connect(Remote());

        var result = _state.Route(device, Address(agent), [9]);

        Assert.Equal(1, result.DeliveredTo);
        var send = Assert.IsType<Send>(RelayMessageCodec.Parse(Received(agent)!));
        Assert.Equal(Address(device), send.Source);
    }

    [Fact]
    public void Route_AccountOffline_HoldsFrameAndWakesUpAtMostOncePerInterval()
    {
        var userId = Guid.NewGuid();
        var device = Connect(User(userId));
        _state.Unregister(device);
        var agent = Connect(Remote());

        var first = _state.Route(agent, Address(device), [1]);
        var second = _state.Route(agent, Address(device), [2]);
        _time.Advance(RelayState.WakeUpInterval);
        var third = _state.Route(agent, Address(device), [3]);

        Assert.True(first.IsHeld);
        Assert.Equal(userId, first.WakeUpUserId);
        Assert.True(second.IsHeld);
        Assert.Null(second.WakeUpUserId);
        Assert.Equal(userId, third.WakeUpUserId);
    }

    [Fact]
    public void Register_HeldFrames_GoToEveryDeviceThatConnectsBeforeTheyExpire()
    {
        var userId = Guid.NewGuid();
        var device = Connect(User(userId));
        _state.Unregister(device);
        var agent = Connect(Remote());
        _state.Route(agent, Address(device), [1]);

        var phone = _state.Register(User(userId));
        var desktop = _state.Register(User(userId));
        _time.Advance(RelayState.PendingLifetime + TimeSpan.FromSeconds(1));
        var late = _state.Register(User(userId));

        Assert.Single(phone.Pending);
        Assert.Single(desktop.Pending);
        Assert.Empty(late.Pending);
    }

    [Fact]
    public void Register_KeyOfAnotherAccount_IsRejected()
    {
        var device = Connect(User(Guid.NewGuid()));

        var result = _state.Register(User(Guid.NewGuid(), device.Fingerprint));

        Assert.False(result.Accepted);
    }

    [Fact]
    public void Register_RemoteWithAccountKey_IsRejected()
    {
        var device = Connect(User(Guid.NewGuid()));

        var result = _state.Register(Remote(device.Fingerprint));

        Assert.False(result.Accepted);
    }

    [Fact]
    public void RedeemRendezvous_ReturnsIdentityOnce()
    {
        var device = Connect(User(Guid.NewGuid()));
        var code = _state.CreateRendezvous(device);

        var identity = _state.RedeemRendezvous(code);
        var again = _state.RedeemRendezvous(code);

        Assert.Matches("^[A-Z0-9]{3}-[A-Z0-9]{3}-[A-Z0-9]{3}$", code);
        Assert.NotNull(identity);
        Assert.Equal(Address(device), identity.Fingerprint);
        Assert.Equal(device.CoseKey, identity.CoseKey);
        Assert.Null(again);
    }

    [Fact]
    public void RedeemRendezvous_AfterLifetime_ReturnsNull()
    {
        var device = Connect(User(Guid.NewGuid()));
        var code = _state.CreateRendezvous(device);

        _time.Advance(RelayState.RendezvousLifetime + TimeSpan.FromSeconds(1));

        Assert.Null(_state.RedeemRendezvous(code));
    }

    private RelayConnection Connect(RelayConnection connection)
    {
        Assert.True(_state.Register(connection).Accepted);
        return connection;
    }

    private static RelayConnection User(Guid userId, string? fingerprint = null) =>
        NewConnection(RelayRole.User, userId, fingerprint);

    private static RelayConnection Remote(string? fingerprint = null) =>
        NewConnection(RelayRole.Remote, null, fingerprint);

    private static RelayConnection NewConnection(RelayRole role, Guid? userId, string? fingerprint) => new()
    {
        Id = Interlocked.Increment(ref _nextId),
        Role = role,
        Fingerprint = fingerprint ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
        CoseKey = RandomNumberGenerator.GetBytes(44),
        UserId = userId,
    };

    private static byte[] Address(RelayConnection connection) => Convert.FromHexString(connection.Fingerprint);

    private static string? Received(RelayConnection connection) =>
        connection.Outbound.TryRead(out var frame) ? frame : null;
}
