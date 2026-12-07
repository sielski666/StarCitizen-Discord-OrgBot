using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Portal;

/// <summary>Portal screens. Pure functions of their inputs, so they can be tested.</summary>
public static class PortalViews
{
    public static readonly Color Blue = new(0x4F, 0xA3, 0xFF);

    public static string Id(string action, params object[] args) => CustomIds.For(PortalAccess.AddonId, action, args);

    public static MenuPage Home(PortalLink portal)
    {
        var embed = new EmbedBuilder().WithTitle(portal.Name).WithColor(Blue);
        var components = new ComponentBuilder();
        if (portal.IsSet)
        {
            embed.WithDescription($"The org's members website: **{Host(portal.Url)}**\n\n" +
                                  "Press the button to open it, then **Login with Discord** on the site.\n" +
                                  "In the overlay app it's on the **Portal** tab.");
            components.WithButton($"Open {portal.Name}", style: ButtonStyle.Link, url: portal.Url);
        }
        else
        {
            embed.WithDescription("No portal has been set up yet. An admin can add it under **Admin** → **Members Portal** → **Settings**.");
        }

        return new MenuPage(embed.Build(), components.Build());
    }

    public static MenuPage Settings(PortalLink portal, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Portal settings")
            .WithColor(Blue)
            .WithDescription((notice is null ? "" : notice + "\n\n") +
                             "The website members open from the Org Menu and the overlay's **Portal** tab.")
            .AddField("Name", portal.Name, inline: true)
            .AddField("Address", portal.IsSet ? portal.Url : "Not set", inline: true)
            .WithFooter("Only https:// addresses are allowed.");

        var components = new ComponentBuilder()
            .WithButton("Change portal", Id("edit"), ButtonStyle.Primary)
            .WithButton("Reset to default", Id("reset"), ButtonStyle.Secondary);
        if (portal.IsSet)
        {
            components.WithButton("Open", style: ButtonStyle.Link, url: portal.Url);
        }

        return new MenuPage(embed.Build(), components.Build());
    }

    public static string Host(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;
}
