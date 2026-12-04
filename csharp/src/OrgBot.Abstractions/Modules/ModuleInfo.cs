namespace OrgBot.Abstractions.Modules;

/// <summary>Describes a module.</summary>
/// <param name="Id">Short, stable, lowercase id (for example <c>jobs</c>). Used for config sections and dependencies.</param>
/// <param name="Name">Display name.</param>
/// <param name="Version">Module version.</param>
/// <param name="Description">One-line description shown by <c>/addons list</c>.</param>
public sealed record ModuleInfo(string Id, string Name, string Version, string Description)
{
    /// <summary>Ids of modules that must be loaded before this one.</summary>
    public IReadOnlyList<string> DependsOn { get; init; } = [];
}
