using Discord;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Events;
using OrgBot.Core.Events;
using OrgBot.Modules.Accounts;
using OrgBot.Modules.Bonds;
using OrgBot.Modules.Jobs;

namespace OrgBot.Tests;

public sealed class JobsServiceTests : IDisposable
{
    private const ulong Poster = 100, Alice = 200, Bob = 300, Carol = 400, Finance = 500;

    private readonly InMemoryDb _db = new();
    private readonly InMemoryEventBus _bus = new(NullLogger<InMemoryEventBus>.Instance);
    private readonly List<OrgEvent> _published = [];
    private readonly FakeAddonServices _addons = new();
    private readonly JobsService _jobs;

    public JobsServiceTests()
    {
        var repository = new JobsRepository(_db);
        repository.EnsureSchemaAsync(CancellationToken.None).GetAwaiter().GetResult();
        _bus.Subscribe((e, _) => { _published.Add(e); return Task.CompletedTask; });
        _jobs = new JobsService(repository, new FakeOrgGuild(), _bus, Options.Create(new JobsOptions()), TimeProvider.System, _addons);
    }

    public void Dispose() => _db.Dispose();

    private static JobDraft Draft(string title, long reward, int crew, string? description = null, int minLevel = 0) =>
        new(JobKind.Job, title, description, reward, crew, "general", minLevel);

    private Task<Job> PostAsync(string title, string? description, long reward, int crew, ulong poster) =>
        _jobs.PostAsync(Draft(title, reward, crew, description), poster);

    /// <summary>Switches on the real Accounts add-on (and optionally IOUs) on top of a wallet.</summary>
    private AccountsService UseAccounts()
    {
        var repo = new AccountsRepository(_db);
        repo.EnsureSchemaAsync(CancellationToken.None).GetAwaiter().GetResult();
        var accounts = new AccountsService(repo, new FakeOrgGuild(), _bus, new FixedOptions<AccountsOptions>(new AccountsOptions()), TimeProvider.System);
        _addons.With(new MemberAccounts(accounts));
        return accounts;
    }

    private BondsService UseBonds()
    {
        var repo = new BondsRepository(_db);
        repo.EnsureSchemaAsync(CancellationToken.None).GetAwaiter().GetResult();
        var bonds = new BondsService(repo, new FakeOrgGuild(), _addons, _bus, TimeProvider.System);
        _addons.With(new PayoutBonds(bonds));
        return bonds;
    }

    private async Task<Job> CompletedJobAsync(long reward, params ulong[] crew)
    {
        var job = await PostAsync("Cargo haul", null, reward, Math.Max(crew.Length, 1), Poster);
        foreach (var member in crew)
        {
            Assert.True((await _jobs.AcceptAsync(job.Id, member)).Succeeded);
        }

        Assert.True((await _jobs.CompleteAsync(job.Id, Poster, isJobAdmin: false)).Succeeded);
        return (await _jobs.GetAsync(job.Id))!;
    }

    [Fact]
    public async Task Posting_a_job_stores_it_and_publishes_an_event()
    {
        var job = await PostAsync("  Cargo haul  ", "Meet at Area18", 25_000, 3, Poster);

        Assert.Equal("Cargo haul", job.Title);
        Assert.Equal(JobStatus.Open, job.Status);
        Assert.Equal(job.Id, Assert.Single(await _jobs.ListOpenAsync()).Id);
        var posted = Assert.Single(_published);
        Assert.Equal(("jobs", "job.posted"), (posted.Source, posted.Type));
        Assert.Equal(job.Id.ToString(), Assert.IsType<JobEventData>(posted.Data).Job.Id);
    }

    [Fact]
    public async Task Crew_fills_up_and_rejects_duplicates_and_overflow()
    {
        var job = await PostAsync("Medevac", null, 0, 2, Poster);

        Assert.Equal(JobOutcome.Ok, (await _jobs.AcceptAsync(job.Id, Alice)).Outcome);
        Assert.Equal(JobOutcome.AlreadyInCrew, (await _jobs.AcceptAsync(job.Id, Alice)).Outcome);
        Assert.Equal([Alice, Bob], (await _jobs.AcceptAsync(job.Id, Bob)).Job!.Crew);
        Assert.Equal(JobOutcome.Full, (await _jobs.AcceptAsync(job.Id, Carol)).Outcome);
        Assert.Equal(JobOutcome.Ok, (await _jobs.LeaveAsync(job.Id, Alice)).Outcome);
        Assert.Equal(JobOutcome.NotInCrew, (await _jobs.LeaveAsync(job.Id, Alice)).Outcome);
        Assert.Equal(JobOutcome.Ok, (await _jobs.AcceptAsync(job.Id, Carol)).Outcome);
        Assert.Single(await _jobs.ListMineAsync(Carol));
        Assert.Single(await _jobs.ListMineAsync(Poster));
        Assert.Empty(await _jobs.ListMineAsync(Alice));
    }

