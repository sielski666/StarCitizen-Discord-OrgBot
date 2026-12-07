# Hosting the bot on Fly.io

The bot runs on Fly.io as a small always-on machine with a permanent address, `https://<app name>.fly.dev`. That
address never changes, so there's no tunnel to restart and members don't have to sign in again after a restart.
The database is kept on a Fly volume, so it survives restarts and updates.

Fly.io bills by use and needs a payment card on the account. This bot needs one small machine (shared CPU, 512 MB)
and a 1 GB volume. Check <https://fly.io/docs/about/pricing/> for the current prices.

> **Only one copy of the bot may run.** Stop the bot on your PC (and its tunnel) before the Fly.io one starts, or
> both will answer every button.

## Way 1: Launch from GitHub (no install)

1. **Discord Developer Portal** first: <https://discord.com/developers/applications> → **The Operator** → **OAuth2** →
   **Redirects** → **Add Redirect** → `https://ghosted-legion-orgbot.fly.dev/auth/callback` (with your app name if you
   pick a different one) → **Save Changes**.
2. On fly.io: **Launch an app** → **Launch from GitHub** → pick `sielski666/StarCitizen-Discord-OrgBot`.
3. Check its settings before deploying:
   - **Branch:** `claude/star-citizen-discord-overlay-vtr737` (the C# bot isn't on `main` yet).
   - **App name:** `ghosted-legion-orgbot`. If you change it, change the Redirect in step 1 to match, and add an
     environment variable `ORGBOT_Auth__RedirectUri` = `https://<your name>.fly.dev/auth/callback`.
   - **Region:** London (lhr). **Memory:** 512 MB. One machine.
   - It reads `fly.toml` and `Dockerfile` from the top of the repository; leave the working directory as the top.
   - **Secrets** (or "Environment variables", marked secret):
     - `ORGBOT_Discord__Token` = the bot token
     - `ORGBOT_Auth__ClientSecret` = the OAuth2 client secret
4. **Deploy**. The first build takes a few minutes.
5. If the bot keeps restarting with a volume error, create the volume: on the app's page, **Volumes** → **Create**,
   name `orgbot_data`, 1 GB, region lhr (or `fly volumes create orgbot_data --size 1 --region lhr`). Then redeploy.

## Way 2: From your PC with the Fly command-line tool

1. In **PowerShell**: `iwr https://fly.io/install.ps1 -useb | iex`, reopen PowerShell, then `fly auth login`.
2. Download the branch `claude/star-citizen-discord-overlay-vtr737` from GitHub (**Code** → **Download ZIP**), unzip
   it, and `cd` into the unzipped folder (the top folder, the one with `fly.toml` in it).
3. Create the app and its storage (if the name is taken, change it in `fly.toml` in two places: `app = "…"` and the
   `ORGBOT_Auth__RedirectUri` line):

   ```powershell
   fly apps create ghosted-legion-orgbot
   fly volumes create orgbot_data --size 1 --region lhr --app ghosted-legion-orgbot
   ```

4. Add the secrets (real values in place of `PASTE…`, keep the quotes):

   ```powershell
   fly secrets set --stage ORGBOT_Discord__Token="PASTE_BOT_TOKEN" ORGBOT_Auth__ClientSecret="PASTE_CLIENT_SECRET"
   ```

5. Add the Redirect in the Discord Developer Portal, as in Way 1 step 1.
6. Deploy: `fly deploy`, then `fly scale count 1`.

## Check it

Open `https://ghosted-legion-orgbot.fly.dev/health`. You should see `{"status":"ok","discord":"Connected"}`. The bot's
log is on the app's page under **Logs** (or `fly logs`).

## 7. Use it

- In the overlay, **Bot address** is `https://ghosted-legion-orgbot.fly.dev` (with your app name).
- The database starts empty on Fly, so run **`/setup start`** in Discord once and redo the admin settings, as in
  [START-HERE.md](START-HERE.md) step 6.

## Updating

Launched from GitHub: Fly can redeploy on every push to the branch (turn it on in the app's GitHub settings), or press **Deploy** again. From your PC: download the newer code and run `fly deploy` in its top folder. The database stays either way.

## Troubleshooting

| Problem | Fix |
|---|---|
| `/health` shows `"discord":"Disconnected"` | The token is wrong or missing: `fly secrets set ORGBOT_Discord__Token="…"` (this restarts the bot). Check `fly logs`. |
| Discord says **Invalid OAuth2 redirect_uri** | The Redirect in the Developer Portal and `ORGBOT_Auth__RedirectUri` in `fly.toml` must match exactly. After changing it, redeploy. |
| Every button answers twice | Two copies are running: `fly scale count 1`, and make sure the bot isn't also running on your PC. |
| `fly deploy` says the volume is missing | Create the `orgbot_data` volume (Way 1 step 5) (same region as `primary_region`). |
