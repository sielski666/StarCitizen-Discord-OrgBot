using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Ui;
using OrgBot.Core.Configuration;
using OrgBot.Core.Modules;
using OrgBot.Core.Ui;
using CommandModule = Discord.Interactions.ModuleInfo;

namespace OrgBot.Core.Discord;

/// <summary>
/// Connects to Discord, loads slash commands from the core and every add-on, and keeps the commands Discord shows
/// in step with which add-ons are switched on.
/// </summary>
public sealed class DiscordBotService(
    DiscordSocketClient client,
    InteractionService interactions,
    ModuleManager addons,
    OrgMenuService menus,
    OrgGuild orgGuild,
    IServiceProvider services,
    IOptions<DiscordOptions> options,
    ILogger<DiscordBotService> logger) : BackgroundService
{
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private readonly Dictionary<string, IReadOnlyList<CommandModule>> _addonCommands = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _commandOwners = new(StringComparer.OrdinalIgnoreCase); // top-level command -> add-on id
    private IReadOnlyList<CommandModule> _coreCommands = [];
    private ulong _syncedGuild;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.Token))
        {
            logger.LogWarning("Discord:Token is not set. The web API is running, but the bot will not connect to Discord.");
            return;
        }

        client.Log += message => Log("gateway", message);
        interactions.Log += message => Log("interactions", message);

        _coreCommands = (await interactions.AddModulesAsync(typeof(DiscordBotService).Assembly, services)).ToList();
        foreach (var module in addons.Modules)
        {
            var added = (await interactions.AddModulesAsync(module.Assembly, services)).ToList();
            _addonCommands[module.Info.Id] = added;
            foreach (var name in TopLevelNames(added))
            {
                _commandOwners[name] = module.Info.Id;
            }

            logger.LogInformation("Add-on {Id}: {Count} command group(s)", module.Info.Id, added.Count);
        }

        client.Ready += SyncCommandsAsync;
        client.JoinedGuild += OnServersChangedAsync; // invited to the org's new server: move over to it
        client.LeftGuild += OnServersChangedAsync;
        client.Ready += menus.RefreshPostedMenusAsync;
        addons.ActiveSetChanged += SyncCommandsAsync;
        addons.ActiveSetChanged += menus.RefreshPostedMenusAsync;
        client.InteractionCreated += OnInteractionAsync;
        interactions.InteractionExecuted += OnExecutedAsync;

        await client.LoginAsync(TokenType.Bot, settings.Token);
        await client.StartAsync();

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            addons.ActiveSetChanged -= SyncCommandsAsync;
            addons.ActiveSetChanged -= menus.RefreshPostedMenusAsync;
            await client.StopAsync();
            await client.LogoutAsync();
        }
    }

    /// <summary>Tells Discord exactly which commands exist: the core's plus those of add-ons that are on.</summary>
    private async Task SyncCommandsAsync()
    {
        if (client.ConnectionState != ConnectionState.Connected)
        {
            return; // Ready will sync once connected
        }

        await _syncGate.WaitAsync();
        try
        {
            var commands = _coreCommands
                .Concat(_addonCommands.Where(kv => addons.IsActive(kv.Key)).SelectMany(kv => kv.Value))
                .ToArray();
            var guildId = orgGuild.GuildId;
            if (guildId == 0)
            {
                logger.LogWarning("The bot isn't in any Discord server yet. Invite it to the org's server and it will set itself up there.");
                return;
            }

            await interactions.AddModulesToGuildAsync(guildId, true, commands);
            logger.LogInformation("Slash commands synced to {Guild} ({GuildId}, {Count} groups)",
                client.GetGuild(guildId)?.Name ?? "the org's server", guildId, commands.Length);

            // Only the org's server shows the commands: clear them from any other server the bot is still in.
            foreach (var other in client.Guilds.Where(g => g.Id != guildId))
            {
                try
                {
                    await client.Rest.BulkOverwriteGuildCommands([], other.Id);
                }
                catch (Exception e)
                {
                    logger.LogWarning(e, "Couldn't clear the commands in {Guild} ({GuildId})", other.Name, other.Id);
                }
            }

            if (orgGuild.IsAutomatic && client.Guilds.Count > 1)
            {
                logger.LogWarning("The bot is in {Count} servers; using {Guild} ({GuildId}), the one it joined last. Remove it from the others when the move is done.",
                    client.Guilds.Count, client.GetGuild(guildId)?.Name, guildId);
            }

            _syncedGuild = guildId;
        }
        finally
        {
            _syncGate.Release();
        }
    }

    /// <summary>Joined or left a server: if that changes which one is the org's, move the commands and menus over.</summary>
    private async Task OnServersChangedAsync(SocketGuild guild)
    {
        if (orgGuild.GuildId == _syncedGuild)
        {
            return;
        }

        logger.LogInformation("The org's server is now {Guild} ({GuildId})", orgGuild.Guild?.Name, orgGuild.GuildId);
        await SyncCommandsAsync();
        await menus.RefreshPostedMenusAsync();
    }

    private async Task OnInteractionAsync(SocketInteraction interaction)
    {
        // Buttons, dropdowns and forms are owned by the add-on named at the start of their id ("jobs:join:12").
        var owner = interaction switch
        {
            SocketAutocompleteInteraction autocomplete => _commandOwners.GetValueOrDefault(autocomplete.Data.CommandName),
            SocketCommandBase command => _commandOwners.GetValueOrDefault(command.CommandName),
            SocketMessageComponent component => CustomIds.OwnerOf(component.Data.CustomId),
            SocketModal modal => CustomIds.OwnerOf(modal.Data.CustomId),
            _ => null,
        };

        // Old menus or a command Discord still shows can point at an add-on that was just switched off.
        if (owner is not null && addons.IsLoaded(owner) && !addons.IsActive(owner))
        {
            if (interaction is SocketAutocompleteInteraction autocomplete)
            {
                await autocomplete.RespondAsync([]);
            }
            else
            {
                await interaction.RespondAsync("That feature has been switched off by an admin.", ephemeral: true);
            }

            return;
        }

        await interactions.ExecuteCommandAsync(new SocketInteractionContext(client, interaction), services);
    }

    private async Task OnExecutedAsync(ICommandInfo? command, IInteractionContext context, global::Discord.Interactions.IResult result)
    {
        if (result.IsSuccess)
        {
            return;
        }

        logger.LogWarning("Command {Command} failed: {Error} {Reason}", command?.Name, result.Error, result.ErrorReason);
        var text = result.Error == InteractionCommandError.UnmetPrecondition
            ? $"You can't do that: {result.ErrorReason}"
            : "Something went wrong running that command.";
        if (context.Interaction.HasResponded)
        {
            await context.Interaction.FollowupAsync(text, ephemeral: true);
        }
        else
        {
            await context.Interaction.RespondAsync(text, ephemeral: true);
        }
    }

    /// <summary>The names users type first: a group's name, or each ungrouped command's name.</summary>
    public static IEnumerable<string> TopLevelNames(IEnumerable<CommandModule> modules) =>
        modules.SelectMany(m => m.IsSlashGroup
            ? [m.SlashGroupName]
            : m.SlashCommands.Select(c => c.Name).Concat(m.ContextCommands.Select(c => c.Name)));

    private Task Log(string source, LogMessage message)
    {
        var level = message.Severity switch
        {
            LogSeverity.Critical => LogLevel.Critical,
            LogSeverity.Error => LogLevel.Error,
            LogSeverity.Warning => LogLevel.Warning,
            LogSeverity.Info => LogLevel.Information,
            LogSeverity.Verbose => LogLevel.Debug,
            _ => LogLevel.Trace,
        };
        logger.Log(level, message.Exception, "[{Source}] {Message}", source, message.Message);
        return Task.CompletedTask;
    }
}