    [Fact]
    public async Task Only_the_poster_or_a_job_admin_can_complete_and_only_with_a_crew()
    {
        var job = await PostAsync("Mining run", null, 10_000, 2, Poster);

        Assert.Equal(JobOutcome.NoCrew, (await _jobs.CompleteAsync(job.Id, Poster, false)).Outcome);
        await _jobs.AcceptAsync(job.Id, Alice);
        Assert.Equal(JobOutcome.NotAllowed, (await _jobs.CompleteAsync(job.Id, Alice, false)).Outcome);
        Assert.Equal(JobOutcome.Ok, (await _jobs.CompleteAsync(job.Id, Alice, isJobAdmin: true)).Outcome);
        Assert.Equal(JobOutcome.WrongStatus, (await _jobs.CompleteAsync(job.Id, Poster, false)).Outcome);
        Assert.Equal(JobOutcome.WrongStatus, (await _jobs.AcceptAsync(job.Id, Bob)).Outcome); // crew is locked once done
        Assert.Equal(JobOutcome.WrongStatus, (await _jobs.LeaveAsync(job.Id, Alice)).Outcome);
        Assert.Single(await _jobs.ListWaitingForPayoutAsync());
    }

    [Fact]
    public async Task Approving_pays_the_crew_from_the_wallet_split_evenly()
    {
        var job = await CompletedJobAsync(100_001, Alice, Bob, Carol);
        var wallet = new FakeWallet(1_000_000);
        _addons.With(wallet);

        var result = await _jobs.ApproveAsync(job.Id, Finance);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(JobStatus.Paid, result.Job!.Status);
        var request = Assert.Single(wallet.Requests);
        Assert.Equal(("jobs", job.Id.ToString(), Finance), (request.Source, request.Reference, request.ApprovedBy));
        Assert.Equal([(Alice, 33_334L), (Bob, 33_334L), (Carol, 33_333L)], request.Payouts.Select(p => (p.UserId, p.Amount)));
        Assert.Equal(1_000_000 - 100_001, wallet.Balance);
        var paid = Assert.IsType<JobEventData>(_published.Single(e => e.Type == "job.paid").Data);
        Assert.Equal(3, paid.Payouts!.Count);

        // A second click (or a second Finance member) can't pay twice.
        Assert.Equal(JobOutcome.WrongStatus, (await _jobs.ApproveAsync(job.Id, Finance)).Outcome);
        Assert.Single(wallet.Requests);
    }

    [Fact]
    public async Task A_failed_payment_leaves_the_job_waiting_for_payout()
    {
        var job = await CompletedJobAsync(50_000, Alice);
        var wallet = new FakeWallet(10_000);
        _addons.With(wallet);

        var result = await _jobs.ApproveAsync(job.Id, Finance);

        Assert.Equal(JobOutcome.PaymentFailed, result.Outcome);
        Assert.Contains("Not enough", result.Message);
        Assert.Equal(JobStatus.Completed, (await _jobs.GetAsync(job.Id))!.Status);
        Assert.DoesNotContain(_published, e => e.Type == "job.paid");

        wallet.Balance = 60_000; // Finance deposits more
        Assert.True((await _jobs.ApproveAsync(job.Id, Finance)).Succeeded);
    }

    [Fact]
    public async Task Without_the_treasury_approving_just_marks_it_paid()
    {
        var job = await CompletedJobAsync(50_000, Alice);

        var result = await _jobs.ApproveAsync(job.Id, Finance);

        Assert.True(result.Succeeded);
        Assert.Contains("pay the crew in-game", result.Message);
        Assert.Equal(JobStatus.Paid, result.Job!.Status);
    }

