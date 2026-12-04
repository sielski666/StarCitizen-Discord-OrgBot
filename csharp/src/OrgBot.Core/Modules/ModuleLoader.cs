using System.Reflection;
using Microsoft.Extensions.Logging;
using OrgBot.Abstractions.Modules;
using OrgBot.Core.Configuration;

namespace OrgBot.Core.Modules;

/// <summary>
/// Finds add-on modules on disk. Layout: <c>&lt;modules dir&gt;/&lt;AssemblyName&gt;/&lt;AssemblyName&gt;.dll</c>
/// (plus that module's own dependencies in the same folder).
/// </summary>
public sealed class ModuleLoader(ILogger logger)
{
    public IReadOnlyList<LoadedModule> LoadFromDirectory(string modulesDirectory, ModuleOptions options)
    {
        if (!Directory.Exists(modulesDirectory))
        {
            logger.LogWarning("Module folder {Directory} does not exist; starting with no add-on modules", modulesDirectory);
            return [];
        }

        var found = new List<LoadedModule>();
        foreach (var folder in Directory.GetDirectories(modulesDirectory).Order(StringComparer.Ordinal))
        {
            var mainAssembly = Path.Combine(folder, Path.GetFileName(folder) + ".dll");
            if (!File.Exists(mainAssembly))
            {
                logger.LogDebug("Skipping {Folder}: no {File}", folder, Path.GetFileName(mainAssembly));
                continue;
            }

            found.AddRange(LoadAssembly(mainAssembly));
        }

        return Sort(Filter(found, options));
    }

    /// <summary>Loads one module assembly into its own context and instantiates its <see cref="IBotModule"/> types.</summary>
    public IReadOnlyList<LoadedModule> LoadAssembly(string mainAssemblyPath)
    {
        var fullPath = Path.GetFullPath(mainAssemblyPath);
        var context = new ModuleLoadContext(fullPath);
        var assembly = context.LoadFromAssemblyPath(fullPath);
        return Instantiate(assembly, Path.GetDirectoryName(fullPath)!);
    }

    /// <summary>Instantiates the <see cref="IBotModule"/> types of an already-loaded assembly.</summary>
    public IReadOnlyList<LoadedModule> Instantiate(Assembly assembly, string directory)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            var reasons = string.Join("; ", e.LoaderExceptions.Where(x => x is not null).Select(x => x!.Message).Distinct());
            throw new ModuleLoadException($"Could not load types from {assembly.GetName().Name}: {reasons}");
        }

        var modules = types
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IBotModule).IsAssignableFrom(t))
            .Select(t => t.GetConstructor(Type.EmptyTypes) is null
                ? throw new ModuleLoadException($"{t.FullName} must have a public parameterless constructor")
                : new LoadedModule((IBotModule)Activator.CreateInstance(t)!, assembly, directory))
            .ToList();

        if (modules.Count == 0)
        {
            logger.LogWarning("{Assembly} contains no IBotModule implementation", assembly.GetName().Name);
        }

        return modules;
    }

    public IReadOnlyList<LoadedModule> Filter(IEnumerable<LoadedModule> modules, ModuleOptions options)
    {
        var result = new List<LoadedModule>();
        foreach (var module in modules)
        {
            var id = module.Info.Id;
            if (options.Enabled.Count > 0 && !options.Enabled.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                logger.LogInformation("Module {Id} is not in Modules:Enabled; skipping", id);
            }
            else if (options.Disabled.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                logger.LogInformation("Module {Id} is in Modules:Disabled; skipping", id);
            }
            else
            {
                result.Add(module);
            }
        }

        return result;
    }

    /// <summary>Orders modules so each one comes after the modules it depends on.</summary>
    /// <exception cref="ModuleLoadException">Duplicate ids, a missing dependency, or a dependency cycle.</exception>
    public static IReadOnlyList<LoadedModule> Sort(IReadOnlyList<LoadedModule> modules)
    {
        var byId = new Dictionary<string, LoadedModule>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in modules)
        {
            if (!byId.TryAdd(module.Info.Id, module))
            {
                throw new ModuleLoadException($"Two modules use the id '{module.Info.Id}'");
            }
        }

        var sorted = new List<LoadedModule>(modules.Count);
        var state = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase); // false = visiting, true = done

        void Visit(LoadedModule module, Stack<string> path)
        {
            var id = module.Info.Id;
            if (state.TryGetValue(id, out var done))
            {
                if (!done)
                {
                    throw new ModuleLoadException($"Module dependency cycle: {string.Join(" -> ", path.Reverse().Append(id))}");
                }

                return;
            }

            state[id] = false;
            path.Push(id);
            foreach (var dependencyId in module.Info.DependsOn)
            {
                if (!byId.TryGetValue(dependencyId, out var dependency))
                {
                    throw new ModuleLoadException($"Module '{id}' needs module '{dependencyId}', which is not loaded");
                }

                Visit(dependency, path);
            }

            path.Pop();
            state[id] = true;
            sorted.Add(module);
        }

        foreach (var module in modules)
        {
            Visit(module, new Stack<string>());
        }

        return sorted;
    }
}
