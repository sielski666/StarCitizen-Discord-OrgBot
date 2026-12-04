using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace OrgBot.Overlay.Client;

/// <summary>One frame from the bot: <c>{ "type": "...", "data": ... }</c>.</summary>
public sealed record Frame(string Type, JsonElement Data);

public enum FeedState
{
    Connecting,
    Live,
    Reconnecting,
    SignedOut,
    Stopped,
}

/// <summary>
/// The live WebSocket to the bot. Reconnects by itself (waiting longer each time, up to 30 seconds) and pings every
/// 25 seconds so idle connections aren't dropped by routers.
/// </summary>
public sealed class LiveFeed(Func<Uri, CancellationToken, Task<WebSocket>> connect)
{
    public static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(25);

    /// <summary>The normal connector: a ClientWebSocket (it follows the system proxy).</summary>
    public static async Task<WebSocket> ConnectAsync(Uri url, CancellationToken ct)
    {
        var socket = new ClientWebSocket();
        await socket.ConnectAsync(url, ct);
        return socket;
    }

    public event Action<Frame>? FrameReceived;

    public event Action<FeedState>? StateChanged;

    public FeedState State { get; private set; } = FeedState.Stopped;

    public static Uri SocketUrl(Uri server, string token)
    {
        var builder = new UriBuilder(new Uri(server, "overlay/ws"))
        {
            Scheme = server.Scheme == Uri.UriSchemeHttps ? "wss" : "ws",
            Query = "access_token=" + Uri.EscapeDataString(token),
        };
        return builder.Uri;
    }

    /// <summary>Runs until cancelled, or until the bot says the sign-in is no longer valid.</summary>
    public async Task RunAsync(Uri server, string token, CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        SetState(FeedState.Connecting);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var socket = await connect(SocketUrl(server, token), ct);
                SetState(FeedState.Live);
                delay = TimeSpan.FromSeconds(1);
                await PumpAsync(socket, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (WebSocketException e) when (e.Message.Contains("401", StringComparison.Ordinal))
            {
                SetState(FeedState.SignedOut);
                return;
            }
            catch (Exception)
            {
                // Bot restarting, network blip, laptop waking up: try again below.
            }

            if (ct.IsCancellationRequested)
            {
                break;
            }

            SetState(FeedState.Reconnecting);
            try
            {
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            delay = TimeSpan.FromSeconds(Math.Min(30, delay.TotalSeconds * 2));
        }

        SetState(FeedState.Stopped);
    }

    private async Task PumpAsync(WebSocket socket, CancellationToken ct)
    {
        using var pinger = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pings = PingAsync(socket, pinger.Token);
        try
        {
            var buffer = new byte[16 * 1024];
            using var message = new MemoryStream();
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                message.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage)
                {
                    continue;
                }

                if (Parse(message.GetBuffer().AsSpan(0, (int)message.Length)) is { } frame)
                {
                    FrameReceived?.Invoke(frame);
                }

                message.SetLength(0);
            }
        }
        finally
        {
            await pinger.CancelAsync();
            try
            {
                await pings;
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    public static Frame? Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray());
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var type) || type.GetString() is not { } name)
            {
                return null;
            }

            return new Frame(name, root.TryGetProperty("data", out var data) ? data.Clone() : default);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task PingAsync(WebSocket socket, CancellationToken ct)
    {
        var ping = Encoding.UTF8.GetBytes("{\"type\":\"ping\"}");
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(PingEvery, ct);
            if (socket.State == WebSocketState.Open)
            {
                await socket.SendAsync(ping, WebSocketMessageType.Text, true, ct);
            }
        }
    }

    private void SetState(FeedState state)
    {
        if (State != state)
        {
            State = state;
            StateChanged?.Invoke(state);
        }
    }
}
