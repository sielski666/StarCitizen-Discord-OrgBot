# Hosting the bot so members can sign in to the overlay

> **Using Fly.io?** Follow [FLY.md](FLY.md) instead: it gives the bot a permanent `https://<app>.fly.dev` address.

The overlay app signs members in with Discord, then talks to the bot over the internet. For that to work, the bot
needs two things:

1. **A public `https://` address** that every member's PC can reach.
2. **Discord sign-in settings**: the app's Client ID, Client Secret and that address's `/auth/callback`, registered in
   the Discord Developer Portal.

There are two ways to get there:

| | **A. Your PC + Cloudflare quick tunnel** | **B. A small always-on server** |
|---|---|---|
| Good for | Testing tonight | The whole org, every day |
| Cost | Free | About £4–6 a month (any Linux VPS) |
| Address | Random, changes each time you start the tunnel | Your own, stays the same |
| Bot online | Only while your PC and the two windows are open | All the time |

> **Only run one copy of the bot at a time.** Two copies using the same token both answer every button press, and
> members see "This interaction failed". Stop any other copy (including one started in a Claude session) first.

---

## Step 1 (both ways): Discord Developer Portal

Open <https://discord.com/developers/applications> and pick the bot's application ("The Operator").

1. **OAuth2** page → **Client information**:
   - Copy the **Client ID**.
   - Press **Reset Secret**, confirm, and copy the **Client Secret**. Keep it private, like the bot token.
2. Leave this page open. You'll add the **Redirect** in step 3 once you know the bot's address.
3. **Bot** page: check **Server Members Intent** and **Message Content Intent** are on (they already are for The Operator).

---

## Way A: tonight, on your Windows PC

You need the `OrgBot-win-x64.zip` package (a ready-built bot, nothing to install), or build it yourself with
`.\publish.ps1 -Runtime win-x64` (needs the .NET 10 SDK).

### A1. Start a Cloudflare quick tunnel

1. Download `cloudflared-windows-amd64.exe` from
   <https://github.com/cloudflare/cloudflared/releases/latest> and rename it to `cloudflared.exe`.
2. Open a Command Prompt in that folder and run:
   ```
   cloudflared tunnel --url http://localhost:5080
   ```
3. After a few seconds it prints an address like `https://some-random-words.trycloudflare.com`. **Copy it.** Leave
   this window open: closing it takes the address away.

### A2. Register the address with Discord

In the Developer Portal → **OAuth2** → **Redirects** → **Add Redirect**, enter your address followed by `/auth/callback`:

```
https://some-random-words.trycloudflare.com/auth/callback
```

Press **Save Changes**.

### A3. Configure and start the bot

1. Unzip `OrgBot-win-x64.zip` somewhere permanent, for example `C:\OrgBot`.
2. Open `appsettings.Local.json` in Notepad and fill in the blanks:
   ```json
   {
     "Discord": { "Token": "BOT TOKEN" },
     "Auth": {
       "ClientId": "CLIENT ID",
       "ClientSecret": "CLIENT SECRET",
       "RedirectUri": "https://some-random-words.trycloudflare.com/auth/callback"
     }
   }
   ```
   Keep the quotes. `RedirectUri` must match what you registered in A2 **exactly**.
3. Double-click **`start-bot.bat`**. Windows may ask about the firewall; the bot only needs to be reachable by the
   tunnel on the same PC, so **Private networks** is enough (or Cancel).
4. Wait for `[gateway] Ready` in the window. Check it by opening `https://some-random-words.trycloudflare.com/health`
   in a browser.

### A4. Sign in from the overlay

1. Run `OrgBotOverlay.exe`.
2. In **Bot address**, paste `https://some-random-words.trycloudflare.com` and press **Sign in with Discord**.
3. Your browser opens Discord. Press **Authorize**. The browser says you can close it, and the overlay fills with your
   channels.

Other members do the same with the same address, while your PC, the tunnel and the bot are running.

### Every time after that

A quick tunnel gets a **new address each time** you start it. Each time:
1. Start `cloudflared tunnel --url http://localhost:5080` and copy the new address.
2. Add it as a Redirect in the portal (you can delete old ones).
3. Change `RedirectUri` in `appsettings.Local.json`, then start the bot.
4. Members enter the new address in the overlay (sign out → change address → sign in).

To keep the same address, use a **named** Cloudflare tunnel with a domain you own
(<https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/get-started/>) or Way B.

---

## Way B: an always-on Linux server

