using Microsoft.Extensions.DependencyInjection;

namespace OrgBot.Abstractions.Modules;

/// <summary>
/// Entry point of an add-on module. The core bot discovers one implementation per module
/// assembly, lets it register services, then starts it once the bot is running.
/// </summary>
/// <remarks>
/// Slash commands need no registration: any public <c>InteractionModuleBase&lt;SocketInteractionContext&gt;</c>
/// class in the module's assembly is picked up automatically.
/// </remarks>
public interface IBotModule
{
    /// <summary>Who this module is and what it needs.</summary>
    ModuleInfo Info { get; }

    /// <summary>Register the module's services. Runs before the host is built.</summary>
    void ConfigureServices(IServiceCollection services, ModuleContext context) { }

    /// <summary>Runs after the host has started (the Discord connection may still be coming up).</summary>
    Task StartAsync(IServiceProvider services, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Runs when the host shuts down.</summary>
    Task StopAsync(IServiceProvider services, CancellationToken cancellationToken) => Task.CompletedTask;
}
