using System.Reflection;
using OrgBot.Abstractions.Modules;

namespace OrgBot.Core.Modules;

/// <summary>A module instance together with where it came from.</summary>
public sealed record LoadedModule(IBotModule Module, Assembly Assembly, string Directory)
{
    public ModuleInfo Info => Module.Info;
}

public sealed class ModuleLoadException(string message) : Exception(message);
