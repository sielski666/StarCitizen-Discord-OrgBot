using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Core.Ui;

/// <summary>Builds the core's screens. Pure functions, so they are easy to test.</summary>
public static class MenuBuilder
{
    public const string OpenPrefix = "core:open:";
    public const string AdminId = "core:admin";
    public const string TogglePrefix = "core:toggle:";
    public const string SettingsPrefix = "core:settings:";

    public static readonly Color Accent = new(0x4F, 0xD1, 0xE8);

    public sealed record MenuEntry(string AddonId, string Label);

    public sealed record AdminEntry(string AddonId, string Name, string Description, bool Active, bool HasSettings, IReadOnlyList<string> DependsOn);

    /// <summary>The permanent Org Menu: one button per switched-on add-on, plus Admin.</summary>
    public static MenuPage OrgMenu(IReadOnlyList<MenuEntry> entries)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Org Menu")
            .WithDescription(entries.Count == 0
                ? "No features are switched on yet. An admin can turn them on with the **Admin** button."
                : "Pick what you want to do. Everything opens privately, so only you can see it.")
            .WithColor(Accent)
            .Build();

        var components = new ComponentBuilder();
        foreach (var entry in entries.Take(24))
        {
            components.WithButton(entry.Label, OpenPrefix + entry.AddonId, ButtonStyle.Primary);
        }

        components.WithButton("Admin", AdminId, ButtonStyle.Secondary);
        return new MenuPage(embed, components.Build());
    }

    /// <summary>Admin panel: switch each add-on on or off, and open its settings.</summary>
    public static MenuPage AdminPanel(IReadOnlyList<AdminEntry> addons, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Admin · Features")
            .WithColor(Accent)
            .WithFooter("Turning a feature off hides its buttons and keeps its data. To remove one completely, delete its folder and restart.");
        if (notice is not null)
        {
            embed.WithDescription(notice);
        }

        if (addons.Count == 0)
        {
            embed.AddField("Nothing installed", "Copy add-on folders into the bot's modules folder and restart.");
        }

        foreach (var addon in addons.Take(25))
        {
            var needs = addon.DependsOn.Count > 0 ? $"\nNeeds: {string.Join(", ", addon.DependsOn)}" : "";
            var text = (addon.Description + needs).Trim();
            embed.AddField($"{(addon.Active ? "ON" : "OFF")} · {addon.Name}", text.Length > 0 ? text : "—"); // Discord rejects empty fields
        }

        var components = new ComponentBuilder();
        var row = 0;
        foreach (var addon in addons.Take(5)) // Discord allows 5 rows; one row per feature
        {
            components.WithButton(addon.Active ? $"Turn off {addon.Name}" : $"Turn on {addon.Name}",
                TogglePrefix + addon.AddonId, addon.Active ? ButtonStyle.Danger : ButtonStyle.Success, row: row);
            if (addon.HasSettings)
            {
                components.WithButton($"{addon.Name} settings", SettingsPrefix + addon.AddonId, ButtonStyle.Secondary,
                    disabled: !addon.Active, row: row);
            }

            row++;
        }

        return new MenuPage(embed.Build(), components.Build());
    }
}
