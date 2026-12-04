namespace OrgBot.Abstractions.Modules;

/// <summary>Lets a module check which other modules are present, for optional integrations.</summary>
public interface ILoadedModules
{
    IReadOnlyList<ModuleInfo> All { get; }

    bool IsLoaded(string moduleId);
}
