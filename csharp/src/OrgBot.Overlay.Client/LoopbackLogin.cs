using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OrgBot.Overlay.Client;

/// <summary>
/// "Sign in with Discord": opens the bot's login page in the browser and listens on 127.0.0.1 for the result.
/// The bot hands the token back in the address's #fragment, which browsers never send to a server, so the small
/// page served on <c>/done</c> reads it and posts it to <c>/token</c>.
/// </summary>
public sealed class LoopbackLogin : IDisposable
{
    private readonly HttpListener _listener = new();

    public LoopbackLogin(Uri server, int port = 0)
    {
        Port = port == 0 ? FreePort() : port;
        _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        LoginUrl = new Uri(server, $"auth/login?redirect={Uri.EscapeDataString($"http://127.0.0.1:{Port}/done")}");
    }

    public int Port { get; }

    /// <summary>Open this in the member's browser.</summary>
    public Uri LoginUrl { get; }

    public static void OpenInBrowser(Uri url) => Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });

    /// <summary>Waits until the browser hands over the token (or the time runs out).</summary>
    public async Task<string> WaitForTokenAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        _listener.Start();
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(timeout);
        await using var stop = timer.Token.Register(() => { try { _listener.Stop(); } catch (ObjectDisposedException) { } });
        try
        {
            while (true)
            {
                var context = await _listener.GetContextAsync();
                var path = context.Request.Url?.AbsolutePath ?? "/";
                if (path == "/token" && context.Request.HttpMethod == "POST")
                {
                    using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                    var token = (await reader.ReadToEndAsync(timer.Token)).Trim();
                    await RespondAsync(context, token.Length > 0 ? 200 : 400, "text/plain", token.Length > 0 ? "ok" : "no token");
                    if (token.Length > 0)
                    {
                        return token;
                    }
                }
                else if (path == "/done")
                {
                    await RespondAsync(context, 200, "text/html", DonePage);
                }
                else
                {
                    await RespondAsync(context, 404, "text/plain", "not found");
                }
            }
        }
        catch (Exception e) when (timer.IsCancellationRequested && e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException("Sign-in timed out. Press Sign in to try again.");
        }
    }

    public void Dispose() => _listener.Close();

    private static async Task RespondAsync(HttpListenerContext context, int status, string type, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        context.Response.StatusCode = status;
        context.Response.ContentType = type + "; charset=utf-8";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private const string DonePage = """
        <!doctype html><html><head><meta charset="utf-8"><title>OrgBot Overlay</title>
        <style>body{background:#0b1118;color:#cfe8f5;font:16px system-ui;display:grid;place-items:center;height:100vh;margin:0}
        div{border:1px solid #2bd4ff55;padding:32px 40px;background:#101a24}</style></head>
        <body><div id="m">Signing you in…</div><script>
        const t = new URLSearchParams(location.hash.slice(1)).get('token');
        const m = document.getElementById('m');
        if (!t) { m.textContent = 'Sign-in failed: no token came back. Try again from the overlay.'; }
        else fetch('/token', { method: 'POST', body: t })
          .then(() => { m.textContent = 'Signed in. You can close this tab and go back to the game.'; history.replaceState(null, '', '/done'); })
          .catch(() => { m.textContent = 'The overlay stopped waiting. Press Sign in again.'; });
        </script></body></html>
        """;
}
