using Microsoft.Extensions.Logging.Abstractions;
using OrgBot.Abstractions.Modules;
using OrgBot.Core.Configuration;
using OrgBot.Core.Modules;
using OrgBot.Modules.Jobs;

namespace OrgBot.Tests;

public class ModuleLoaderTests
{
    private static List<string> Ids(IEnumerable<LoadedModule> modules) => modules.Select(m => m.Info.Id).ToList();

    [Fact]
    public void Sort_puts_dependencies_first()
    {
        var sorted = ModuleLoader.Sort([
            new StubModule("overlay", "jobs", "events").Loaded,
            new StubModule("jobs", "treasury").Loaded,
            new StubModule("treasury").Loaded,
            new StubModule("events").Loaded,
        ]);

        var ids = Ids(sorted);
        Assert.Equal(4, ids.Count);
        Assert.True(ids.IndexOf("treasury") < ids.IndexOf("jobs"));
        Assert.True(ids.IndexOf("jobs") < ids.IndexOf("overlay"));
        Assert.True(ids.IndexOf("events") < ids.IndexOf("overlay"));
    }

    [Fact]
    public void Sort_rejects_missing_dependency()
    {
        var error = Assert.Throws<ModuleLoadException>(() => ModuleLoader.Sort([new StubModule("jobs", "treasury").Loaded]));
        Assert.Contains("'treasury'", error.Message);
    }

    [Fact]
    public void Sort_rejects_cycles()
    {
        var error = Assert.Throws<ModuleLoadException>(() => ModuleLoader.Sort([
            new StubModule("a", "b").Loaded,
            new StubModule("b", "c").Loaded,
            new StubModule("c", "a").Loaded,
        ]));
        Assert.Contains("cycle", error.Message);
    }

    [Fact]
    public void Sort_rejects_duplicate_ids()
    {
        Assert.Throws<ModuleLoadException>(() => ModuleLoader.Sort([new StubModule("jobs").Loaded, new StubModule("JOBS").Loaded]));
    }

    [Fact]
    public void Filter_honours_enabled_and_disabled_lists()
    {
        var loader = new ModuleLoader(NullLogger.Instance);
        var all = new[] { new StubModule("jobs").Loaded, new StubModule("overlay").Loaded, new StubModule("stocks").Loaded };

        Assert.Equal(["jobs", "overlay"], Ids(loader.Filter(all, new ModuleOptions { Enabled = ["jobs", "Overlay"] })));
        Assert.Equal(["jobs", "overlay"], Ids(loader.Filter(all, new ModuleOptions { Disabled = ["stocks"] })));
    }

    [Fact]
    public void Missing_module_folder_means_no_modules()
    {
        var loader = new ModuleLoader(NullLogger.Instance);
        Assert.Empty(loader.LoadFromDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()), new ModuleOptions()));
    }

    [Fact]
    public void Loads_a_module_from_its_folder_in_an_isolated_context_sharing_the_contract()
    {
        // Lay out a modules folder the way the build does: modules/<Name>/<Name>.dll (+ its own dependencies).
        var root = Directory.CreateTempSubdirectory("orgbot-modules-").FullName;
        try
        {
            var source = Path.GetDirectoryName(typeof(JobsModule).Assembly.Location)!;
            var target = Directory.CreateDirectory(Path.Combine(root, "OrgBot.Modules.Jobs")).FullName;
            foreach (var file in new[] { "OrgBot.Modules.Jobs.dll", "Dapper.dll" })
            {
                File.Copy(Path.Combine(source, file), Path.Combine(target, file));
            }

            var loaded = new ModuleLoader(NullLogger.Instance).LoadFromDirectory(root, new ModuleOptions());

            var module = Assert.Single(loaded);
            Assert.Equal("jobs", module.Info.Id);
            Assert.Equal(target, module.Directory);
            // Loaded separately from the test's own copy...
            Assert.NotSame(typeof(JobsModule).Assembly, module.Assembly);
            // ...but implementing the host's IBotModule, so the core can talk to it.
            Assert.IsAssignableFrom<IBotModule>(module.Module);
            Assert.IsAssignableFrom<IWebModule>(module.Module);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
