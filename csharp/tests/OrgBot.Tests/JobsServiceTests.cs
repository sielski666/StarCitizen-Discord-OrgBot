using Discord;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Events;
using OrgBot.Core.Events;
using OrgBot.Modules.Jobs;

namespace OrgBot.Tests;

public sealed class JobsServiceTests : IDisposable
{
    private const ulong Poster = 100, Alice = 200, Bob = 300, Carol = 400, Finance = 500;

    private readonly InMemoryDb _db = new();
    private readonly InMemoryEventBus _bus = new(NullLogger<InMemoryEventBus>.Instance);
    private readonly List<OrgEvent> _published = [];
    private readonly JobsService _jobs;

    public JobsServiceTests()
    {
        var repository = new JobsRepository(_db);
        repository.EnsureSchemaAsync(CancellationToken.None).GetAwaiter().GetResult();
        _bus.Subscribe((e, _) => { _published.Add(e); return Task.CompletedTask; });
        _jobs = new JobsService(repository, new FakeOrgGuild(), _bus, Options.Create(new JobsOptions()), TimeProvider.System);
    }

    public void Dispose() => _db.Dispose();

    private async Task<Job> CompletedJobAsync(long reward, params ulong[] crew)
    {
        var job = await _jobs.PostAsync("Cargo haul", null, reward, Math.Max(crew.Length, 1), Poster);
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
        var job = await _jobs.PostAsync("  Cargo haul  ", "Meet at Area18", 25_000, 3, Poster);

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
        var job = await _jobs.PostAsync("Medevac", null, 0, 2, Poster);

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
        var job = await _jobs.PostAsync("Mining run", null, 10_000, 2, Poster);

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

        var result = await _jobs.ApproveAsync(job.Id, Finance, wallet);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(JobStatus.Paid, result.Job!.Status);
        var request = Assert.Single(wallet.Requests);
        Assert.Equal(("jobs", job.Id.ToString(), Finance), (request.Source, request.Reference, request.ApprovedBy));
        Assert.Equal([(Alice, 33_334L), (Bob, 33_334L), (Carol, 33_333L)], request.Payouts.Select(p => (p.UserId, p.Amount)));
        Assert.Equal(1_000_000 - 100_001, wallet.Balance);
        var paid = Assert.IsType<JobEventData>(_published.Single(e => e.Type == "job.paid").Data);
        Assert.Equal(3, paid.Payouts!.Count);

        // A second click (or a second Finance member) can't pay twice.
        Assert.Equal(JobOutcome.WrongStatus, (await _jobs.ApproveAsync(job.Id, Finance, wallet)).Outcome);
        Assert.Single(wallet.Requests);
    }

    [Fact]
    public async Task A_failed_payment_leaves_the_job_waiting_for_payout()
    {
        var job = await CompletedJobAsync(50_000, Alice);
        var wallet = new FakeWallet(10_000);

        var result = await _jobs.ApproveAsync(job.Id, Finance, wallet);

        Assert.Equal(JobOutcome.PaymentFailed, result.Outcome);
        Assert.Contains("Not enough", result.Message);
        Assert.Equal(JobStatus.Completed, (await _jobs.GetAsync(job.Id))!.Status);
        Assert.DoesNotContain(_published, e => e.Type == "job.paid");

        wallet.Balance = 60_000; // Finance deposits more
        Assert.True((await _jobs.ApproveAsync(job.Id, Finance, wallet)).Succeeded);
    }

    [Fact]
    public async Task Without_the_treasury_approving_just_marks_it_paid()
    {
        var job = await CompletedJobAsync(50_000, Alice);

        var result = await _jobs.ApproveAsync(job.Id, Finance, wallet: null);

        Assert.True(result.Succeeded);
        Assert.Contains("pay the crew in-game", result.Message);
        Assert.Equal(JobStatus.Paid, result.Job!.Status);
    }

    [Fact]
    public async Task Cancelling_works_until_paid_and_only_for_the_poster_or_a_job_admin()
    {
        var open = await _jobs.PostAsync("Escort", null, 0, 2, Poster);
        Assert.Equal(JobOutcome.NotAllowed, (await _jobs.CancelAsync(open.Id, Alice, false)).Outcome);
        Assert.Equal(JobOutcome.Ok, (await _jobs.CancelAsync(open.Id, Poster, false)).Outcome);
        Assert.Equal(JobOutcome.WrongStatus, (await _jobs.CancelAsync(open.Id, Poster, false)).Outcome);

        var completed = await CompletedJobAsync(0, Alice);
        Assert.Equal(JobOutcome.Ok, (await _jobs.CancelAsync(completed.Id, Bob, isJobAdmin: true)).Outcome);

        var paid = await CompletedJobAsync(0, Alice);
        await _jobs.ApproveAsync(paid.Id, Finance, null);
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
        await Assert.ThrowsAnyAsync<ArgumentException>(() => _jobs.PostAsync(title, null, reward, crew, Poster));
    }

    private sealed class FakeWallet(long balance) : IOrgWallet
    {
        public long Balance { get; set; } = balance;

        public List<WalletPayoutRequest> Requests { get; } = [];

        public string ProvidedBy => "treasury";

        public Task<long> GetBalanceAsync(CancellationToken cancellationToken = default) => Task.FromResult(Balance);

        public Task<bool> IsFinanceAsync(IGuildUser member, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<WalletPayoutResult> PayOutAsync(WalletPayoutRequest request, CancellationToken cancellationToken = default)
        {
            var total = request.Payouts.Sum(p => p.Amount);
            if (total > Balance)
            {
                return Task.FromResult(new WalletPayoutResult(false, Balance, "Not enough in the treasury."));
            }

            Balance -= total;
            Requests.Add(request);
            return Task.FromResult(new WalletPayoutResult(true, Balance, "Paid."));
        }
    }
}
