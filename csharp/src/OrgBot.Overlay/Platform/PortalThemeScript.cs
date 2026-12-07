using System.Text.Json;

namespace OrgBot.Overlay.Platform;

/// <summary>
/// The page script that forces the overlay's look over the members portal inside the portal window:
/// PortalTheme.css for the look, and PortalTheme.js to recolour whatever the site's own scripts colour in.
/// Only on the portal's own site (with or without "www."), so Discord's login pages and other sites look as normal.
/// The real website is not changed.
/// </summary>
public static class PortalThemeScript
{
    public const string StyleId = "orgbot-theme";

    private static readonly Lazy<string> Css = new(() => Resource("OrgBot.Overlay.PortalTheme.css"));
    private static readonly Lazy<string> Js = new(() => Resource("OrgBot.Overlay.PortalTheme.js"));

    public static string Stylesheet => Css.Value;

    public static string Recolour => Js.Value;

    /// <summary>Puts the theme on pages of <paramref name="host"/>; safe to run more than once.</summary>
    public static string Apply(string host) =>
        $$"""
        (function (site, css, id) {
          if (location.hostname.toLowerCase().replace(/^www\./, '') !== site) return;
        {{Recolour}}
        })({{JsonSerializer.Serialize(BareHost(host))}}, {{JsonSerializer.Serialize(Stylesheet)}}, {{JsonSerializer.Serialize(StyleId)}});
        """;

    /// <summary>Takes the theme off the page on screen and puts the site's own colours back.</summary>
    public static string Remove { get; } =
        "(function () { if (window.__orgbotTheme) window.__orgbotTheme.off(); " +
        $"var s = document.getElementById({JsonSerializer.Serialize(StyleId)}); if (s) s.remove(); }})();";

    public static string BareHost(string host)
    {
        var h = host.Trim().ToLowerInvariant();
        return h.StartsWith("www.", StringComparison.Ordinal) ? h[4..] : h;
    }

    private static string Resource(string name)
    {
        using var stream = typeof(PortalThemeScript).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is missing from the overlay.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
