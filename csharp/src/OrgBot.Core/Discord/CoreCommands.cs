using Discord;
using Discord.Interactions;
using OrgBot.Core.Modules;

namespace OrgBot.Core.Discord;

/// <summary>
/// The only commands that belong to the base bot: a health check and the switches for every add-on.
/// Everything else (jobs, treasury, overlay, ...) is an add-on that can be turned off or removed.
/// </summary>
public sealed class CoreCommands : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("ping", "Check that the bot is alive.")]
    public Task PingAsync() =>
        RespondAsync($"Pong. Gateway latency {Context.Client.Latency} ms.", ephemeral: true);
}

[Group("addons", "Turn the bot's add-ons on or off")]
[DefaultMemberPermissions(GuildPermission.ManageGuild)]
[RequireUserPermission(GuildPermission.ManageGuild)]
public sealed class AddonCommands(ModuleManager addons) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("list", "Show installed add-ons and whether each is on.")]
    public Task ListAsync()
    {
        var embed = new EmbedBuilder()
            .WithTitle("Add-ons")
            .WithColor(new Color(0x4F, 0xD1, 0xE8))
            .WithFooter("/addons enable · /addons disable  |  To remove one completely, delete its folder and restart.");

        if (addons.Modules.Count == 0)
        {
            embed.WithDescription("No add-ons are installed. Only the core commands are available.");
        }

        foreach (var module in addons.Modules)
        {
            var state = addons.IsActive(module.Info.Id) ? "ON" : "OFF";
            var needs = module.Info.DependsOn.Count > 0 ? $"\nNeeds: {string.Join(", ", module.Info.DependsOn)}" : "";
            embed.AddField($"{state} · {module.Info.Name} (`{module.Info.Id}`) v{module.Info.Version}", module.Info.Description + needs);
        }

        return RespondAsync(embed: embed.Build(), ephemeral: true);
    }

    [SlashCommand("enable", "Turn an add-on on.")]
    public async Task EnableAsync([Autocomplete(typeof(AddonIdAutocomplete)), Summary(description: "Add-on id")] string addon)
    {
        await DeferAsync(ephemeral: true);
        var result = await addons.EnableAsync(addon, Context.User.Id);
        await FollowupAsync(result.Message, ephemeral: true);
    }

    [SlashCommand("disable", "Turn an add-on off. Its data is kept.")]
    public async Task DisableAsync([Autocomplete(typeof(AddonIdAutocomplete)), Summary(description: "Add-on id")] string addon)
    {
        await DeferAsync(ephemeral: true);
        var result = await addons.DisableAsync(addon, Context.User.Id);
        await FollowupAsync(result.Message, ephemeral: true);
    }
}

public sealed class AddonIdAutocomplete : AutocompleteHandler
{
    public override Task<AutocompletionResult> GenerateSuggestionsAsync(
        IInteractionContext context, IAutocompleteInteraction autocompleteInteraction, IParameterInfo parameter, IServiceProvider services)
    {
        var addons = services.GetRequiredService<ModuleManager>();
        var typed = autocompleteInteraction.Data.Current.Value?.ToString() ?? "";
        var suggestions = addons.Modules
            .Where(m => m.Info.Id.Contains(typed, StringComparison.OrdinalIgnoreCase) ||
                        m.Info.Name.Contains(typed, StringComparison.OrdinalIgnoreCase))
            .Take(25)
            .Select(m => new AutocompleteResult($"{m.Info.Name} ({(addons.IsActive(m.Info.Id) ? "on" : "off")})", m.Info.Id));
        return Task.FromResult(AutocompletionResult.FromSuccess(suggestions));
    }
}
