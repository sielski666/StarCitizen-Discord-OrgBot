using System.Text.Json;

namespace OrgBot.Overlay.Platform;

/// <summary>
/// The page script that lays the overlay's look (PortalTheme.css) over the members portal inside the portal window.
/// Only on the portal's own site (with or without "www."), so Discord's login pages and other sites look as normal.
/// The real website is not changed.
/// </summary>
public static class PortalThemeScript
{
    public const string StyleId = "orgbot-theme";

    private static readonly Lazy<string> Css = new(() =>
    {
        using var stream = typeof(PortalThemeScript).Assembly.GetManifestResourceStream("OrgBot.Overlay.PortalTheme.css")
            ?? throw new InvalidOperationException("PortalTheme.css is missing from the overlay.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    public static string Stylesheet => Css.Value;

    /// <summary>Adds the theme on pages of <paramref name="host"/>; safe to run more than once.</summary>
    public static string Apply(string host)
    {
        var site = JsonSerializer.Serialize(BareHost(host));
        var css = JsonSerializer.Serialize(Stylesheet);
        var id = JsonSerializer.Serialize(StyleId);
        // Added as early as possible (no flash of the old look), then moved to the end of <head> once the page has
        // loaded, so it wins over the site's own stylesheets.
        return $$"""
            (function () {
              var h = location.hostname.toLowerCase().replace(/^www\./, '');
              if (h !== {{site}}) return;
              function put() {
                var s = document.getElementById({{id}});
                if (!s) { s = document.createElement('style'); s.id = {{id}}; s.textContent = {{css}}; }
                (document.head || document.documentElement).appendChild(s);
              }
              if (document.documentElement) put();
              if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', put);
              else put();
              window.addEventListener('load', put);
            })();
            """;
    }

    /// <summary>Takes the theme off the page on screen.</summary>
    public static string Remove { get; } =
        $"(function () {{ var s = document.getElementById({JsonSerializer.Serialize(StyleId)}); if (s) s.remove(); }})();";

    public static string BareHost(string host)
    {
        var h = host.Trim().ToLowerInvariant();
        return h.StartsWith("www.", StringComparison.Ordinal) ? h[4..] : h;
    }
}
