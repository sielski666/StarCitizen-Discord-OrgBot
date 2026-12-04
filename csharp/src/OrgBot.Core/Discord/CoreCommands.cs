using Discord;
using Discord.Interactions;
using OrgBot.Core.Modules;

namespace OrgBot.Core.Discord;

/// <summary>Commands that belong to the base bot rather than any add-on.</summary>
public sealed class CoreCommands(ModuleRegistry modules) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("ping", "Check that the bot is alive.")]
    public Task PingAsync() =>
        RespondAsync($"Pong. Gateway latency {Context.Client.Latency} ms.", ephemeral: true);

    [SlashCommand("modules", "List the add-on modules this bot is running.")]
    [RequireUserPermission(GuildPermission.ManageGuild)]
    public Task ModulesAsync()
    {
        var embed = new EmbedBuilder()
            .WithTitle("Loaded modules")
            .WithColor(new Color(0x4F, 0xD1, 0xE8));

        if (modules.Modules.Count == 0)
        {
            embed.WithDescription("No add-on modules are loaded. Only the core commands are available.");
        }

        foreach (var module in modules.Modules)
        {
            var dependsOn = module.Info.DependsOn.Count > 0 ? $"\nNeeds: {string.Join(", ", module.Info.DependsOn)}" : "";
            embed.AddField($"{module.Info.Name} ({module.Info.Id}) v{module.Info.Version}", module.Info.Description + dependsOn);
        }

        return RespondAsync(embed: embed.Build(), ephemeral: true);
    }
}
