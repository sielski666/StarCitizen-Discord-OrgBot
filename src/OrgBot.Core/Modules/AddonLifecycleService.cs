namespace OrgBot.Core.Modules;

/// <summary>Starts add-ons once the host is up and stops them at shutdown.</summary>
public sealed class AddonLifecycleService(ModuleManager manager) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => manager.StartAllAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => manager.StopAllAsync(cancellationToken);
}
