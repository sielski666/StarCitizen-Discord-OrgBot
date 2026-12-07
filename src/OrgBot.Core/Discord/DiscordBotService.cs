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
    IServiceProvider services,
    IOptions<DiscordOptions> options,
    ILogger<DiscordBotService> logger) : BackgroundService
{
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private readonly Dictionary<string, IReadOnlyList<CommandModule>> _addonCommands = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _commandOwners = new(StringComparer.OrdinalIgnoreCase); // top-level command -> add-on id
    private IReadOnlyList<CommandModule> _coreCommands = [];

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
            var guildId = options.Value.GuildId;
            if (guildId != 0)
            {
                await interactions.AddModulesToGuildAsync(guildId, true, commands);
                logger.LogInformation("Slash commands synced to guild {GuildId} ({Count} groups)", guildId, commands.Length);
            }
            else
            {
                await interactions.AddModulesGloballyAsync(true, commands);
                logger.LogWarning("Discord:GuildId not set; synced commands globally (changes can take up to an hour to appear)");
            }
        }
        finally
        {
            _syncGate.Release();
        }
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
