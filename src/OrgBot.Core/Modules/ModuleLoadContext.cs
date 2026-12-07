using System.Reflection;
using System.Runtime.Loader;

namespace OrgBot.Core.Modules;

/// <summary>
/// Isolated load context for one module. Assemblies the host already has (OrgBot.Abstractions, Discord.Net,
/// ASP.NET Core, ...) always come from the host, so types like <c>IBotModule</c> and <c>DiscordSocketClient</c>
/// are identical on both sides. Anything else (the module's own NuGet packages) loads from the module folder,
/// so two modules can use different versions of the same library.
/// </summary>
internal sealed class ModuleLoadContext : AssemblyLoadContext
{
    private readonly string _directory;
    private readonly AssemblyDependencyResolver? _resolver;

    public ModuleLoadContext(string mainAssemblyPath)
        : base(Path.GetFileNameWithoutExtension(mainAssemblyPath), isCollectible: false)
    {
        _directory = Path.GetDirectoryName(mainAssemblyPath)!;
        try
        {
            _resolver = new AssemblyDependencyResolver(mainAssemblyPath);
        }
        catch (InvalidOperationException)
        {
            // No usable .deps.json next to the module: fall back to probing its folder.
            _resolver = null;
        }
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (IsProvidedByHost(assemblyName))
        {
            return null; // null = use the default (host) context
        }

        var path = _resolver?.ResolveAssemblyToPath(assemblyName) ?? Probe(assemblyName);
        return path is null ? null : LoadFromAssemblyPath(path);
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver?.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
    }

    private static bool IsProvidedByHost(AssemblyName assemblyName)
    {
        try
        {
            Default.LoadFromAssemblyName(assemblyName);
            return true;
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            return false;
        }
    }

    private string? Probe(AssemblyName assemblyName)
    {
        var candidate = Path.Combine(_directory, assemblyName.Name + ".dll");
        return File.Exists(candidate) ? candidate : null;
    }
}