Any small VPS works (1 CPU, 1 GB RAM: Hetzner, OVH, DigitalOcean, Oracle's free tier…), running Ubuntu or Debian.
You also need a name pointing at it. A domain you own works, or a free one from <https://www.duckdns.org>.

### B1. Point a name at the server

Create a DNS **A record**, for example `orgbot.yourdomain.com`, pointing to the server's IP address.

### B2. Put the bot on the server

On your PC (or the server, if it has the .NET 10 SDK), in the repository's top folder:

```bash
RID=linux-x64 ./publish.sh publish
```

Copy the `publish` folder to the server as `/opt/orgbot`, then:

```bash
sudo useradd --system --home /opt/orgbot orgbot
sudo chown -R orgbot:orgbot /opt/orgbot
sudo chmod 700 /opt/orgbot
```

Install the ASP.NET Core 10 runtime on the server (<https://learn.microsoft.com/dotnet/core/install/linux>).

### B3. Settings

Create `/opt/orgbot/appsettings.Local.json` (owned by `orgbot`, `chmod 600`):

```json
{
  "Urls": "http://127.0.0.1:5080",
  "Discord": { "Token": "BOT TOKEN" },
  "Auth": {
    "ClientId": "CLIENT ID",
    "ClientSecret": "CLIENT SECRET",
    "RedirectUri": "https://orgbot.yourdomain.com/auth/callback"
  }
}
```

Add the same `RedirectUri` under **OAuth2 → Redirects** in the Developer Portal.

### B4. Run it as a service

`/etc/systemd/system/orgbot.service`:

```ini
[Unit]
Description=Star Citizen org bot
After=network-online.target
Wants=network-online.target

[Service]
User=orgbot
WorkingDirectory=/opt/orgbot
ExecStart=/opt/orgbot/OrgBot
Restart=always
RestartSec=5
Environment=ASPNETCORE_ENVIRONMENT=Production

[Install]
WantedBy=multi-user.target
```

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now orgbot
journalctl -u orgbot -f          # watch the log; Ctrl+C to stop watching
```

### B5. HTTPS with Caddy

Caddy gets and renews the certificate by itself, and passes the overlay's live connection (WebSocket) through.

```bash
sudo apt install -y caddy
```

`/etc/caddy/Caddyfile`:

```
orgbot.yourdomain.com {
    reverse_proxy 127.0.0.1:5080
}
```

```bash
sudo systemctl reload caddy
sudo ufw allow 80,443/tcp        # if the firewall is on; keep 5080 closed
```

Check `https://orgbot.yourdomain.com/health` in a browser, then sign in from the overlay with
`orgbot.yourdomain.com`.

### Updating and backups

- **Update:** publish again, stop the service (`sudo systemctl stop orgbot`), copy the new files over everything
  **except** `data/` and `appsettings.Local.json`, start it again.
- **Back up `data/`.** It holds the database (jobs, treasury, accounts…) and the keys that sign members' logins.
  Losing the keys only signs everyone out; losing the database loses the org's records.

---

## Moving from one host to another

Copy the `data/` folder across with the bot. Otherwise the new copy starts with an empty database, and admins need to
pick the channels and roles under **Admin** again. Everyone has to sign in to the overlay again either way if the
address changes.

## When sign-in doesn't work

| What you see | Fix |
|---|---|
| "Login is not configured" | `ClientId`, `ClientSecret` or `RedirectUri` is empty. Check `appsettings.Local.json` and restart the bot. |
| Discord says **Invalid OAuth2 redirect_uri** | The `RedirectUri` in the settings and the Redirect in the portal differ. They must match character for character, including `https://` and `/auth/callback`. |
| "Discord did not accept the login" | Wrong Client Secret, or it was reset after you copied it. Reset it again and paste the new one. |
| "You need to be a member of the org's Discord server" | Sign in with a Discord account that's in the org's server (the server the bot was invited to most recently). |
| "Login session did not match" | The login started on a different address than it finished on. Use the same address in the overlay as in `RedirectUri`. |
| Overlay says it can't reach the bot | The tunnel or Caddy isn't running, or the address in the overlay is old. Open `/health` in a browser to check. |
| Buttons in Discord say "This interaction failed" | Two copies of the bot are running with the same token. Stop one. |

## Moving the bot to a new server (e.g. from a test server to the org's)

The bot works out its server by itself, so moving needs no settings:

1. Invite the bot to the new server with this link (you need **Manage Server** there):
   <https://discord.com/oauth2/authorize?client_id=493717180584689665&scope=bot%20applications.commands&permissions=318633004112>
   If Discord says the bot can't be added, check on the Developer Portal's **Bot** page that **Requires OAuth2 Code
   Grant** is off, and that you're signed in as the app's owner if **Public Bot** is off.
2. It moves over straight away: slash commands appear there and disappear from the old one, and only members of the
   new server can sign in to the overlay (anyone signed in through the old server is asked to sign in again).
3. In the new server run `/setup start` and press **Fix it for me** to create the channels.
4. Kick the bot from the old server when you're done.

Records (jobs, treasury, stocks…) are kept per server, so the test server's ones don't carry over.
Turn **Public Bot** off in the Developer Portal (Bot page) so nobody else can invite it and pull it to their server.
