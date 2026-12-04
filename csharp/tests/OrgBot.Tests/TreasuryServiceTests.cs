using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Events;
using OrgBot.Core.Events;
using OrgBot.Modules.Treasury;

namespace OrgBot.Tests;

public sealed class TreasuryServiceTests : IDisposable
{
    private const ulong Finance = 500;

    private readonly InMemoryDb _db = new();
    private readonly List<OrgEvent> _published = [];
    private readonly TreasuryOptions _options = new();
    private readonly TreasuryService _treasury;

    public TreasuryServiceTests()
    {
        var repository = new TreasuryRepository(_db);
        repository.EnsureSchemaAsync(CancellationToken.None).GetAwaiter().GetResult();
        var bus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
        bus.Subscribe((e, _) => { _published.Add(e); return Task.CompletedTask; });
        _treasury = new TreasuryService(repository, new FakeOrgGuild(), bus, new StaticOptions(_options), TimeProvider.System);
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Starts_empty_then_tracks_set_deposit_and_withdraw_with_history()
    {
        Assert.Equal(0, (await _treasury.GetStatusAsync()).Balance);

        Assert.True((await _treasury.SetAsync(1_000_000, Finance, "Counted the hangar")).Succeeded);
        Assert.True((await _treasury.DepositAsync(250_000, Finance, "Cargo run")).Succeeded);
        var withdraw = await _treasury.WithdrawAsync(400_000, Finance, "Bought a ship");
        Assert.True(withdraw.Succeeded);
        Assert.Equal(850_000, withdraw.Entry!.BalanceAfter);
        Assert.Equal(-400_000, withdraw.Entry.Delta);

        var status = await _treasury.GetStatusAsync();
        Assert.Equal(850_000, status.Balance);
        Assert.Equal(Finance, status.UpdatedBy);

        var history = await _treasury.GetHistoryAsync();
        Assert.Equal([TreasuryEntryKind.Withdraw, TreasuryEntryKind.Deposit, TreasuryEntryKind.Set], history.Select(h => h.Kind));
        Assert.Equal("Cargo run", history[1].Note);
        Assert.Equal(3, _published.Count(e => e.Type == "treasury.updated"));
    }

    [Fact]
    public async Task Refuses_to_overdraw_unless_allowed()
    {
        await _treasury.SetAsync(100, Finance);

        var refused = await _treasury.WithdrawAsync(101, Finance);
        Assert.Equal(TreasuryOutcome.InsufficientFunds, refused.Outcome);
        Assert.Equal(100, (await _treasury.GetStatusAsync()).Balance);
        Assert.Single(await _treasury.GetHistoryAsync());

        _options.AllowNegative = true;
        Assert.Equal(-1, (await _treasury.WithdrawAsync(101, Finance)).Entry!.BalanceAfter);
    }

    [Fact]
    public async Task Rejects_bad_amounts_and_long_notes()
    {
        Assert.Equal(TreasuryOutcome.InvalidAmount, (await _treasury.SetAsync(-1, Finance)).Outcome);
        Assert.Equal(TreasuryOutcome.InvalidAmount, (await _treasury.DepositAsync(0, Finance)).Outcome);
        Assert.Equal(TreasuryOutcome.InvalidAmount, (await _treasury.WithdrawAsync(-5, Finance)).Outcome);
        Assert.Equal(TreasuryOutcome.InvalidAmount, (await _treasury.DepositAsync(5, Finance, new string('x', 201))).Outcome);
        Assert.Empty(_published);
    }

    private sealed class StaticOptions(TreasuryOptions value) : IOptionsMonitor<TreasuryOptions>
    {
        public TreasuryOptions CurrentValue => value;
        public TreasuryOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<TreasuryOptions, string?> listener) => null;
    }
}
