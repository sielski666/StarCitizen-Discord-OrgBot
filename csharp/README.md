# OrgBot (C#)

A modular Discord bot for Star Citizen orgs, written in C# on .NET 10 with [Discord.Net](https://github.com/discord-net/Discord.Net).

**Members never type commands.** An admin runs `/setup start` once in a channel, and the bot posts an **Org Menu** with a button
for each feature. Everything after that is buttons, short forms and dropdowns. Each person only sees the buttons they're
allowed to use, and anything that can't be undone asks "Are you sure?" first.

The **core** is a small, stable base: it connects to Discord, hosts a web API, stores data, and signs members in.
**Every feature is an add-on**: a separate DLL in its own folder that the core finds and loads at start-up.

| To... | Do this |
|---|---|
| Turn a feature off (keeps its data) | Org Menu → **Admin** → **Turn off ...**. Takes effect immediately and is remembered after restarts. |
| Turn it back on | Org Menu → **Admin** → **Turn on ...** |
| Change a feature's settings | Org Menu → **Admin** → **... settings** (pick channels and roles from dropdowns) |
| Remove a feature completely | Delete its folder from `modules/` and restart. Or list its id under `Modules:Disabled` to skip it without deleting files. |
| Install a feature | Copy its folder into `modules/` and restart. |

When a feature is off, its button disappears from the Org Menu, its old buttons answer "switched off", its web routes
answer 404, and its live connections (for example open overlays) are closed. A feature that crashes on start-up is
switched off on its own, and the rest of the bot keeps running.

```
csharp/
├── src/
│   ├── OrgBot.Abstractions/   the contract add-ons build against (IBotModule, menus, event bus, DB, settings, wallet)
│   └── OrgBot.Core/           the bot itself (OrgBot.exe)
├── modules/
│   ├── OrgBot.Modules.Jobs/      add-on: job board with crew payouts
│   ├── OrgBot.Modules.Treasury/  add-on: org aUEC balance, history and member earnings
│   └── OrgBot.Modules.Overlay/   add-on: backend for the in-game overlay app
└── tests/OrgBot.Tests/
```

## How members use it

```
Org Menu (pinned)                 [ Jobs ] [ Treasury ] [ Admin ]
 └─ Jobs        (private page)    [ Post a job ] [ Find a job ] [ My jobs ] [ Approve payouts ]*
     └─ Job card (public)         [ Join crew ] [ Leave crew ] [ Mark complete ] [ Cancel job ]
                                  → after Mark complete: [ Approve payout ]* [ Cancel job ]
 └─ Treasury    (private page)    [ My earnings ] [ Add money ]* [ Take money out ]* [ Correct the balance ]* [ History ]*
 └─ Admin                         [ Turn off Jobs ] [ Jobs settings ] [ Turn on Treasury ] ...
                                                                       * only shown to Finance / admins
```

A job's life: **Post a job** (form: name, reward, crew size, details) → members press **Join crew** → the poster presses
**Mark complete** → Finance presses **Approve payout**, checks who gets what, and confirms → the reward is taken from the
treasury and split evenly across the crew. Each member can see what they've earned under **Treasury → My earnings**.
If the treasury is short, nothing is paid and the job waits until Finance adds money. If the Treasury feature is off,
**Approve payout** just marks the job paid, and the crew is paid in-game.

Amounts can be typed the way people say them: `250000`, `250,000`, `250k`, `1.5m`.

## What the core gives every add-on

