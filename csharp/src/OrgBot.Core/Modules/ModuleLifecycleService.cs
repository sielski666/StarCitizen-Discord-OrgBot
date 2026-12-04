namespace OrgBot.Core.Modules;

/// <summary>Starts modules in dependency order once the host is up, and stops them in reverse.</summary>
public sealed class ModuleLifecycleService(ModuleRegistry registry, IServiceProvider services, ILogger<ModuleLifecycleService> logger)
    : IHostedService
{
    private readonly List<LoadedModule> _started = [];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var module in registry.Modules)
        {
            await module.Module.StartAsync(services, cancellationToken);
            _started.Add(module);
            logger.LogInformation("Module started: {Id} {Version}", module.Info.Id, module.Info.Version);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        for (var i = _started.Count - 1; i >= 0; i--)
        {
            try
            {
                await _started[i].Module.StopAsync(services, cancellationToken);
            }
            catch (Exception e)
            {
                logger.LogError(e, "Module {Id} failed to stop cleanly", _started[i].Info.Id);
            }
        }
    }
}
