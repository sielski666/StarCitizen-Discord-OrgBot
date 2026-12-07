# Hosting the bot on Fly.io

The bot runs on Fly.io as a small always-on machine with a permanent address, `https://<app name>.fly.dev`. That
address never changes, so there's no tunnel to restart and members don't have to sign in again after a restart.
The database is kept on a Fly volume, so it survives restarts and updates.

Fly.io bills by use and needs a payment card on the account. This bot needs one small machine (shared CPU, 512 MB)
and a 1 GB volume. Check <https://fly.io/docs/about/pricing/> for the current prices.

> **Only one copy of the bot may run.** Stop the bot on your PC (and its tunnel) before the Fly.io one starts, or
> both will answer every button.

## 1. Install Fly's command-line tool (Windows)

Open **PowerShell** and run:

```powershell
iwr https://fly.io/install.ps1 -useb | iex
```

Close and reopen PowerShell, then sign in (this opens the browser):

```powershell
fly auth login
```

(No account yet? `fly auth signup`.)

## 2. Get the bot's code

On GitHub, open the repository, switch to the branch `claude/star-citizen-discord-overlay-vtr737`, then
**Code** → **Download ZIP**. Unzip it, and in PowerShell go to its `csharp` folder, for example:

```powershell
cd "$HOME\Downloads\StarCitizen-Discord-OrgBot-claude-star-citizen-discord-overlay-vtr737\csharp"
```

(If you use Git: clone the repository, check out that branch, and `cd csharp`.)

## 3. Create the app

The name becomes the bot address. `fly.toml` uses `ghosted-legion-orgbot`; if Fly says it's taken, pick another
and change it in `fly.toml` in **two** places: `app = "…"` and the `ORGBOT_Auth__RedirectUri` line.

```powershell
fly apps create ghosted-legion-orgbot
fly volumes create orgbot_data --size 1 --region lhr --app ghosted-legion-orgbot
```

## 4. Add the secrets

The bot token and client secret are stored encrypted by Fly, never in files. Put your real values in place of the
`PASTE…` parts and keep the quotes:

```powershell
fly secrets set --stage ORGBOT_Discord__Token="PASTE_BOT_TOKEN" ORGBOT_Auth__ClientSecret="PASTE_CLIENT_SECRET"
```

## 5. Discord Developer Portal

<https://discord.com/developers/applications> → **The Operator** → **OAuth2** → **Redirects** → **Add Redirect**:

```
https://ghosted-legion-orgbot.fly.dev/auth/callback
```

(with your app name), then **Save Changes**. You can remove the old `trycloudflare.com` redirect.

## 6. Deploy

```powershell
fly deploy
fly scale count 1
```

The first deploy builds the bot on Fly's servers (no Docker needed on your PC) and takes a few minutes.
`fly scale count 1` makes sure exactly one copy runs.

Check it: open `https://ghosted-legion-orgbot.fly.dev/health`. You should see `{"status":"ok","discord":"Connected"}`.
The bot's log: `fly logs`.

## 7. Use it

- In the overlay, **Bot address** is `https://ghosted-legion-orgbot.fly.dev` (with your app name).
- The database starts empty on Fly, so run **`/setup start`** in Discord once and redo the admin settings, as in
  [START-HERE.md](START-HERE.md) step 6.

## Updating

Download the newer code (step 2), then in its `csharp` folder run `fly deploy`. The database stays.

## Troubleshooting

| Problem | Fix |
|---|---|
| `/health` shows `"discord":"Disconnected"` | The token is wrong or missing: `fly secrets set ORGBOT_Discord__Token="…"` (this restarts the bot). Check `fly logs`. |
| Discord says **Invalid OAuth2 redirect_uri** | The Redirect in the Developer Portal and `ORGBOT_Auth__RedirectUri` in `fly.toml` must match exactly. After changing `fly.toml`, run `fly deploy`. |
| Every button answers twice | Two copies are running: `fly scale count 1`, and make sure the bot isn't also running on your PC. |
| `fly deploy` says the volume is missing | Run the `fly volumes create` line from step 3 (same region as `primary_region`). |
