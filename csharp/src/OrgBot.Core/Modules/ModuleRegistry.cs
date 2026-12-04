using OrgBot.Abstractions.Modules;

namespace OrgBot.Core.Modules;

/// <summary>The modules this process loaded, in start-up order.</summary>
public sealed class ModuleRegistry(IReadOnlyList<LoadedModule> modules) : ILoadedModules
{
    public IReadOnlyList<LoadedModule> Modules { get; } = modules;

    public IReadOnlyList<ModuleInfo> All => Modules.Select(m => m.Info).ToList();

    public bool IsLoaded(string moduleId) =>
        Modules.Any(m => string.Equals(m.Info.Id, moduleId, StringComparison.OrdinalIgnoreCase));
}
