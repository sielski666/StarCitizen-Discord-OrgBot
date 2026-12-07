using Discord;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Settings;
using OrgBot.Core.Events;
using OrgBot.Core.Modules;
using OrgBot.Core.Settings;

namespace OrgBot.Tests;

public sealed class SettingsAndCapabilityTests : IDisposable
{
    private readonly InMemoryDb _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Settings_are_saved_per_add_on_and_can_be_cleared()
    {
        var settings = new AddonSettingsStore(_db);

        Assert.Equal(0UL, await settings.GetIdAsync("jobs", "board-channel"));
        await settings.SetIdAsync("jobs", "board-channel", 123);
        await settings.SetIdAsync("treasury", "board-channel", 456);
        Assert.Equal(123UL, await settings.GetIdAsync("jobs", "board-channel"));
        Assert.Equal(456UL, await settings.GetIdAsync("treasury", "board-channel"));

        await settings.SetIdAsync("jobs", "board-channel", 0);
        Assert.Null(await settings.GetAsync("jobs", "board-channel"));
    }

    [Fact]
    public async Task Capabilities_disappear_while_their_add_on_is_off()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IOrgWallet, StubWallet>();
        var provider = services.BuildServiceProvider();
        var manager = new ModuleManager(
            new ModuleRegistry([new StubModule("treasury").Loaded]), new ModuleStateStore(_db), provider,
            new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance), TimeProvider.System, NullLogger<ModuleManager>.Instance);
        var addonServices = new AddonServices(provider, manager);

        Assert.Null(addonServices.GetActive<IOrgWallet>()); // not started yet
        await manager.StartAllAsync(CancellationToken.None);
        Assert.NotNull(addonServices.GetActive<IOrgWallet>());
        await manager.DisableAsync("treasury", 1UL);
        Assert.Null(addonServices.GetActive<IOrgWallet>());
    }

    private sealed class StubWallet : IOrgWallet
    {
        public string ProvidedBy => "treasury";
        public Task<long> GetBalanceAsync(CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task<bool> IsFinanceAsync(IGuildUser member, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<WalletPayoutResult> PayOutAsync(WalletPayoutRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new WalletPayoutResult(false, 0, ""));
    }
}
