using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Microsoft.Extensions.Options;
using OrgBot.Core.Configuration;
using OrgBot.Core.Modules;

namespace OrgBot.Core.Discord;

/// <summary>Connects to Discord, loads slash commands from the core and every module, and dispatches interactions.</summary>
public sealed class DiscordBotService(
    DiscordSocketClient client,
    InteractionService interactions,
    ModuleRegistry modules,
    IServiceProvider services,
    IOptions<DiscordOptions> options,
    ILogger<DiscordBotService> logger) : BackgroundService
{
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

        await interactions.AddModulesAsync(typeof(DiscordBotService).Assembly, services);
        foreach (var module in modules.Modules)
        {
            var added = await interactions.AddModulesAsync(module.Assembly, services);
            logger.LogInformation("Module {Id}: {Count} command group(s)", module.Info.Id, added.Count());
        }

        client.Ready += async () =>
        {
            if (settings.GuildId != 0)
            {
                await interactions.RegisterCommandsToGuildAsync(settings.GuildId);
                logger.LogInformation("Slash commands registered to guild {GuildId}", settings.GuildId);
            }
            else
            {
                await interactions.RegisterCommandsGloballyAsync();
                logger.LogWarning("Discord:GuildId not set; registered commands globally (can take up to an hour to appear)");
            }
        };

        client.InteractionCreated += async interaction =>
        {
            var context = new SocketInteractionContext(client, interaction);
            await interactions.ExecuteCommandAsync(context, services);
        };

        interactions.InteractionExecuted += async (command, context, result) =>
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
        };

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
            await client.StopAsync();
            await client.LogoutAsync();
        }
    }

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