    [Fact]
    public async Task Cancelling_works_until_paid_and_only_for_the_poster_or_a_job_admin()
    {
        var open = await PostAsync("Escort", null, 0, 2, Poster);
        Assert.Equal(JobOutcome.NotAllowed, (await _jobs.CancelAsync(open.Id, Alice, false)).Outcome);
        Assert.Equal(JobOutcome.Ok, (await _jobs.CancelAsync(open.Id, Poster, false)).Outcome);
        Assert.Equal(JobOutcome.WrongStatus, (await _jobs.CancelAsync(open.Id, Poster, false)).Outcome);

        var completed = await CompletedJobAsync(0, Alice);
        Assert.Equal(JobOutcome.Ok, (await _jobs.CancelAsync(completed.Id, Bob, isJobAdmin: true)).Outcome);

        var paid = await CompletedJobAsync(0, Alice);
        await _jobs.ApproveAsync(paid.Id, Finance);
        Assert.Equal(JobOutcome.WrongStatus, (await _jobs.CancelAsync(paid.Id, Poster, false)).Outcome);
        Assert.Equal(JobOutcome.NotFound, (await _jobs.CancelAsync(9999, Poster, false)).Outcome);
    }

    [Theory]
    [InlineData(100, 3, new long[] { 34, 33, 33 })]
    [InlineData(90, 3, new long[] { 30, 30, 30 })]
    [InlineData(1, 2, new long[] { 1, 0 })]
    [InlineData(0, 2, new long[] { 0, 0 })]
    public void Rewards_split_evenly_with_leftovers_to_the_first_to_join(long reward, int crew, long[] expected)
    {
        var members = Enumerable.Range(1, crew).Select(i => (ulong)i).ToList();
        Assert.Equal(expected, JobsService.SplitReward(reward, members).Select(p => p.Amount));
        Assert.Equal(reward, JobsService.SplitReward(reward, members).Sum(p => p.Amount));
    }

    [Theory]
    [InlineData("", 1, 0)]
    [InlineData("ok", 0, 0)]
    [InlineData("ok", 51, 0)]
    [InlineData("ok", 1, -5)]
    public async Task Invalid_jobs_are_rejected(string title, int crew, long reward)
    {
        await Assert.ThrowsAnyAsync<ArgumentException>(() => PostAsync(title, null, reward, crew, Poster));
    }

    [Fact]
    public async Task With_accounts_on_pay_goes_into_org_credits_and_the_crew_gets_reputation()
    {
        var accounts = UseAccounts();
        _addons.With(new FakeWallet(1_000_000));
        var job = await CompletedJobAsync(20_000, Alice, Bob);

        var result = await _jobs.ApproveAsync(job.Id, Finance);

        Assert.True(result.Succeeded, result.Message);
        Assert.Contains("Org Credits", result.Message);
        var alice = await accounts.GetAsync(Alice);
        Assert.Equal((10_000L, 10L), (alice.Credits, alice.Reputation));
    }

    [Fact]
    public async Task Without_the_treasury_accounts_only_gets_reputation_not_credits()
    {
        var accounts = UseAccounts();
        var job = await CompletedJobAsync(20_000, Alice);

        Assert.True((await _jobs.ApproveAsync(job.Id, Finance)).Succeeded);
        var alice = await accounts.GetAsync(Alice);
        Assert.Equal((0L, 10L), (alice.Credits, alice.Reputation));
    }

    [Fact]
    public async Task A_level_requirement_keeps_out_members_below_it_but_only_while_accounts_is_on()
    {
        var job = await _jobs.PostAsync(Draft("Bunker raid", 0, 3, minLevel: 1), Poster);
        Assert.Equal(JobOutcome.Ok, (await _jobs.AcceptAsync(job.Id, Alice)).Outcome); // no accounts: no levels to check

        var accounts = UseAccounts();
        var blocked = await _jobs.AcceptAsync(job.Id, Bob);
        Assert.Equal(JobOutcome.LevelTooLow, blocked.Outcome);
        Assert.Contains("Level 1+", blocked.Message);

        await accounts.AddReputationAsync(Bob, 100, "test", null);
        Assert.Equal(JobOutcome.Ok, (await _jobs.AcceptAsync(job.Id, Bob)).Outcome);
        Assert.Equal("🟦 Contractor (level 5+)", _jobs.Requirement(5));
    }

