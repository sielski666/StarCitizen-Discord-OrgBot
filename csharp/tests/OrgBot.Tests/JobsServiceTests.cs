using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Events;
using OrgBot.Core.Events;
using OrgBot.Modules.Jobs;

namespace OrgBot.Tests;

public sealed class JobsServiceTests : IDisposable
{
    private const ulong Poster = 100, Alice = 200, Bob = 300, Carol = 400;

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

    [Fact]
    public async Task Posting_a_job_stores_it_and_publishes_an_event()
    {
        var job = await _jobs.PostAsync("  Cargo haul  ", "Meet at Area18", 25_000, 3, Poster);

        Assert.Equal("Cargo haul", job.Title);
        Assert.Equal(JobStatus.Open, job.Status);
        Assert.Empty(job.Crew);
        var open = Assert.Single(await _jobs.ListOpenAsync());
        Assert.Equal(job.Id, open.Id);

        var posted = Assert.Single(_published);
        Assert.Equal(("jobs", "job.posted"), (posted.Source, posted.Type));
        Assert.Equal(job.Id.ToString(), Assert.IsType<JobDto>(posted.Data).Id);
    }

    [Fact]
    public async Task Crew_fills_up_and_rejects_duplicates_and_overflow()
    {
        var job = await _jobs.PostAsync("Medevac", null, 0, 2, Poster);

        Assert.Equal(JobOutcome.Ok, (await _jobs.AcceptAsync(job.Id, Alice)).Outcome);
        Assert.Equal(JobOutcome.AlreadyInCrew, (await _jobs.AcceptAsync(job.Id, Alice)).Outcome);
        var second = await _jobs.AcceptAsync(job.Id, Bob);
        Assert.Equal(JobOutcome.Ok, second.Outcome);
        Assert.Equal([Alice, Bob], second.Job!.Crew);
        Assert.Equal(JobOutcome.Full, (await _jobs.AcceptAsync(job.Id, Carol)).Outcome);

        Assert.Equal(JobOutcome.Ok, (await _jobs.LeaveAsync(job.Id, Alice)).Outcome);
        Assert.Equal(JobOutcome.NotInCrew, (await _jobs.LeaveAsync(job.Id, Alice)).Outcome);
        Assert.Equal(JobOutcome.Ok, (await _jobs.AcceptAsync(job.Id, Carol)).Outcome);

        Assert.Contains(_published, e => e.Type == "job.crew_joined");
        Assert.Contains(_published, e => e.Type == "job.crew_left");
    }

    [Fact]
    public async Task Only_the_poster_or_a_manager_can_close_and_closed_jobs_take_no_crew()
    {
        var job = await _jobs.PostAsync("Mining run", null, 10_000, 4, Poster);

        Assert.Equal(JobOutcome.NotAllowed, (await _jobs.CloseAsync(job.Id, Alice, canManage: false)).Outcome);
        Assert.Equal(JobOutcome.Ok, (await _jobs.CloseAsync(job.Id, Alice, canManage: true)).Outcome);
        Assert.Equal(JobOutcome.NotOpen, (await _jobs.CloseAsync(job.Id, Poster, canManage: false)).Outcome);
        Assert.Equal(JobOutcome.NotOpen, (await _jobs.AcceptAsync(job.Id, Bob)).Outcome);
        Assert.Empty(await _jobs.ListOpenAsync());
        Assert.Equal(JobOutcome.NotFound, (await _jobs.AcceptAsync(9999, Bob)).Outcome);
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
}
