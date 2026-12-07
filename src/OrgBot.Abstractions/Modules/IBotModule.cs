using Microsoft.Extensions.DependencyInjection;

namespace OrgBot.Abstractions.Modules;

/// <summary>
/// Entry point of an add-on module. The core bot discovers one implementation per module
/// assembly, lets it register services, then starts it once the bot is running.
/// </summary>
/// <remarks>
/// Button, dropdown and form handlers need no registration: any public <c>InteractionModuleBase&lt;SocketInteractionContext&gt;</c>
/// class in the module's assembly is picked up automatically. Give members a way in by registering an <c>IAddonMenu</c>.
/// </remarks>
public interface IBotModule
{
    /// <summary>Who this module is and what it needs.</summary>
    ModuleInfo Info { get; }

    /// <summary>Register the module's services. Runs before the host is built.</summary>
    void ConfigureServices(IServiceCollection services, ModuleContext context) { }

    /// <summary>
    /// Switches the add-on on: create tables, subscribe to events, attach Discord handlers.
    /// Runs at start-up, and again whenever an admin turns the add-on back on (Org Menu → Admin),
    /// so it must work after a previous <see cref="StopAsync"/>.
    /// </summary>
    Task StartAsync(IServiceProvider services, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Switches the add-on off: undo everything <see cref="StartAsync"/> set up. Runs at shutdown and when an admin
    /// turns it off. The core already hides its menu button and blocks its buttons, commands and web routes while it is off.
    /// </summary>
    Task StopAsync(IServiceProvider services, CancellationToken cancellationToken) => Task.CompletedTask;
}