    [Fact]
    public async Task With_ious_on_a_short_treasury_pays_what_it_can_and_owes_the_rest()
    {
        var bonds = UseBonds();
        var wallet = new FakeWallet(30_000);
        _addons.With(wallet);
        var job = await CompletedJobAsync(100_000, Alice, Bob);

        var preview = await _jobs.PreviewPayoutAsync(job);
        Assert.False(preview.Blocked); // IOUs cover the gap
        Assert.Equal(70_000, preview.Shortfall);

        var result = await _jobs.ApproveAsync(job.Id, Finance);

        Assert.True(result.Succeeded, result.Message);
        Assert.Contains("IOUs", result.Message);
        Assert.Equal(0, wallet.Balance);
        Assert.Equal([(Alice, 20_000L), (Bob, 50_000L)], (await bonds.ListPendingAsync()).Select(b => (b.UserId, b.Amount)));

        // Money comes in; Bob can't jump the queue past Alice, but each member cashes in their own.
        wallet.Balance = 60_000;
        var bob = await bonds.RedeemForMemberAsync(Bob, Bob);
        Assert.True(bob.Succeeded, bob.Message);
        Assert.Equal(10_000, wallet.Balance);
        Assert.False((await bonds.RedeemOldestAsync(Finance)).Succeeded); // 10k can't cover Alice's 20k
        wallet.Balance = 25_000;
        Assert.Equal(1, (await bonds.RedeemOldestAsync(Finance)).Count);
        Assert.Empty(await bonds.ListPendingAsync());
    }

    [Fact]
    public async Task Without_ious_a_short_treasury_blocks_the_payout_screen()
    {
        _addons.With(new FakeWallet(10_000));
        var job = await CompletedJobAsync(50_000, Alice);
        Assert.True((await _jobs.PreviewPayoutAsync(job)).Blocked);
    }

    [Fact]
    public async Task Events_need_a_future_start_and_have_no_crew_limit()
    {
        var start = DateTimeOffset.UtcNow.AddDays(1);
        Assert.NotEmpty(_jobs.Validate(new JobDraft(JobKind.Event, "Fleet night", null, 0, 0, "combat", 0, DateTimeOffset.UtcNow.AddHours(-1), 2)));
        Assert.NotEmpty(_jobs.Validate(new JobDraft(JobKind.Event, "Fleet night", null, 0, 0, "combat", 0, start, 0)));

        var evt = await _jobs.PostAsync(new JobDraft(JobKind.Event, "Fleet night", null, 0, 0, "combat", 0, start, 3), Poster);
        Assert.True(evt.IsEvent);
        Assert.Equal("combat", evt.Area);
        foreach (var member in new[] { Alice, Bob, Carol, Finance })
        {
            Assert.Equal(JobOutcome.Ok, (await _jobs.AcceptAsync(evt.Id, member)).Outcome);
        }

        Assert.False((await _jobs.GetAsync(evt.Id))!.IsFull);
    }

    [Fact]
    public async Task Organisers_can_add_and_remove_crew_but_members_cannot()
    {
        var job = await PostAsync("Salvage", null, 0, 2, Poster);
        Assert.Equal(JobOutcome.NotAllowed, (await _jobs.AddByOrganiserAsync(job.Id, Bob, Alice, false)).Outcome);
        Assert.Equal(JobOutcome.Ok, (await _jobs.AddByOrganiserAsync(job.Id, Bob, Poster, false)).Outcome);
        Assert.Equal(JobOutcome.Ok, (await _jobs.RemoveByOrganiserAsync(job.Id, Bob, Alice, isJobAdmin: true)).Outcome);
        Assert.Empty((await _jobs.GetAsync(job.Id))!.Crew);
    }

    [Fact]
    public async Task Templates_save_a_job_to_post_again()
    {
        var job = await _jobs.PostAsync(Draft("Quantanium run", 80_000, 3, "Bring a Prospector", minLevel: 5) with { Area = "mining" }, Poster);
        var template = await _jobs.SaveTemplateAsync("Weekly mining", job);

        var loaded = Assert.Single(await _jobs.ListTemplatesAsync());
        Assert.Equal(("Weekly mining", "mining", 5, 80_000L), (loaded.Name, loaded.Area, loaded.MinLevel, loaded.Reward));
        Assert.True(await _jobs.DeleteTemplateAsync(template.Id));
        Assert.Empty(await _jobs.ListTemplatesAsync());
    }
}
