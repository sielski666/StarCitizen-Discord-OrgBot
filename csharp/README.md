# OrgBot (C#)

A modular Discord bot for Star Citizen orgs, written in C# on .NET 10 with [Discord.Net](https://github.com/discord-net/Discord.Net).

The **core** is a small, stable base: it connects to Discord, hosts a web API, stores data, and signs members in.
**Every feature is an add-on**: a separate DLL in its own folder that the core finds and loads at start-up.

| To... | Do this |
|---|---|
| Turn an add-on off (keeps its data) | `/addons disable <name>` in Discord. Takes effect immediately and is remembered after restarts. |
| Turn it back on | `/addons enable <name>` |
| See what's installed and what's on | `/addons list` |
| Remove an add-on completely | Delete its folder from `modules/` and restart. Or list its id under `Modules:Disabled` to skip it without deleting files. |
| Install an add-on | Copy its folder into `modules/` and restart. |

When an add-on is off, its slash commands disappear from Discord, its web routes answer 404, and its live connections
(for example open overlays) are closed. An add-on that crashes on start-up is switched off on its own, and the rest of
the bot keeps running.

```
csharp/
├── src/
│   ├── OrgBot.Abstractions/   the contract modules build against (IBotModule, event bus, DB, auth helpers)
│   └── OrgBot.Core/           the bot itself (OrgBot.exe)
├── modules/
│   ├── OrgBot.Modules.Jobs/      add-on: org job board
│   ├── OrgBot.Modules.Treasury/  add-on: org aUEC balance and its history
│   └── OrgBot.Modules.Overlay/   add-on: backend for the in-game overlay app
└── tests/OrgBot.Tests/
```

## What the core gives every module

| Service | What it's for |
|---|---|
| `DiscordSocketClient` | The live Discord connection (Discord.Net). |
| Slash commands | Any `InteractionModuleBase<SocketInteractionContext>` class in a module is registered automatically. |
| `IOrgGuild` | The org's Discord server, plus member lookup. |
| `IOrgEventBus` | Publish/subscribe between modules (`job.posted`, `event.started`, ...). Modules never reference each other directly. |
| `IDbConnectionFactory` | Shared SQLite database. Each module owns tables prefixed with its id. |
| Web host | `IWebModule.MapEndpoints` adds HTTP/WebSocket routes. |
| Member sign-in | "Log in with Discord" (`/auth/login`). Protect routes with `.RequireAuthorization(OrgPolicies.Member)`. |
| `ILoadedModules` | Check whether another add-on is installed and switched on, for optional integrations. |

Core commands: `/ping`, and `/addons list|enable|disable` (needs Manage Server). Everything else comes from add-ons.

