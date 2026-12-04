using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Discord.Interactions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OrgBot.Abstractions.Events;
using OrgBot.Core.Auth;
using OrgBot.Core.Modules;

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
        var addons = await client.GetFromJsonAsync<JsonElement[]>("/api/addons");
        var ids = addons!.Select(m => m.GetProperty("id").GetString()).ToList();
        Assert.Contains("jobs", ids);
        Assert.Contains("overlay", ids);
        Assert.Contains("treasury", ids);
        Assert.All(addons!, a => Assert.True(a.GetProperty("active").GetBoolean()));
    }

    [Theory]
    [InlineData("/overlay/api/channels")]
    [InlineData("/overlay/api/voice")]
    [InlineData("/jobs/api/open")]
    [InlineData("/treasury/api/status")]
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

    [Fact]
    public async Task Switching_an_add_on_off_hides_its_routes_closes_its_connections_and_survives_restart()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken());
        var socket = await _factory.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri($"ws://localhost/overlay/ws?access_token={Uri.EscapeDataString(IssueToken())}"), CancellationToken.None);
        await ReceiveAsync(socket); // hello

        var addons = _factory.Services.GetRequiredService<ModuleManager>();
        Assert.True((await addons.DisableAsync("overlay", 42UL)).Succeeded);

        var off = await client.GetAsync("/overlay/api/channels");
        Assert.Equal(HttpStatusCode.NotFound, off.StatusCode);
        Assert.Contains("addon_disabled", await off.Content.ReadAsStringAsync());
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            var closed = await socket.ReceiveAsync(new byte[1024], timeout.Token);
            Assert.Equal(WebSocketMessageType.Close, closed.MessageType); // live overlays are disconnected
        }

        // Other add-ons are unaffected.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/jobs/api/open")).StatusCode);

        // The choice is saved: a restarted bot on the same data folder keeps overlay off.
        using (var restarted = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
               {
                   host.UseSetting("Discord:Token", "");
                   host.UseSetting("Data:Directory", _dataDirectory);
                   host.UseSetting("Modules:Directory", Path.Combine(FindRepoRoot(), "artifacts", "modules"));
               }))
        {
            restarted.CreateClient(); // starts the host
            Assert.False(restarted.Services.GetRequiredService<ModuleManager>().IsActive("overlay"));
            Assert.True(restarted.Services.GetRequiredService<ModuleManager>().IsActive("jobs"));
        }

        Assert.True((await addons.EnableAsync("overlay", 42UL)).Succeeded);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/overlay/api/channels")).StatusCode);
    }

    [Fact]
    public async Task Every_button_dropdown_and_form_registers_and_setup_is_the_only_slash_command()
    {
        var services = _factory.Services;
        var interactions = services.GetRequiredService<InteractionService>();
        await interactions.AddModulesAsync(typeof(Program).Assembly, services);
        foreach (var addon in services.GetRequiredService<ModuleManager>().Modules)
        {
            await interactions.AddModulesAsync(addon.Assembly, services);
        }

        Assert.Equal(["setup"], interactions.SlashCommands.Select(c => c.Name));

        // Real ids the screens produce must each find a handler.
        string[] buttons =
        [
            "core:open:jobs", "core:admin", "core:toggle:jobs", "core:settings:treasury",
            "jobs:post", "jobs:list:open", "jobs:list:mine", "jobs:list:payout", "jobs:view",
            "jobs:join:12", "jobs:leave:12", "jobs:complete:12", "jobs:cancel:12", "jobs:cancel-yes:12",
            "jobs:approve:12", "jobs:approve-yes:12", "jobs:set-board", "jobs:set-admin-role", "jobs:clear:board",
            "treasury:earnings", "treasury:history", "treasury:form:deposit", "treasury:set-finance-role",
            "treasury:set-announce-channel", "treasury:clear:finance-role",
        ];
        var buttonPatterns = interactions.ComponentCommands.Select(c => c.Name).ToList();
        var formPatterns = interactions.ModalCommands.Select(c => c.Name).ToList();
        Assert.All(buttons, id => Assert.Single(buttonPatterns, p => Matches(p, id)));
        Assert.All(new[] { "jobs:post-form", "treasury:submit:deposit" }, id => Assert.Single(formPatterns, p => Matches(p, id)));
        Assert.All(buttonPatterns.Concat(formPatterns), p => Assert.Matches("^(core|jobs|treasury):", p)); // every id names its owner
    }

    /// <summary>Discord.Net's wildcard rule: '*' stands for one chunk without spaces.</summary>
    private static bool Matches(string pattern, string id) =>
        System.Text.RegularExpressions.Regex.IsMatch(id, "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", "(\\S+)") + "$");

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