| Service | What it's for |
|---|---|
| `DiscordSocketClient` | The live Discord connection (Discord.Net). |
| `IAddonMenu` | The add-on's button in the Org Menu, its private page, and its settings page in Admin. |
| Buttons and forms | Any `InteractionModuleBase<SocketInteractionContext>` class in an add-on is registered automatically. |
| `IAddonSettings` | Settings admins pick from dropdowns (channels, roles), saved per add-on. |
| `IAddonServices` | Services add-ons offer each other (like the treasury's `IOrgWallet`), only while their provider is on. |
| `IOrgEventBus` | Publish/subscribe between add-ons (`job.paid`, `treasury.updated`, ...). Add-ons never reference each other directly. |
| `IOrgGuild` | The org's Discord server, plus member lookup. |
| `IDbConnectionFactory` | Shared SQLite database. Each add-on owns tables prefixed with its id. |
| Web host | `IWebModule.MapEndpoints` adds HTTP/WebSocket routes. |
| Member sign-in | "Log in with Discord" (`/auth/login`). Protect routes with `.RequireAuthorization(OrgPolicies.Member)`. |
| `ILoadedModules` | Check whether another add-on is installed and switched on. |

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
   dotnet build        # also builds the add-ons into artifacts/modules/
   dotnet run --project src/OrgBot.Core
   ```
5. In Discord, in the channel where the menu should live, run **`/setup start`** (needs Manage Server) and pin the message.
6. Press **Admin** → **Treasury settings** to pick the Finance role, and **Jobs settings** to pick the job board channel.

Without a token, the bot still starts its web API. That's handy for working on add-ons.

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

**First time? Follow the checklist in [docs/START-HERE.md](docs/START-HERE.md).**
**To let members sign in to the overlay, follow [docs/HOSTING.md](docs/HOSTING.md)** (or [docs/FLY.md](docs/FLY.md) to host on Fly.io): a free tunnel from your own PC
for testing, or an always-on server with HTTPS.

Run `OrgBot` from inside that folder. Data (the SQLite database and the key files that sign login tokens) goes in `data/`.
Back that folder up, and keep it private.

## Configuration

`appsettings.json` lists every setting. Things admins change day to day (channels, roles) are **not** here: they're picked
from dropdowns under **Admin** in the Org Menu.

| Setting | Meaning |
|---|---|
| `Discord:Token` | Bot token. |
| `Discord:GuildId` | Your org's server id. `/setup start` registers there instantly (global registration can take an hour). |
| `Urls` | Where the web API listens (default `http://localhost:5080`). |
| `Modules:Directory` | Folder of add-on folders (default `modules`). |
| `Modules:Enabled` / `Modules:Disabled` | Allow-list / block-list of add-on ids, checked at start-up. Excluded add-ons aren't loaded at all. For day-to-day on/off, use the Admin button. |
| `Modules:Settings:<id>` | Each add-on's fixed settings (for example `jobs:MaxCrewSize`, `treasury:AllowNegative`). |
| `Auth:ClientId`, `Auth:ClientSecret`, `Auth:RedirectUri` | Discord OAuth2 for member sign-in. Register `RedirectUri` under **OAuth2 → Redirects** in the portal. |
| `Web:AllowedOrigins` | Browser origins allowed to call the API (the overlay app). |

## Writing an add-on

1. Copy `modules/OrgBot.Modules.Treasury` to `modules/OrgBot.Modules.YourThing`, rename the `.csproj`, and delete the treasury files.
   `modules/Directory.Build.props` already makes it a plugin that references only `OrgBot.Abstractions`.
2. Add it to the solution: `dotnet sln add modules/OrgBot.Modules.YourThing`.
3. Implement `IBotModule` (or `IWebModule` for HTTP routes), a menu page, and button handlers:

```csharp
public sealed class FleetModule : IBotModule
{
    public ModuleInfo Info { get; } = new("fleet", "Fleet", "1.0.0", "Who owns which ships.");

    public void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddSingleton<FleetService>();
        services.AddSingleton<IAddonMenu, FleetMenu>(); // adds a "Fleet" button to the Org Menu
    }

    // Called at start-up AND every time an admin turns the add-on back on, so it must work after StopAsync.
    public Task StartAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<FleetService>().EnsureSchemaAsync(ct);

    // Called at shutdown and when an admin turns it off: undo what StartAsync set up.
    public Task StopAsync(IServiceProvider services, CancellationToken ct) => Task.CompletedTask;
}

public sealed class FleetMenu(FleetService fleet) : IAddonMenu
{
    public string AddonId => "fleet";
    public string Label => "Fleet";

    public async Task<MenuPage> BuildAsync(IGuildUser member, CancellationToken ct) => new(
        new EmbedBuilder().WithTitle("Fleet").WithDescription($"{await fleet.CountAsync()} ships registered.").Build(),
        new ComponentBuilder().WithButton("Add my ship", CustomIds.For("fleet", "add"), ButtonStyle.Success).Build());
}

public sealed class FleetButtons(FleetService fleet) : InteractionModuleBase<SocketInteractionContext>
{
    [ComponentInteraction("fleet:add", ignoreGroupNames: true)]
    public Task AddAsync() => RespondAsync("...", ephemeral: true);
}
```

Rules of thumb:
- **Buttons, not slash commands.** Every button, dropdown and form id must start with your add-on id (`fleet:add`);
  use `CustomIds.For`. That's how the core blocks them while the add-on is off.
- Only show a member the buttons they may use, and still check permission when a button is pressed.
- Use a form (`IModal`) for typed input, `AmountParser` for money, and an "Are you sure?" step before anything permanent.
- Make `StartAsync`/`StopAsync` undo each other cleanly, because admins can flip an add-on on and off at any time.
- Don't reference another add-on's project. Use `IOrgEventBus`, or a shared capability interface in Abstractions (like `IOrgWallet`).
- Prefix your tables and routes with your add-on id, and send Discord ids to browsers as strings.
- Your own NuGet packages are fine. They load from your add-on's folder, isolated from other add-ons.

## Built-in add-ons

### Jobs (`jobs`)
Buttons described above. Job cards are posted in the job board channel (or where **Post a job** was pressed if none is set)
and update themselves, including when changes come from the overlay.
- **Who can do what:** anyone can post and join. The poster or a job admin can mark complete or cancel.
  Finance approves payouts; if the Treasury feature is off, job admins mark jobs paid instead.
- **Settings (Admin → Jobs settings):** job board channel, job admin role. Fixed setting: `MaxCrewSize`.
- **API:** `GET /jobs/api/open`, `POST /jobs/api/{id}/accept`, `POST /jobs/api/{id}/leave`.
- **Events:** `job.posted`, `job.crew_joined`, `job.crew_left`, `job.completed`, `job.paid` (with each member's share), `job.cancelled`.

### Treasury (`treasury`)
- **Everyone:** balance, and **My earnings** (what the org has paid them).
- **Finance or server admins:** **Add money**, **Take money out**, **Correct the balance** (each a short form with an optional note), and **History**.
- Pays other features' payouts through `IOrgWallet`. A payout is all or nothing: if the balance can't cover it, nobody is paid.
- **Settings (Admin → Treasury settings):** Finance role, announcement channel. Fixed setting: `AllowNegative`.
- **API:** `GET /treasury/api/status`. **Events:** `treasury.updated`, `treasury.payout` (sent only to the people paid).

### Overlay (`overlay`)
The backend for the in-game overlay app. It mirrors Discord permissions, so members only see channels they can open in Discord.

| Route | |
|---|---|
| `GET /overlay/api/channels` | Text channels the member can read (`ChannelIds` setting narrows this further). |
| `GET /overlay/api/channels/{id}/messages[?before=msgId]` | Recent messages. |
| `POST /overlay/api/channels/{id}/messages` `{ "content": "..." }` | Posts under the member's name and avatar through a bot-owned webhook. `@everyone` and role pings are blocked. |
| `GET /overlay/api/voice` | Voice channels and who's in them (with mute/deafen). |
| `GET /overlay/ws?access_token=...` | WebSocket of `{ "type", "data" }` frames: `hello`, `message.created`, `message.updated`, `message.deleted`, `voice.updated`, `org.event` (anything from the event bus). Send `{"type":"ping"}` for `pong`. |

Who is *speaking* isn't visible to bots, so the overlay shows who is in each channel but not who is talking.

### Members Portal (`portal`)
A **Members Portal** button in the Org Menu that opens the org's members website (by default the
[ArmorEx Members Portal](https://armorex.org/members/), set in `Modules:Settings:portal`). Admins change it under
**Admin** → **Members Portal** → **Settings** → **Change portal**. Only `https://` addresses are accepted. Members log in on
the site itself; the bot never sees those logins. `GET /portal/api` returns `{ name, url }` for signed-in members.

The overlay's **Portal** tab doesn't need this add-on, or the bot at all: see below.

### Member sign-in (core)
1. The overlay app opens `/auth/login?redirect=http://127.0.0.1:<port>/done` in the browser.
2. Discord asks the member to approve. Only the `identify` scope is used, so the app gets no access to their messages or servers.
3. `/auth/callback` checks they are in the org's server, then redirects to `.../done#token=...`.
4. The app sends `Authorization: Bearer <token>` on API calls (or `?access_token=` for the WebSocket).

Tokens last 7 days (`Auth:TokenLifetime`). Redirects are limited to loopback addresses by default (`Auth:AllowedAppRedirects`).

## The overlay app (`src/OrgBot.Overlay`)

A see-through window that sits on top of Star Citizen, styled like a comms handset, with its tabs in a slim row across
the top. Run the game in **Borderless** mode, or the game draws over it.

- **Comms:** pick a channel, read it live and reply. Replies appear in Discord under your own name. Unread counts are on
  the tab, and a pop-up and a chime come when someone @mentions you. Press 🔔 on a channel to get a pop-up for every message.
- **Voice:** who is in which voice channel, with mute and deafen. Audio stays in Discord.
- **Jobs:** open jobs and events, with Join and Leave buttons. *Switched off in the overlay for now*
  (`MainViewModel.JobsTabEnabled`); jobs still work in Discord.
- **Me:** your level and progress, Org Credits, reputation, IOUs owed to you, stocks, and the org treasury. *Switched off
  in the overlay for now* (`MainViewModel.MeTabEnabled`). **⏻** in the header signs out.
- **Portal:** the org's members website (the [ArmorEx Members Portal](https://armorex.org/members/) by default) in its own
  window on top of the game, sized to most of the screen the first time (then wherever you leave it; **▢** or a
  double-click on its title bar fills the screen). It **works without the bot**: no sign-in to the overlay, just **Login with Discord** on the
  site, which is remembered next time. It uses Microsoft Edge WebView2, which is built into Windows 10 and 11, and
  **Open in my browser** is always there as a fallback. Change `PortalName` and `PortalUrl` in `settings.json` for
  another site (https only), or empty `PortalUrl` to hide the tab. The portal window hides with F9 and auto-hide.
  The whole site is forced into **the overlay's look**: the page sits in the overlay's inset screen with teal corner
  brackets, menus look like the overlay's tabs, small headings are mono labels, and cards, buttons, inputs, tables and
  pop-ups use the overlay's colours (`Platform/PortalTheme.css`, which also sets the members portal app's own colour
  settings). `Platform/PortalTheme.js` then recolours anything the site's scripts colour in, including pages that load
  after you log in: white and grey panels go dark, blue and purple go teal, dark text goes light. Only inside the portal
  window and only on the portal's own site: Discord's login pages and the real website are untouched. **◐** in the portal's title bar switches to the website's own design and
  back (remembered as `PortalTheme` in `settings.json`). If the page stays black or white, **⚠** switches to safe
  mode (WebView2 without the graphics card, `PortalSafeRendering`) and reopens the portal. Problems show in the window
  with **Try again** and **Open in my browser**, and are logged to `%LOCALAPPDATA%\OrgBotOverlay\portal.log`.
- **F10** switches between *click-through* (the mouse goes to the game) and *interactive* (use the overlay). Drag the
  header to move it, the corner to resize it, and **GLASS − / +** to make it more or less see-through.
- **F9** hides or shows the whole overlay.
- **Auto-hide:** while Star Citizen is running, the overlay hides when you alt-tab to another program and comes back when
  you return to the game. When the game isn't running it stays on the desktop. The keys (`ToggleKey`, `HideKey`, as
  Windows virtual-key codes), `AutoHide` and `GameProcess` can be changed in `settings.json`.
- The game must be in **Borderless** (or Windowed) mode. In exclusive Fullscreen nothing can draw on top of it.
- Tabs for features the org has switched off are hidden, and appear as soon as an admin switches them on.

**Sign-in:** enter the bot's address and press **Sign in with Discord**. The browser opens, you approve, and the overlay
remembers you for 7 days. The token is stored encrypted for your Windows user, in `%APPDATA%\OrgBotOverlay\settings.json`.
For sign-in to work, the bot needs `Auth:ClientId`, `Auth:ClientSecret` and `Auth:RedirectUri` set, and it must be reachable
from members' PCs (`Urls`, normally behind HTTPS). Step by step: [docs/HOSTING.md](docs/HOSTING.md).

**Build it for members:**

```bash
dotnet publish src/OrgBot.Overlay -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o out/overlay
```

That makes one `OrgBotOverlay.exe` that runs without .NET installed. Everything that isn't drawing (the API client, sign-in,
the live feed with automatic reconnects, and the overlay's state) lives in `src/OrgBot.Overlay.Client` and is covered by tests.

## Tests

```bash
cd csharp && dotnet test
```

The tests cover add-on loading, isolation, dependencies and switching on/off; settings; sign-in tokens; the job and payout rules;
the treasury, IOUs, accounts and stocks; which buttons each screen shows to whom; that every button and form has a handler; a full
boot of the host that loads the real add-on folders and talks to the overlay WebSocket; and the overlay app's client (its state,
sign-in, saved settings, and a live session against the real host).

## Status compared with the Python bot

Everything from the Python bot has been carried over as add-ons, each of which can be switched off:
jobs and event jobs with attendance, the treasury, IOUs (bonds), accounts with reputation, levels, tiers and tier roles,
stocks with cash-outs, and the setup check (Admin → **Health check** → **Fix it for me**). The overlay app is new.
