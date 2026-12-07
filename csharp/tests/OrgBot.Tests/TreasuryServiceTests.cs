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
    public async Task Payouts_are_all_or_nothing_and_show_up_in_members_earnings()
    {
        const ulong Alice = 1, Bob = 2;
        await _treasury.SetAsync(1_000, Finance);

        var tooMuch = await _treasury.PayOutAsync("jobs", "7", "Job #7: Escort", [(Alice, 600), (Bob, 600)], Finance);
        Assert.Equal(TreasuryOutcome.InsufficientFunds, tooMuch.Outcome);
        Assert.Contains("needs 1,200", tooMuch.Message);
        Assert.Equal(0, (await _treasury.GetEarningsAsync(Alice)).Total);
        Assert.Equal(1_000, (await _treasury.GetStatusAsync()).Balance);

        var paid = await _treasury.PayOutAsync("jobs", "8", "Job #8: Cargo", [(Alice, 300), (Bob, 200)], Finance);
        Assert.True(paid.Succeeded);
        Assert.Equal(500, paid.Entry!.BalanceAfter);
        Assert.Equal(TreasuryEntryKind.Payout, (await _treasury.GetHistoryAsync())[0].Kind);

        await _treasury.PayOutAsync("jobs", "9", "Job #9: Mining", [(Alice, 100)], Finance);
        var earnings = await _treasury.GetEarningsAsync(Alice);
        Assert.Equal(400, earnings.Total);
        Assert.Equal(["Job #9: Mining", "Job #8: Cargo"], earnings.Recent.Select(r => r.Description));
        Assert.Equal(200, (await _treasury.GetEarningsAsync(Bob)).Total);

        var payoutEvent = _published.Last(e => e.Type == "treasury.payout");
        Assert.Equal([Alice], payoutEvent.Audience); // only the people paid see it in their overlay
    }

    [Fact]
    public async Task Wallet_capability_pays_through_the_treasury()
    {
        await _treasury.SetAsync(500, Finance);
        var wallet = new TreasuryWallet(_treasury, null!);

        Assert.Equal("treasury", wallet.ProvidedBy);
        Assert.Equal(500, await wallet.GetBalanceAsync());
        var result = await wallet.PayOutAsync(new OrgBot.Abstractions.Capabilities.WalletPayoutRequest(
            "jobs", "1", "Job #1", [new(7, 200)], Finance));
        Assert.True(result.Succeeded);
        Assert.Equal(300, result.BalanceAfter);
        Assert.False((await wallet.PayOutAsync(new("jobs", "2", "Job #2", [new(7, 999)], Finance))).Succeeded);
    }

    [Theory]
    [InlineData(true, new ulong[0], 0UL, true)]
    [InlineData(false, new ulong[] { 9 }, 9UL, true)]
    [InlineData(false, new ulong[] { 8 }, 9UL, false)]
    [InlineData(false, new ulong[0], 0UL, false)]
    public void Finance_is_admins_or_the_finance_role(bool admin, ulong[] roles, ulong financeRole, bool expected)
    {
        Assert.Equal(expected, TreasuryAccess.IsFinance(admin, roles, financeRole));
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
