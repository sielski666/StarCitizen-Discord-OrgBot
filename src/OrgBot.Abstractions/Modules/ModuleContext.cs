using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace OrgBot.Abstractions.Modules;

/// <summary>What a module gets while registering its services.</summary>
public sealed class ModuleContext
{
    public ModuleContext(IConfiguration configuration, IConfiguration rootConfiguration, IHostEnvironment environment, string moduleDirectory)
    {
        Configuration = configuration;
        RootConfiguration = rootConfiguration;
        Environment = environment;
        ModuleDirectory = moduleDirectory;
    }

    /// <summary>This module's own settings: the <c>Modules:Settings:&lt;id&gt;</c> section.</summary>
    public IConfiguration Configuration { get; }

    /// <summary>The whole configuration, for the rare case a module needs a shared setting.</summary>
    public IConfiguration RootConfiguration { get; }

    public IHostEnvironment Environment { get; }

    /// <summary>Folder the module was loaded from (for bundled files such as templates).</summary>
    public string ModuleDirectory { get; }
}