## Quick start

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
2. In the [Discord Developer Portal](https://discord.com/developers/applications), create an application, then:
   - **Bot** tab: copy the token, and turn on **Server Members Intent** and **Message Content Intent**.
   - **OAuth2 → URL Generator**: scopes `bot` + `applications.commands`; permissions *View Channels, Send Messages,
     Read Message History, Embed Links, Manage Webhooks*. Open the URL to invite the bot to your server.
3. Create `csharp/src/OrgBot.Core/appsettings.Local.json` (git-ignored) with your secrets:
   ```json
   {
     "Discord": { "Token": "YOUR_BOT_TOKEN", "GuildId": 123456789012345678 },
     "Auth": { "ClientId": "YOUR_APP_ID", "ClientSecret": "YOUR_CLIENT_SECRET" }
   }
   ```
   Every setting can also be set with environment variables prefixed `ORGBOT_`, using `__` for nesting
   (for example `ORGBOT_Discord__Token`).
4. Build and run:
   ```bash
   cd csharp
   dotnet build        # also builds the modules into artifacts/modules/
   dotnet run --project src/OrgBot.Core
   ```
   The log shows each add-on it loaded. Try `/ping`, `/addons list`, `/treasury status` and `/job post` in Discord.

Without a token, the bot still starts its web API. That's handy for working on modules.

### Deploying

`./publish.sh` (Linux/macOS) or `.\publish.ps1` (Windows) builds a ready-to-run folder:

```
publish/
├── OrgBot(.exe)
├── appsettings.json
└── modules/
    ├── OrgBot.Modules.Jobs/
    ├── OrgBot.Modules.Overlay/
    └── OrgBot.Modules.Treasury/
```

Run `OrgBot` from inside that folder. Data (the SQLite database and the key files that sign login tokens) goes in `data/`.
Back that folder up, and keep it private.

## Configuration

`appsettings.json` lists every setting. The main ones:

| Setting | Meaning |
|---|---|
| `Discord:Token` | Bot token. |
| `Discord:GuildId` | Your org's server id. Commands register there instantly (global registration can take an hour). |
| `Urls` | Where the web API listens (default `http://localhost:5080`). |
| `Modules:Directory` | Folder of module folders (default `modules`). |
| `Modules:Enabled` / `Modules:Disabled` | Allow-list / block-list of add-on ids, checked at start-up. Excluded add-ons aren't loaded at all. For day-to-day on/off, use `/addons`. |
| `Modules:Settings:<id>` | Each module's own settings section. |
| `Auth:ClientId`, `Auth:ClientSecret`, `Auth:RedirectUri` | Discord OAuth2 for member sign-in. Register `RedirectUri` under **OAuth2 → Redirects** in the portal. |
| `Web:AllowedOrigins` | Browser origins allowed to call the API (the overlay app). |

## Writing an add-on

1. Copy `modules/OrgBot.Modules.Jobs` to `modules/OrgBot.Modules.YourThing`, rename the `.csproj`, and delete the job files.
   `modules/Directory.Build.props` already makes it a plugin that references only `OrgBot.Abstractions`.
2. Add it to the solution: `dotnet sln add modules/OrgBot.Modules.YourThing`.
3. Implement `IBotModule`, or `IWebModule` if it has HTTP routes:

```csharp
public sealed class TreasuryModule : IWebModule
{
    public ModuleInfo Info { get; } = new("treasury", "Treasury", "1.0.0", "Org bank balance and payouts.")
    {
        DependsOn = [], // e.g. ["jobs"] to start after the jobs module
    };

    public void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.Configure<TreasuryOptions>(context.Configuration); // Modules:Settings:treasury
        services.AddSingleton<TreasuryService>();
    }

    // Called at start-up AND every time an admin runs /addons enable, so it must work after StopAsync.
    public Task StartAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<TreasuryService>().EnsureSchemaAsync(ct);

    // Called at shutdown and on /addons disable: undo what StartAsync set up (event subscriptions, Discord handlers...).
    public Task StopAsync(IServiceProvider services, CancellationToken ct) => Task.CompletedTask;

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/treasury/api/balance", (TreasuryService t) => t.GetBalanceAsync())
                 .RequireAuthorization(OrgPolicies.Member);
}

[Group("treasury", "Org bank")]
public sealed class TreasuryCommands(TreasuryService treasury) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("balance", "Show the org balance.")]
    public async Task BalanceAsync() => await RespondAsync($"{await treasury.GetBalanceAsync():N0} aUEC");
}
```

4. Publish events so other modules (and the overlay) can react without knowing about you:
   `await events.PublishAsync(new OrgEvent("treasury", "treasury.payout", new { amount, to = userId.ToString() }));`

Rules of thumb:
- Make `StartAsync`/`StopAsync` undo each other cleanly, because admins can flip an add-on on and off at any time.
- Don't reference another module's project. Talk through `IOrgEventBus` or HTTP instead.
- Prefix your tables and routes with your module id.
- Send Discord ids to browsers as strings, because JavaScript numbers lose precision on them.
- Your own NuGet packages are fine. They load from your module's folder, isolated from other modules.

## Built-in add-ons

### Treasury (`treasury`)
`/treasury status` (anyone). Finance or admins: `/treasury set`, `/treasury deposit`, `/treasury withdraw` (each with an optional note) and `/treasury history`.
Settings: `FinanceRoleId` (role allowed to change it, besides administrators), `AnnounceChannelId` (post every change there), `AllowNegative`.
API: `GET /treasury/api/status`. Event: `treasury.updated`.

### Jobs (`jobs`)
`/job post title reward crew [details]`, `/job list`, `/job accept id`, `/job leave id`, `/job close id`.
Settings: `AnnounceChannelId` posts new jobs to a channel; `MaxCrewSize`.
API (member sign-in required): `GET /jobs/api/open`, `POST /jobs/api/{id}/accept`, `POST /jobs/api/{id}/leave`.
Events: `job.posted`, `job.crew_joined`, `job.crew_left`, `job.closed`.

### Overlay (`overlay`)
The backend for the in-game overlay app. It mirrors Discord permissions, so members only see channels they can open in Discord.

| Route | |
|---|---|
| `GET /overlay/api/channels` | Text channels the member can read (`ChannelIds` setting narrows this further). |
| `GET /overlay/api/channels/{id}/messages[?before=msgId]` | Recent messages. |
| `POST /overlay/api/channels/{id}/messages` `{ "content": "..." }` | Posts under the member's name and avatar through a bot-owned webhook. `@everyone` and role pings are blocked. |
| `GET /overlay/api/voice` | Voice channels and who's in them (with mute/deafen). |
| `GET /overlay/ws?access_token=...` | WebSocket of `{ "type", "data" }` frames: `hello`, `message.created`, `message.updated`, `message.deleted`, `voice.updated`, `org.event` (anything from the event bus). Send `{"type":"ping"}` for `pong`. |

Who is *speaking* isn't visible to bots. The overlay app gets that from the member's own Discord client through local RPC.

### Member sign-in (core)
1. The overlay app opens `/auth/login?redirect=http://127.0.0.1:<port>/done` in the browser.
2. Discord asks the member to approve. Only the `identify` scope is used, so the app gets no access to their messages or servers.
3. `/auth/callback` checks they are in the org's server, then redirects to `.../done#token=...`.
4. The app sends `Authorization: Bearer <token>` on API calls (or `?access_token=` for the WebSocket).

Tokens last 7 days (`Auth:TokenLifetime`). Redirects are limited to loopback addresses by default (`Auth:AllowedAppRedirects`).

## Tests

```bash
cd csharp && dotnet test
```

The tests cover module discovery, isolation and dependency ordering; sign-in tokens and redirect rules; the job board rules;
and a full boot of the host that loads the real module folders and talks to the overlay WebSocket.

## Status compared with the Python bot

This is a fresh C# base. Done as add-ons so far: treasury, and a simpler job board (no completion/payout confirmation yet).
Still to write as add-ons: job payouts tied to the treasury, bonds, event jobs, account/rep, stocks, cash-outs and setup.
The Python bot in the repository root is unchanged.
