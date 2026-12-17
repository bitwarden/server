using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using Bit.Core.Enums;
using Bit.Core.Models;
using Bit.Core.Platform.Push;

namespace Bit.AgentAccessRelay;

/// <summary>
/// Runs one client connection: the identity challenge, then the frame loop.
/// </summary>
internal sealed class RelayConnectionHandler
{
    internal static readonly TimeSpan AuthenticationTimeout = TimeSpan.FromSeconds(5);
    internal const int MaxFrameBytes = 1024 * 1024;

    private static long _nextConnectionId;

    private readonly RelayState _state;
    private readonly IPushNotificationService _pushNotificationService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RelayConnectionHandler> _logger;

    public RelayConnectionHandler(
        RelayState state,
        IPushNotificationService pushNotificationService,
        TimeProvider timeProvider,
        ILogger<RelayConnectionHandler> logger)
    {
        _state = state;
        _pushNotificationService = pushNotificationService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task RunAsync(WebSocket socket, RelayRole role, Guid? userId, CancellationToken cancellationToken)
    {
        RelayConnection? connection;
        try
        {
            connection = await AuthenticateAsync(socket, role, userId, cancellationToken);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or InvalidDataException)
        {
            return;
        }

        if (connection is null)
        {
            return;
        }

        var registration = _state.Register(connection);
        if (!registration.Accepted)
        {
            await CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, registration.Reason, cancellationToken);
            return;
        }

        _logger.LogInformation("Relay connection {ConnectionId} authenticated as {Role} {Fingerprint}",
            connection.Id, role, ShortFingerprint(connection.Fingerprint));

        var writer = WriteLoopAsync(socket, connection, cancellationToken);
        try
        {
            foreach (var frame in registration.Pending)
            {
                connection.TrySend(frame);
            }

            await ReadLoopAsync(socket, connection, cancellationToken);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or InvalidDataException)
        {
            _logger.LogInformation("Relay connection {ConnectionId} ended: {Reason}", connection.Id, e.Message);
        }
        finally
        {
            _state.Unregister(connection);
            connection.Complete();
            await writer;
            await CloseAsync(socket, WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        }
    }

    private async Task<RelayConnection?> AuthenticateAsync(
        WebSocket socket, RelayRole role, Guid? userId, CancellationToken cancellationToken)
    {
        var challenge = RandomNumberGenerator.GetBytes(32);
        await SendTextAsync(socket, RelayMessageCodec.Serialize(new AuthChallenge(challenge)), cancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AuthenticationTimeout);
        string? text;
        try
        {
            text = await ReceiveTextAsync(socket, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "Authentication timed out.", cancellationToken);
            return null;
        }

        if (text is null)
        {
            return null;
        }

        if (RelayMessageCodec.Parse(text) is not AuthResponse response
            || RelayIdentity.Verify(response.CoseKey, response.CoseSign1, challenge) is not { } fingerprint)
        {
            _logger.LogInformation("Relay {Role} connection failed authentication", role);
            await CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "Authentication failed.", cancellationToken);
            return null;
        }

        return new RelayConnection
        {
            Id = Interlocked.Increment(ref _nextConnectionId),
            Role = role,
            Fingerprint = fingerprint,
            CoseKey = response.CoseKey,
            UserId = userId,
        };
    }

    private async Task ReadLoopAsync(WebSocket socket, RelayConnection connection, CancellationToken cancellationToken)
    {
        while (await ReceiveTextAsync(socket, cancellationToken) is { } text)
        {
            switch (RelayMessageCodec.Parse(text))
            {
                case Send { Destination.Length: 32 } send:
                    await RouteAsync(connection, send);
                    break;
                case GetRendezvous when connection.Role == RelayRole.User:
                    connection.TrySend(RelayMessageCodec.Serialize(
                        new RendezvousInfo(_state.CreateRendezvous(connection))));
                    break;
                case GetIdentity request when connection.Role == RelayRole.Remote:
                    if (_state.RedeemRendezvous(request.Code) is { } identity)
                    {
                        connection.TrySend(RelayMessageCodec.Serialize(identity));
                    }
                    break;
                case var message:
                    _logger.LogWarning("Relay connection {ConnectionId} sent an unexpected {Message} frame",
                        connection.Id, message?.GetType().Name ?? "unknown");
                    break;
            }
        }
    }

    private async Task RouteAsync(RelayConnection sender, Send send)
    {
        var result = _state.Route(sender, send.Destination, send.Payload);
        if (result.DropReason is not null)
        {
            _logger.LogDebug("Relay connection {ConnectionId}: frame dropped: {Reason}", sender.Id, result.DropReason);
        }

        if (result.WakeUpUserId is { } userId)
        {
            await WakeUpAsync(userId);
        }
    }

    /// <summary>
    /// Pushes a doorbell to every device of the account so a Bitwarden client connects and picks up the held frames.
    /// The push carries no request content.
    /// </summary>
    private async Task WakeUpAsync(Guid userId)
    {
        try
        {
            await _pushNotificationService.PushAsync(new PushNotification<UserPushNotification>
            {
                Type = PushType.AgentAccessRequest,
                Target = NotificationTarget.User,
                TargetId = userId,
                Payload = new UserPushNotification { UserId = userId, Date = _timeProvider.GetUtcNow().UtcDateTime },
                ExcludeCurrentContext = false,
            });
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to push an agent access wake-up");
        }
    }

    private static async Task WriteLoopAsync(WebSocket socket, RelayConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var frame in connection.Outbound.ReadAllAsync(cancellationToken))
            {
                await SendTextAsync(socket, frame, cancellationToken);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // The read loop sees the same failure and ends the connection.
        }
    }

    /// <summary>
    /// Reads one text message, skipping binary ones. Returns <see langword="null"/> when the client closes.
    /// </summary>
    private static async Task<string?> ReceiveTextAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var chunk = new byte[8192];
        using var message = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(chunk, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            message.Write(chunk, 0, result.Count);
            if (message.Length > MaxFrameBytes)
            {
                throw new InvalidDataException("Frame too large.");
            }

            if (!result.EndOfMessage)
            {
                continue;
            }

            if (result.MessageType == WebSocketMessageType.Text)
            {
                return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            }

            message.SetLength(0);
        }
    }

    private static Task SendTextAsync(WebSocket socket, string text, CancellationToken cancellationToken) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, cancellationToken);

    private static async Task CloseAsync(
        WebSocket socket, WebSocketCloseStatus status, string? reason, CancellationToken cancellationToken)
    {
        if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
        {
            return;
        }

        try
        {
            await socket.CloseOutputAsync(status, reason, cancellationToken);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // The client is already gone.
        }
    }

    private static string ShortFingerprint(string fingerprint) => fingerprint[..8];
}
