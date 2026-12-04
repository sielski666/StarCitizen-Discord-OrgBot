namespace OrgBot.Abstractions.Modules;

/// <summary>Lets a module check which other add-ons are present and switched on, for optional integrations.</summary>
public interface ILoadedModules
{
    /// <summary>Every add-on installed in this bot, switched on or not.</summary>
    IReadOnlyList<ModuleInfo> All { get; }

    /// <summary>True if the add-on is installed (its folder is present and it isn't excluded in config).</summary>
    bool IsLoaded(string moduleId);

    /// <summary>True if the add-on is installed and currently switched on.</summary>
    bool IsActive(string moduleId);
}
