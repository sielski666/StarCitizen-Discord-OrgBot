using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OrgBot.Abstractions.Events;
using OrgBot.Core.Auth;

namespace OrgBot.Tests;

/// <summary>
/// Boots the real host with no Discord token, loading the add-on modules from artifacts/modules
/// exactly as a deployment would load them from its modules folder.
/// </summary>
public sealed class HostTests : IDisposable
{
    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("orgbot-data-").FullName;
    private readonly WebApplicationFactory<Program> _factory;

    public HostTests()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("Discord:Token", "");
            host.UseSetting("Data:Directory", _dataDirectory);
            host.UseSetting("Modules:Directory", Path.Combine(FindRepoRoot(), "artifacts", "modules"));
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        try { Directory.Delete(_dataDirectory, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task Loads_the_add_on_modules_from_disk()
    {
        var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        var modules = await client.GetFromJsonAsync<JsonElement[]>("/api/modules");
        var ids = modules!.Select(m => m.GetProperty("id").GetString()).ToList();
        Assert.Contains("jobs", ids);
        Assert.Contains("overlay", ids);
    }

    [Theory]
    [InlineData("/overlay/api/channels")]
    [InlineData("/overlay/api/voice")]
    [InlineData("/jobs/api/open")]
    [InlineData("/auth/me")]
    public async Task Module_endpoints_need_a_signed_in_member(string path)
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "forged");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Overlay_websocket_says_hello_and_relays_org_events()
    {
        var socket = await _factory.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri($"ws://localhost/overlay/ws?access_token={Uri.EscapeDataString(IssueToken())}"), CancellationToken.None);

        var hello = await ReceiveAsync(socket);
        Assert.Equal("hello", hello.GetProperty("type").GetString());
        Assert.Equal("Vex", hello.GetProperty("data").GetProperty("name").GetString());

        // Any module publishing on the bus reaches connected overlays.
        await _factory.Services.GetRequiredService<IOrgEventBus>()
            .PublishAsync(new OrgEvent("jobs", "job.posted", new { title = "Cargo haul" }));

        var frame = await ReceiveAsync(socket);
        Assert.Equal("org.event", frame.GetProperty("type").GetString());
        Assert.Equal("job.posted", frame.GetProperty("data").GetProperty("type").GetString());
        Assert.Equal("Cargo haul", frame.GetProperty("data").GetProperty("data").GetProperty("title").GetString());

        // Events addressed to someone else are not sent.
        await _factory.Services.GetRequiredService<IOrgEventBus>()
            .PublishAsync(new OrgEvent("jobs", "job.private", null) { Audience = [999UL] });
        await SendAsync(socket, """{"type":"ping"}""");
        Assert.Equal("pong", (await ReceiveAsync(socket)).GetProperty("type").GetString());

        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
    }

    [Fact]
    public async Task Login_is_off_until_configured_and_only_redirects_to_loopback()
    {
        var notConfigured = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await notConfigured.GetAsync("/auth/login")).StatusCode);

        using var configured = _factory.WithWebHostBuilder(host =>
        {
            host.UseSetting("Auth:ClientId", "123");
            host.UseSetting("Auth:ClientSecret", "secret");
            host.UseSetting("Auth:RedirectUri", "http://localhost:5080/auth/callback");
        });
        var client = configured.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var login = await client.GetAsync("/auth/login?redirect=" + Uri.EscapeDataString("http://127.0.0.1:47823/done"));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.StartsWith("https://discord.com/oauth2/authorize?", login.Headers.Location!.ToString());
        Assert.Contains("scope=identify", login.Headers.Location.ToString());

        var evil = await client.GetAsync("/auth/login?redirect=" + Uri.EscapeDataString("https://evil.example.com/"));
        Assert.Equal(HttpStatusCode.BadRequest, evil.StatusCode);

        var forgedState = await client.GetAsync("/auth/callback?code=abc&state=forged");
        Assert.Equal(HttpStatusCode.BadRequest, forgedState.StatusCode);
    }

    private string IssueToken() => _factory.Services.GetRequiredService<MemberTokenService>().Issue(42, "Vex");

    private static async Task<JsonElement> ReceiveAsync(WebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[16 * 1024];
        var result = await socket.ReceiveAsync(buffer, timeout.Token);
        return JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, result.Count)).RootElement.Clone();
    }

    private static Task SendAsync(WebSocket socket, string text) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OrgBot.sln")) || File.Exists(Path.Combine(dir.FullName, "OrgBot.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the solution folder");
    }
}
