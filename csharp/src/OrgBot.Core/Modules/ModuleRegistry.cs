namespace OrgBot.Core.Modules;

/// <summary>The add-ons this process loaded from disk, in dependency order. Whether each is switched on lives in <see cref="ModuleManager"/>.</summary>
public sealed class ModuleRegistry(IReadOnlyList<LoadedModule> modules)
{
    public IReadOnlyList<LoadedModule> Modules { get; } = modules;

    public LoadedModule? Find(string moduleId) =>
        Modules.FirstOrDefault(m => string.Equals(m.Info.Id, moduleId, StringComparison.OrdinalIgnoreCase));
}
