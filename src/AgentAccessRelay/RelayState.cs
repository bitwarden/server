using System.Security.Cryptography;

namespace Bit.AgentAccessRelay;

/// <summary>
/// The relay's routing table: live connections, which account owns which identity key, rendezvous codes, and frames
/// held for accounts with no device online.
/// </summary>
/// <remarks>
/// <para>
/// A key that signs in on <c>/user</c> becomes owned by that account. A frame addressed to an owned key goes to every
/// live device of the account, whatever key each device uses. A remote client can only send to owned keys, so the
/// relay never carries traffic between two anonymous clients.
/// </para>
/// <para>
/// State is in memory on one instance; key ownership does not survive a restart.
/// </para>
/// </remarks>
internal sealed class RelayState
{
    internal static readonly TimeSpan RendezvousLifetime = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(2);
    internal static readonly TimeSpan WakeUpInterval = TimeSpan.FromSeconds(30);
    internal const int MaxPendingPerUser = 32;

    private const string RendezvousAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    private readonly TimeProvider _timeProvider;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, List<RelayConnection>> _connectionsByFingerprint = [];
    private readonly Dictionary<Guid, List<RelayConnection>> _connectionsByUser = [];
    private readonly Dictionary<string, Guid> _keyOwners = [];
    private readonly Dictionary<string, RendezvousEntry> _rendezvous = [];
    private readonly Dictionary<Guid, List<PendingFrame>> _pending = [];
    private readonly Dictionary<Guid, DateTimeOffset> _lastWakeUp = [];

