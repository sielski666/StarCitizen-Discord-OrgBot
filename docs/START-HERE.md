# Start here: first run, step by step

About 20–30 minutes. Tick each box as you go. More detail on any step: [HOSTING.md](HOSTING.md).

## You need

- [ ] `OrgBot-win-x64.zip`: the bot, with Cloudflare's tunnel program (`cloudflared.exe`) included.
- [ ] `OrgBotOverlay-win-x64.zip`: the overlay app (built from its own repository,
      [StarCitizen-Overlay](https://github.com/sielski666/StarCitizen-Overlay)).
- [ ] The bot token (Developer Portal → The Operator → **Bot** → **Reset Token** if you don't have it saved).

> Only one copy of the bot may run at a time. The copy that ran in the Claude session has already stopped.

## 1. Unzip

- [ ] Unzip the bot to `C:\OrgBot`.
- [ ] Unzip the overlay anywhere, for example `C:\OrgBotOverlay`.

> **Just testing on your own PC?** You can skip the tunnel (steps 2 and the tunnel parts of 3–4): use
> `http://localhost:5080` as the address everywhere below, so the Redirect and `RedirectUri` are
> `http://localhost:5080/auth/callback`, and type `http://localhost:5080` into the overlay's **Bot address**. Only your
> own PC can sign in that way; other members need the tunnel address.

## 2. Start the tunnel (window 1)

- [ ] Double-click `C:\OrgBot\start-tunnel.bat` (SmartScreen: **More info** → **Run anyway**).
- [ ] After a few seconds, copy the `https://….trycloudflare.com` address it prints (in a box near the top: select it
      with the mouse, then right-click or Ctrl+C). **Leave this window open.**

## 3. Discord Developer Portal

<https://discord.com/developers/applications> → **The Operator** → **OAuth2**:

- [ ] **Reset Secret** → copy the **Client Secret**.
- [ ] **Redirects** → **Add Redirect** → paste the tunnel address + `/auth/callback`, for example
      `https://some-random-words.trycloudflare.com/auth/callback` → **Save Changes**.

## 4. Fill in the settings

Open `C:\OrgBot\appsettings.Local.json` in Notepad and replace the three `PASTE…` parts. Keep the quotes.

```json
{
  "Discord": { "Token": "the bot token", "GuildId": 1428914033725018254 },
  "Auth": {
    "ClientId": "493717180584689665",
    "ClientSecret": "the client secret",
    "RedirectUri": "https://some-random-words.trycloudflare.com/auth/callback"
  }
}
```

- [ ] Saved.

## 5. Start the bot (window 2)

- [ ] Double-click `C:\OrgBot\start-bot.bat`. If Windows SmartScreen appears: **More info** → **Run anyway**.
      If the firewall asks, **Private networks** is enough.
- [ ] Wait for `[gateway] Ready`.
- [ ] In a browser, open `https://<your tunnel address>/health`. You should see `{"status":"ok","discord":"Connected"}`.

## 6. Set up in Discord

The bot starts with a fresh database, so set it up once:

- [ ] In the channel where the menu should live, run **`/setup start`** and pin the menu. Delete the old menu message
      if there is one.
- [ ] **Admin** → **Treasury settings**: pick the Finance role.
- [ ] **Admin** → **Jobs settings**: pick the job board channel.
- [ ] **Admin** → **Accounts settings**: pick a role for each tier (optional).
- [ ] **Admin** → **Health check**: fix anything it flags.
- [ ] Pin this notice somewhere members will see it (an #info or #rules channel):

      > **About the org bot:** The Operator reads messages in the channels it can see, so they can be shown in the org
      > overlay app, and stores jobs, treasury and account records for the org. The overlay signs in with Discord and
      > only sees your username and avatar. Org Credits and stocks are in-game only and have no real-world value:
      > never buy or sell them for real money.

## 7. Sign in from the overlay

(The **Portal** tab works without any of this. Members who only want the ArmorEx portal just run the overlay.)


- [ ] Run `OrgBotOverlay.exe` (SmartScreen: **More info** → **Run anyway**).
- [ ] Paste the tunnel address into **Bot address** → **Sign in with Discord** → **Authorize** in the browser.
- [ ] Channels, voice, jobs and your account appear.

## 8. Test it

- [ ] Send a message from the overlay and see it arrive in Discord. Send one in Discord and see it appear in the overlay.
- [ ] Join a voice channel and see yourself on the **Voice** tab.
- [ ] Start Star Citizen in **Borderless** mode (Settings → Graphics → Window Mode).
- [ ] **F10**: click-through ↔ interactive.
- [ ] **F9**: hide ↔ show.
- [ ] Alt-tab out of the game: the overlay hides. Back in: it returns.
- [ ] **Portal** tab → **Open the portal** → **Login with Discord** on the site. The ArmorEx Members Portal loads in its
      own window, in the overlay's colours. **◐** switches to the website's own design and back. Close it and open it
      again: you should still be logged in. Press F9: it hides with the overlay.
- [ ] Ask one other member to sign in with the same address.

**If the portal window stays black or white:** click **⚠** in its title bar (safe mode, which draws without the
graphics card); the portal reopens. If it still doesn't load, it shows what went wrong, and
`%LOCALAPPDATA%\OrgBotOverlay\portal.log` has the details: send that file.

Write down anything that doesn't work, with what you pressed and what you saw (a screenshot of the bot window helps).

## Next time

The quick tunnel's address changes every time. Repeat steps 2, 3 (the Redirect only, not the Secret), 4 (only
`RedirectUri`) and 5. Members sign out and sign in with the new address. To stop doing that, move the bot to an
always-on server (HOSTING.md, way B).

To stop everything: close the bot window, then the tunnel window.
