using System.Collections.Concurrent;
using OrgBot.Abstractions.Events;
using OrgBot.Abstractions.Modules;

namespace OrgBot.Core.Modules;

public enum AddonChange
{
    Done,
    NotInstalled,
    AlreadyInThatState,
    NeededByOthers,
    NeedsOthers,
    StartFailed,
}

public sealed record AddonChangeResult(AddonChange Outcome, string Message)
{
    public bool Succeeded => Outcome == AddonChange.Done;
}

/// <summary>
/// Switches add-ons on and off while the bot runs. A switched-off add-on is stopped, its slash commands are
/// removed from Discord, and its web routes answer 404. The choice is saved, so it holds after a restart.
/// An add-on that throws while starting is switched off instead of taking the whole bot down.
/// </summary>
public sealed class ModuleManager(
    ModuleRegistry registry,
    ModuleStateStore store,
    IServiceProvider services,
    IOrgEventBus events,
    TimeProvider time,
    ILogger<ModuleManager> logger) : ILoadedModules
{
    private readonly ConcurrentDictionary<string, bool> _active = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Raised after the set of switched-on add-ons changes (the Discord service re-syncs slash commands).</summary>
    public event Func<Task>? ActiveSetChanged;

    public IReadOnlyList<ModuleInfo> All => registry.Modules.Select(m => m.Info).ToList();

    public IReadOnlyList<LoadedModule> Modules => registry.Modules;

    public bool IsLoaded(string moduleId) => registry.Find(moduleId) is not null;

    public bool IsActive(string moduleId) => _active.TryGetValue(moduleId, out var active) && active;

    /// <summary>Start-up: start every add-on that isn't switched off, in dependency order.</summary>
    public async Task StartAllAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await store.EnsureSchemaAsync(ct);
            var switchedOff = await store.GetDisabledAsync(ct);
            foreach (var module in registry.Modules)
            {
                var id = module.Info.Id;
                if (switchedOff.Contains(id))
                {
                    _active[id] = false;
                    logger.LogInformation("Add-on {Id} is switched off (use /addons enable {Id} to turn it on)", id, id);
                    continue;
                }

                var missing = InactiveDependencies(module);
                if (missing.Count > 0)
                {
                    _active[id] = false;
                    logger.LogWarning("Add-on {Id} not started: it needs {Missing}, which is off", id, string.Join(", ", missing));
                    continue;
                }

                await TryStartAsync(module, ct);
            }
        }
        finally
        {
            _gate.Release();
        }

        await RaiseChangedAsync();
    }

    /// <summary>Shutdown: stop running add-ons in reverse order. Doesn't change the saved on/off choice.</summary>
    public async Task StopAllAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            foreach (var module in registry.Modules.Reverse().Where(m => IsActive(m.Info.Id)))
            {
                await TryStopAsync(module, ct);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AddonChangeResult> DisableAsync(string moduleId, ulong? changedBy, CancellationToken ct = default)
    {
        AddonChangeResult result;
        await _gate.WaitAsync(ct);
        try
        {
            if (registry.Find(moduleId) is not { } module)
            {
                return NotInstalled(moduleId);
            }

            var id = module.Info.Id;
            if (!IsActive(id))
            {
                // Persist anyway: an add-on that failed to start should stay off after a restart once an admin says so.
                await store.SetAsync(id, false, changedBy, time.GetUtcNow(), ct);
                return new AddonChangeResult(AddonChange.AlreadyInThatState, $"**{module.Info.Name}** is already off.");
            }

            var dependents = registry.Modules
                .Where(m => IsActive(m.Info.Id) && m.Info.DependsOn.Contains(id, StringComparer.OrdinalIgnoreCase))
                .Select(m => m.Info.Name)
                .ToList();
            if (dependents.Count > 0)
            {
                return new AddonChangeResult(AddonChange.NeededByOthers,
                    $"**{module.Info.Name}** can't be turned off while these add-ons use it: {string.Join(", ", dependents)}. Turn those off first.");
            }

            await TryStopAsync(module, ct);
            await store.SetAsync(id, false, changedBy, time.GetUtcNow(), ct);
            result = new AddonChangeResult(AddonChange.Done, $"**{module.Info.Name}** is now off. Its commands will disappear from Discord in a moment.");
        }
        finally
        {
            _gate.Release();
        }

        await AnnounceAsync("addon.disabled", moduleId, changedBy, ct);
        return result;
    }

    public async Task<AddonChangeResult> EnableAsync(string moduleId, ulong? changedBy, CancellationToken ct = default)
    {
        AddonChangeResult result;
        await _gate.WaitAsync(ct);
        try
        {
            if (registry.Find(moduleId) is not { } module)
            {
                return NotInstalled(moduleId);
            }

            var id = module.Info.Id;
            if (IsActive(id))
            {
                await store.SetAsync(id, true, changedBy, time.GetUtcNow(), ct);
                return new AddonChangeResult(AddonChange.AlreadyInThatState, $"**{module.Info.Name}** is already on.");
            }

            var missing = InactiveDependencies(module);
            if (missing.Count > 0)
            {
                return new AddonChangeResult(AddonChange.NeedsOthers,
                    $"**{module.Info.Name}** needs these add-ons to be on first: {string.Join(", ", missing)}.");
            }

            if (!await TryStartAsync(module, ct))
            {
                return new AddonChangeResult(AddonChange.StartFailed,
                    $"**{module.Info.Name}** failed to start. Check the bot's log for the error.");
            }

            await store.SetAsync(id, true, changedBy, time.GetUtcNow(), ct);
            result = new AddonChangeResult(AddonChange.Done, $"**{module.Info.Name}** is now on. Its commands will appear in Discord in a moment.");
        }
        finally
        {
            _gate.Release();
        }

        await AnnounceAsync("addon.enabled", moduleId, changedBy, ct);
        return result;
    }

    private List<string> InactiveDependencies(LoadedModule module) =>
        module.Info.DependsOn.Where(d => !IsActive(d)).ToList();

    private async Task<bool> TryStartAsync(LoadedModule module, CancellationToken ct)
    {
        try
        {
            await module.Module.StartAsync(services, ct);
            _active[module.Info.Id] = true;
            logger.LogInformation("Add-on on: {Id} {Version}", module.Info.Id, module.Info.Version);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _active[module.Info.Id] = false;
            logger.LogError(e, "Add-on {Id} failed to start and has been switched off", module.Info.Id);
            return false;
        }
    }

    private async Task TryStopAsync(LoadedModule module, CancellationToken ct)
    {
        _active[module.Info.Id] = false; // hide commands/routes first, even if stopping throws
        try
        {
            await module.Module.StopAsync(services, ct);
            logger.LogInformation("Add-on off: {Id}", module.Info.Id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Add-on {Id} failed to stop cleanly", module.Info.Id);
        }
    }

    private async Task AnnounceAsync(string type, string moduleId, ulong? changedBy, CancellationToken ct)
    {
        await RaiseChangedAsync();
        await events.PublishAsync(new OrgEvent("core", type, new { addon = moduleId, changedBy = changedBy?.ToString() }), ct);
    }

    private async Task RaiseChangedAsync()
    {
        if (ActiveSetChanged is not { } handlers)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList().Cast<Func<Task>>())
        {
            try
            {
                await handler();
            }
            catch (Exception e)
            {
                logger.LogError(e, "Updating after an add-on change failed");
            }
        }
    }

    private static AddonChangeResult NotInstalled(string moduleId) =>
        new(AddonChange.NotInstalled, $"No add-on called `{moduleId}` is installed. `/addons list` shows what is.");
}