    public RelayState(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Adds an authenticated connection. A user connection gets back the frames held for its account.
    /// </summary>
    public RegisterResult Register(RelayConnection connection)
    {
        lock (_lock)
        {
            var owner = _keyOwners.TryGetValue(connection.Fingerprint, out var existing) ? existing : (Guid?)null;
            if (connection.Role == RelayRole.Remote && owner is not null)
            {
                return RegisterResult.Rejected("The key belongs to a Bitwarden account; connect on /user.");
            }

            if (connection.Role == RelayRole.User)
            {
                var userId = connection.UserId ?? throw new ArgumentException("A user connection needs a user ID.");
                if (owner is not null && owner != userId)
                {
                    return RegisterResult.Rejected("The key belongs to another account.");
                }

                _keyOwners[connection.Fingerprint] = userId;
                Add(_connectionsByUser, userId, connection);
            }

            Add(_connectionsByFingerprint, connection.Fingerprint, connection);

            return connection.UserId is { } id
                ? RegisterResult.Accept(LivePending(id))
                : RegisterResult.Accept([]);
        }
    }

    public void Unregister(RelayConnection connection)
    {
        lock (_lock)
        {
            Remove(_connectionsByFingerprint, connection.Fingerprint, connection);
            if (connection.UserId is { } userId)
            {
                Remove(_connectionsByUser, userId, connection);
            }
        }
    }

    /// <summary>
    /// Forwards a payload with the sender's fingerprint as its source.
    /// </summary>
    public RouteResult Route(RelayConnection sender, byte[] destination, byte[] payload)
    {
        var destinationFingerprint = Convert.ToHexStringLower(destination);
        var frame = RelayMessageCodec.Serialize(
            new Send(Convert.FromHexString(sender.Fingerprint), destination, payload));

        lock (_lock)
        {
            if (_keyOwners.TryGetValue(destinationFingerprint, out var owner))
            {
                var devices = Others(_connectionsByUser, owner, sender);
                if (devices.Count > 0)
                {
                    return RouteResult.Delivered(Deliver(devices, frame));
                }

                Hold(owner, frame);
                return RouteResult.Held(ShouldWakeUp(owner) ? owner : null);
            }

            if (sender.Role == RelayRole.Remote)
            {
                return RouteResult.Dropped("The destination is not a Bitwarden account key.");
            }

            var targets = Others(_connectionsByFingerprint, destinationFingerprint, sender);
            return targets.Count > 0
                ? RouteResult.Delivered(Deliver(targets, frame))
                : RouteResult.Dropped("The destination is not connected.");
        }
    }

    /// <summary>
    /// Creates a single-use code that maps to the connection's identity for <see cref="RendezvousLifetime"/>.
    /// </summary>
    public string CreateRendezvous(RelayConnection connection)
    {
        lock (_lock)
        {
            var now = _timeProvider.GetUtcNow();
            PruneRendezvous(now);

            string code;
            do
            {
                var chars = RandomNumberGenerator.GetItems<char>(RendezvousAlphabet, 9);
                code = $"{new string(chars, 0, 3)}-{new string(chars, 3, 3)}-{new string(chars, 6, 3)}";
            } while (_rendezvous.ContainsKey(code));

            _rendezvous[code] = new RendezvousEntry(
                Convert.FromHexString(connection.Fingerprint), connection.CoseKey, now);
            return code;
        }
    }

    /// <summary>
    /// Returns the identity behind a code and deletes the code, or <see langword="null"/> when it is unknown or
    /// expired.
    /// </summary>
    public IdentityInfo? RedeemRendezvous(string code)
    {
        lock (_lock)
        {
            PruneRendezvous(_timeProvider.GetUtcNow());
            return _rendezvous.Remove(code.ToUpperInvariant(), out var entry)
                ? new IdentityInfo(entry.Fingerprint, entry.CoseKey)
                : null;
        }
    }

    private static int Deliver(List<RelayConnection> connections, string frame) =>
        connections.Count(connection => connection.TrySend(frame));

    private void Hold(Guid userId, string frame)
    {
        var now = _timeProvider.GetUtcNow();
        if (!_pending.TryGetValue(userId, out var frames))
        {
            frames = [];
            _pending[userId] = frames;
        }

        frames.RemoveAll(f => now - f.HeldAt > PendingLifetime);
        if (frames.Count >= MaxPendingPerUser)
        {
            frames.RemoveAt(0);
        }

        frames.Add(new PendingFrame(frame, now));
    }

    /// <summary>
    /// Returns the held frames that have not expired. They stay held until they expire, so every device that comes
    /// online in time gets them.
    /// </summary>
    private List<string> LivePending(Guid userId)
    {
        if (!_pending.TryGetValue(userId, out var frames))
        {
            return [];
        }

        var now = _timeProvider.GetUtcNow();
        frames.RemoveAll(f => now - f.HeldAt > PendingLifetime);
        if (frames.Count == 0)
        {
            _pending.Remove(userId);
        }

        return frames.Select(f => f.Frame).ToList();
    }

    private bool ShouldWakeUp(Guid userId)
    {
        var now = _timeProvider.GetUtcNow();
        if (_lastWakeUp.TryGetValue(userId, out var last) && now - last < WakeUpInterval)
        {
            return false;
        }

        _lastWakeUp[userId] = now;
        return true;
    }

    private void PruneRendezvous(DateTimeOffset now)
    {
        foreach (var code in _rendezvous.Where(r => now - r.Value.CreatedAt > RendezvousLifetime)
                     .Select(r => r.Key).ToList())
        {
            _rendezvous.Remove(code);
        }
    }

    private static List<RelayConnection> Others<TKey>(
        Dictionary<TKey, List<RelayConnection>> map, TKey key, RelayConnection sender) where TKey : notnull =>
        map.TryGetValue(key, out var connections)
            ? connections.Where(c => c.Id != sender.Id).ToList()
            : [];

    private static void Add<TKey>(Dictionary<TKey, List<RelayConnection>> map, TKey key, RelayConnection connection)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var connections))
        {
            connections = [];
            map[key] = connections;
        }

        connections.Add(connection);
    }

    private static void Remove<TKey>(Dictionary<TKey, List<RelayConnection>> map, TKey key, RelayConnection connection)
        where TKey : notnull
    {
        if (map.TryGetValue(key, out var connections))
        {
            connections.RemoveAll(c => c.Id == connection.Id);
            if (connections.Count == 0)
            {
                map.Remove(key);
            }
        }
    }

    private sealed record RendezvousEntry(byte[] Fingerprint, byte[] CoseKey, DateTimeOffset CreatedAt);

    private sealed record PendingFrame(string Frame, DateTimeOffset HeldAt);
}

internal sealed record RegisterResult(bool Accepted, string? Reason, IReadOnlyList<string> Pending)
{
    public static RegisterResult Accept(IReadOnlyList<string> pending) => new(true, null, pending);
    public static RegisterResult Rejected(string reason) => new(false, reason, []);
}

/// <summary>
/// What happened to a routed payload. <see cref="WakeUpUserId"/> is set when the account had no device online and
/// should get a push.
/// </summary>
internal sealed record RouteResult(int DeliveredTo, bool IsHeld, Guid? WakeUpUserId, string? DropReason)
{
    public static RouteResult Delivered(int count) => new(count, false, null, null);
    public static RouteResult Held(Guid? wakeUpUserId) => new(0, true, wakeUpUserId, null);
    public static RouteResult Dropped(string reason) => new(0, false, null, reason);
}
