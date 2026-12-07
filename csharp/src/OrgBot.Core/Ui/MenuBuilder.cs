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

    /// <summary>Admin panel: every feature with its state, a dropdown to open one, and the health check.</summary>
    public static MenuPage AdminPanel(IReadOnlyList<AdminEntry> addons, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Admin · Features")
            .WithColor(Accent)
            .WithDescription((notice is null ? "" : notice + "\n\n") +
                             "Pick a feature below to turn it on or off or change its settings. Run **Health check** after setting things up.")
            .WithFooter("Turning a feature off hides its buttons and keeps its data. To remove one completely, delete its folder and restart.");
        if (addons.Count == 0)
        {
            embed.AddField("Nothing installed", "Copy add-on folders into the bot's modules folder and restart.");
        }

        foreach (var addon in addons.Take(25))
        {
            embed.AddField($"{(addon.Active ? "🟢 ON" : "⚪ OFF")} · {addon.Name}", Field(addon.Description), inline: true);
        }

        var components = new ComponentBuilder();
        if (addons.Count > 0)
        {
            components.WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(FeatureId)
                .WithPlaceholder("Choose a feature")
                .WithOptions(addons.Take(25).Select(a => new SelectMenuOptionBuilder(
                    Trim(a.Name, 100), a.AddonId, Trim(a.Active ? "On" : "Off", 100), new Emoji(a.Active ? "🟢" : "⚪"))).ToList()), row: 0);
        }

        components.WithButton("Health check", HealthId, ButtonStyle.Primary, row: 1);
        return new MenuPage(embed.Build(), components.Build());
    }

    /// <summary>One feature: what it does, what it needs, and its on/off and settings buttons.</summary>
    public static MenuPage FeaturePage(AdminEntry addon, IReadOnlyList<string> neededBy, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle($"{(addon.Active ? "🟢" : "⚪")} {addon.Name}")
            .WithColor(Accent)
            .WithDescription((notice is null ? "" : notice + "\n\n") + Field(addon.Description))
            .AddField("Status", addon.Active ? "On" : "Off", inline: true);
        if (addon.DependsOn.Count > 0)
        {
            embed.AddField("Needs", string.Join(", ", addon.DependsOn), inline: true);
        }

        if (neededBy.Count > 0)
        {
            embed.AddField("Needed by", string.Join(", ", neededBy), inline: true);
        }

        var components = new ComponentBuilder()
            .WithButton(addon.Active ? $"Turn off {addon.Name}" : $"Turn on {addon.Name}", TogglePrefix + addon.AddonId,
                addon.Active ? ButtonStyle.Danger : ButtonStyle.Success)
            .WithButton("Settings", SettingsPrefix + addon.AddonId, ButtonStyle.Secondary, disabled: !addon.Active || !addon.HasSettings)
            .WithButton("Back to all features", BackId, ButtonStyle.Secondary);
        return new MenuPage(embed.Build(), components.Build());
    }

    public sealed record HealthLine(string Feature, string Label, bool Ok, string Detail, bool CanAutoFix);

    /// <summary>Health check results, problems first, with a button to fix what the bot can fix itself.</summary>
    public static MenuPage HealthReport(IReadOnlyList<HealthLine> lines, string? notice = null)
    {
        var problems = lines.Count(l => !l.Ok);
        var fixable = lines.Count(l => !l.Ok && l.CanAutoFix);
        var embed = new EmbedBuilder()
            .WithTitle("Health check")
            .WithColor(problems == 0 ? new Color(0x4A, 0xDE, 0x80) : new Color(0xF2, 0xA9, 0x3B))
            .WithDescription((notice is null ? "" : notice + "\n\n") +
                             (problems == 0 ? "Everything looks good. ✅" : $"**{problems}** thing(s) need attention." +
                                 (fixable > 0 ? $" The bot can fix {fixable} of them: press **Fix it for me** (it creates the missing channels)." : "")));
        foreach (var line in lines.OrderBy(l => l.Ok).ThenBy(l => l.Feature).Take(25))
        {
            embed.AddField($"{(line.Ok ? "✅" : "⚠️")} {line.Feature}: {line.Label}", Field(line.Detail));
        }

        var components = new ComponentBuilder()
            .WithButton("Fix it for me", HealthFixId, ButtonStyle.Success, disabled: fixable == 0)
            .WithButton("Check again", HealthAgainId, ButtonStyle.Secondary)
            .WithButton("Back to all features", BackId, ButtonStyle.Secondary);
        return new MenuPage(embed.Build(), components.Build());
    }

    public const string FeatureId = "core:feature";
    public const string BackId = "core:admin-back";
    public const string HealthId = "core:health";
    public const string HealthFixId = "core:health-fix";
    public const string HealthAgainId = "core:health-again";

    private static string Field(string text) => string.IsNullOrWhiteSpace(text) ? "—" : Trim(text.Trim(), 1024); // Discord rejects empty fields

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
