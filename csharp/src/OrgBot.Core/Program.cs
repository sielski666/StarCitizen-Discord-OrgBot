using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Data;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Events;
using OrgBot.Abstractions.Modules;
using OrgBot.Abstractions.Security;
using OrgBot.Core.Auth;
using OrgBot.Core.Configuration;
using OrgBot.Core.Data;
using OrgBot.Core.Discord;
using OrgBot.Core.Events;
using OrgBot.Core.Modules;

var builder = WebApplication.CreateBuilder(args);

// appsettings.json < appsettings.{Environment}.json < appsettings.Local.json (git-ignored) < ORGBOT_* env vars
builder.Configuration
    .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables("ORGBOT_");

var config = builder.Configuration;
builder.Services.Configure<DiscordOptions>(config.GetSection("Discord"));
builder.Services.Configure<ModuleOptions>(config.GetSection("Modules"));
builder.Services.Configure<DataOptions>(config.GetSection("Data"));
builder.Services.Configure<AuthOptions>(config.GetSection("Auth"));
builder.Services.Configure<WebOptions>(config.GetSection("Web"));

// ---- Base services every module can use ----
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddSingleton(_ => new DiscordSocketClient(new DiscordSocketConfig
{
    GatewayIntents = GatewayIntents.Guilds
                     | GatewayIntents.GuildMembers      // privileged: enable "Server Members Intent" in the portal
                     | GatewayIntents.GuildMessages
                     | GatewayIntents.MessageContent    // privileged: enable "Message Content Intent" in the portal
                     | GatewayIntents.GuildVoiceStates,
    AlwaysDownloadUsers = true,
    MessageCacheSize = 100,
    LogLevel = LogSeverity.Info,
}));
builder.Services.AddSingleton(sp => new InteractionService(
    sp.GetRequiredService<DiscordSocketClient>().Rest,
    new InteractionServiceConfig { DefaultRunMode = RunMode.Async, UseCompiledLambda = true, LogLevel = LogSeverity.Info }));
builder.Services.AddSingleton<IOrgGuild, OrgGuild>();
builder.Services.AddSingleton<IOrgEventBus, InMemoryEventBus>();

var dataOptions = config.GetSection("Data").Get<DataOptions>() ?? new DataOptions();
var dataDirectory = Path.GetFullPath(dataOptions.Directory, builder.Environment.ContentRootPath);
builder.Services.AddSingleton<IDbConnectionFactory>(
    SqliteConnectionFactory.ForFile(Path.Combine(dataDirectory, dataOptions.DatabaseFile)));

var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("OrgBot")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));
if (OperatingSystem.IsWindows())
{
    dataProtection.ProtectKeysWithDpapi(); // on Linux, protect data/keys with file permissions instead
}
builder.Services.AddSingleton<MemberTokenService>();
builder.Services.AddHttpClient<DiscordOAuthClient>(http => http.BaseAddress = new Uri("https://discord.com/api/v10/"));
builder.Services.AddAuthentication(MemberAuthenticationHandler.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, MemberAuthenticationHandler>(
        MemberAuthenticationHandler.SchemeName, _ => { });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(OrgPolicies.Member, policy => policy.RequireAuthenticatedUser());

var webOptions = config.GetSection("Web").Get<WebOptions>() ?? new WebOptions();
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy
    .WithOrigins([.. webOptions.AllowedOrigins])
    .AllowAnyHeader()
    .AllowAnyMethod()));

// ---- Add-on modules ----
using (var bootLoggerFactory = LoggerFactory.Create(logging => logging.AddConsole()))
{
    var bootLogger = bootLoggerFactory.CreateLogger("OrgBot.Modules");
    var moduleOptions = config.GetSection("Modules").Get<ModuleOptions>() ?? new ModuleOptions();
    var moduleDirectory = ResolveModuleDirectory(moduleOptions.Directory, builder.Environment.ContentRootPath);
    var loaded = new ModuleLoader(bootLogger).LoadFromDirectory(moduleDirectory, moduleOptions);

    foreach (var module in loaded)
    {
        var context = new ModuleContext(
            config.GetSection($"Modules:Settings:{module.Info.Id}"), config, builder.Environment, module.Directory);
        module.Module.ConfigureServices(builder.Services, context);
        bootLogger.LogInformation("Loaded module {Id} ({Name} {Version}) from {Directory}",
            module.Info.Id, module.Info.Name, module.Info.Version, module.Directory);
    }

    var registry = new ModuleRegistry(loaded);
    builder.Services.AddSingleton(registry);
    builder.Services.AddSingleton<ILoadedModules>(registry);
}

builder.Services.AddHostedService<DiscordBotService>();
builder.Services.AddHostedService<ModuleLifecycleService>();

var app = builder.Build();

app.UseCors();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", (DiscordSocketClient client) => Results.Ok(new
{
    status = "ok",
    discord = client.ConnectionState.ToString(),
}));
app.MapGet("/api/modules", (ModuleRegistry modules) => modules.All);
app.MapAuthEndpoints();

foreach (var module in app.Services.GetRequiredService<ModuleRegistry>().Modules)
{
    if (module.Module is IWebModule web)
    {
        web.MapEndpoints(app);
    }
}

app.Run();

static string ResolveModuleDirectory(string configured, string contentRoot)
{
    if (Path.IsPathRooted(configured))
    {
        return configured;
    }

    var fromContentRoot = Path.GetFullPath(configured, contentRoot);
    return Directory.Exists(fromContentRoot) ? fromContentRoot : Path.GetFullPath(configured, AppContext.BaseDirectory);
}

/// <summary>Exposed so integration tests can host the app.</summary>
public partial class Program;
