using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OrgBot.Abstractions.Events;
using OrgBot.Core.Events;
using OrgBot.Core.Modules;

namespace OrgBot.Tests;

public sealed class ModuleManagerTests : IDisposable
{
    private readonly InMemoryDb _db = new();
    private readonly InMemoryEventBus _bus = new(NullLogger<InMemoryEventBus>.Instance);

    public void Dispose() => _db.Dispose();

    private ModuleManager Create(params StubModule[] modules) => new(
        new ModuleRegistry(ModuleLoader.Sort(modules.Select(m => m.Loaded).ToList())),
        new ModuleStateStore(_db),
        new ServiceCollection().BuildServiceProvider(),
        _bus,
        TimeProvider.System,
        NullLogger<ModuleManager>.Instance);

    [Fact]
    public async Task Starts_everything_then_switches_one_off_and_back_on()
    {
        var jobs = new StubModule("jobs");
        var manager = Create(jobs);
        var changes = 0;
        manager.ActiveSetChanged += () => { changes++; return Task.CompletedTask; };
        var published = new List<string>();
        _bus.Subscribe((e, _) => { published.Add(e.Type); return Task.CompletedTask; });

        await manager.StartAllAsync(CancellationToken.None);
        Assert.True(manager.IsActive("jobs"));
        Assert.Equal(1, jobs.Starts);

        var off = await manager.DisableAsync("JOBS", 7UL);
        Assert.Equal(AddonChange.Done, off.Outcome);
        Assert.False(manager.IsActive("jobs"));
        Assert.Equal(1, jobs.Stops);
        Assert.Equal(AddonChange.AlreadyInThatState, (await manager.DisableAsync("jobs", 7UL)).Outcome);

        Assert.Equal(AddonChange.Done, (await manager.EnableAsync("jobs", 7UL)).Outcome);
        Assert.True(manager.IsActive("jobs"));
        Assert.Equal(2, jobs.Starts);

        Assert.Equal(3, changes); // start-up, off, on: each re-syncs Discord commands
        Assert.Equal(["addon.disabled", "addon.enabled"], published);
    }

    [Fact]
    public async Task Off_switch_is_remembered_across_restarts()
    {
        await Create(new StubModule("jobs")).StartAllAsync(CancellationToken.None);
        var first = Create(new StubModule("jobs"), new StubModule("stocks"));
        await first.StartAllAsync(CancellationToken.None);
        await first.DisableAsync("stocks", 1UL);

        var stocks = new StubModule("stocks");
        var restarted = Create(new StubModule("jobs"), stocks);
        await restarted.StartAllAsync(CancellationToken.None);

        Assert.True(restarted.IsActive("jobs"));
        Assert.False(restarted.IsActive("stocks"));
        Assert.Equal(0, stocks.Starts);
    }

    [Fact]
    public async Task Dependencies_are_respected_both_ways()
    {
        var manager = Create(new StubModule("treasury"), new StubModule("payouts", "treasury"));
        await manager.StartAllAsync(CancellationToken.None);

        var blocked = await manager.DisableAsync("treasury", 1UL);
        Assert.Equal(AddonChange.NeededByOthers, blocked.Outcome);
        Assert.Contains("payouts", blocked.Message);
        Assert.True(manager.IsActive("treasury"));

        Assert.True((await manager.DisableAsync("payouts", 1UL)).Succeeded);
        Assert.True((await manager.DisableAsync("treasury", 1UL)).Succeeded);
        Assert.Equal(AddonChange.NeedsOthers, (await manager.EnableAsync("payouts", 1UL)).Outcome);
        Assert.True((await manager.EnableAsync("treasury", 1UL)).Succeeded);
        Assert.True((await manager.EnableAsync("payouts", 1UL)).Succeeded);
    }

    [Fact]
    public async Task A_broken_add_on_is_switched_off_without_stopping_the_others()
    {
        var broken = new StubModule("broken") { FailOnStart = true };
        var needsBroken = new StubModule("needs-broken", "broken");
        var fine = new StubModule("fine");
        var manager = Create(broken, needsBroken, fine);

        await manager.StartAllAsync(CancellationToken.None);

        Assert.False(manager.IsActive("broken"));
        Assert.False(manager.IsActive("needs-broken"));
        Assert.True(manager.IsActive("fine"));
        Assert.Equal(AddonChange.StartFailed, (await manager.EnableAsync("broken", 1UL)).Outcome);

        broken.FailOnStart = false; // e.g. an admin fixed its settings
        Assert.True((await manager.EnableAsync("broken", 1UL)).Succeeded);
    }

    [Fact]
    public async Task Unknown_add_on_is_reported()
    {
        var manager = Create(new StubModule("jobs"));
        await manager.StartAllAsync(CancellationToken.None);
        Assert.Equal(AddonChange.NotInstalled, (await manager.DisableAsync("nope", 1UL)).Outcome);
        Assert.Equal(AddonChange.NotInstalled, (await manager.EnableAsync("nope", 1UL)).Outcome);
    }
}
