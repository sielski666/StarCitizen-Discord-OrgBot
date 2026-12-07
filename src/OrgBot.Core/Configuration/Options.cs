namespace OrgBot.Core.Configuration;

/// <summary><c>Discord</c> section.</summary>
public sealed class DiscordOptions
{
    /// <summary>Bot token from the Discord Developer Portal. Leave empty to run the web host without Discord.</summary>
    public string Token { get; set; } = "";

    /// <summary>
    /// The org's server. Leave it 0 (the default) and the bot uses the server it has been invited to; while it is in
    /// several (say during a move to a new server), the one it joined most recently. Set it to pin one server.
    /// </summary>
    public ulong GuildId { get; set; }
}

/// <summary><c>Modules</c> section.</summary>
public sealed class ModuleOptions
{
    /// <summary>Folder holding one sub-folder per module. Relative paths are tried against the content root, then the app folder.</summary>
    public string Directory { get; set; } = "modules";

    /// <summary>If not empty, only these module ids are loaded.</summary>
    public List<string> Enabled { get; set; } = [];

    /// <summary>Module ids to skip even if present.</summary>
    public List<string> Disabled { get; set; } = [];
}

/// <summary><c>Data</c> section.</summary>
public sealed class DataOptions
{
    /// <summary>Folder for the database and key files. Relative to the content root.</summary>
    public string Directory { get; set; } = "data";

    public string DatabaseFile { get; set; } = "orgbot.db";
}

/// <summary><c>Auth</c> section: "Log in with Discord" for web add-ons such as the overlay.</summary>
public sealed class AuthOptions
{
    /// <summary>OAuth2 client id (the application id in the Developer Portal).</summary>
    public string ClientId { get; set; } = "";

    public string ClientSecret { get; set; } = "";

    /// <summary>This server's callback, exactly as registered in the Developer Portal, e.g. <c>https://orgbot.example.com/auth/callback</c>.</summary>
    public string RedirectUri { get; set; } = "";

    /// <summary>How long a member stays signed in.</summary>
    public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromDays(7);

    /// <summary>
    /// Where the login may hand the token back to, matched by prefix. The overlay app listens on a local port,
    /// so the defaults allow loopback addresses only.
    /// </summary>
    public List<string> AllowedAppRedirects { get; set; } = ["http://127.0.0.1:", "http://localhost:"];

    public bool IsConfigured => ClientId.Length > 0 && ClientSecret.Length > 0 && RedirectUri.Length > 0;
}

/// <summary><c>Web</c> section.</summary>
public sealed class WebOptions
{
    /// <summary>Browser origins allowed to call the API (the overlay app's origin, a web dashboard, ...).</summary>
    public List<string> AllowedOrigins { get; set; } = ["http://tauri.localhost", "tauri://localhost", "http://localhost:1420"];
}
