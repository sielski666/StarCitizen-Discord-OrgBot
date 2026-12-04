using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Jobs;

/// <summary>Job board rules. Used by both the slash commands and the web API, and publishes <c>job.*</c> events.</summary>
public sealed class JobsService(JobsRepository repository, IOrgGuild guild, IOrgEventBus events, IOptions<JobsOptions> options, TimeProvider time)
{
    public const string Source = "jobs";

    public async Task<Job> PostAsync(string title, string? description, long reward, int crewSize, ulong postedBy, CancellationToken ct = default)
    {
        title = title.Trim();
        if (title.Length is 0 or > 100)
        {
            throw new ArgumentException("Title must be 1 to 100 characters.", nameof(title));
        }

        if (crewSize < 1 || crewSize > options.Value.MaxCrewSize)
        {
            throw new ArgumentOutOfRangeException(nameof(crewSize), $"Crew size must be 1 to {options.Value.MaxCrewSize}.");
        }

        if (reward < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(reward), "Reward can't be negative.");
        }

        var id = await repository.InsertAsync(guild.GuildId, title, string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            reward, crewSize, postedBy, time.GetUtcNow(), ct);
        var job = (await repository.GetAsync(guild.GuildId, id, ct))!;
        await events.PublishAsync(new OrgEvent(Source, "job.posted", JobDto.From(job)), ct);
        return job;
    }

    public Task<IReadOnlyList<Job>> ListOpenAsync(CancellationToken ct = default) => repository.ListOpenAsync(guild.GuildId, ct);

    public Task<Job?> GetAsync(long id, CancellationToken ct = default) => repository.GetAsync(guild.GuildId, id, ct);

    public async Task<JobActionResult> AcceptAsync(long id, ulong userId, CancellationToken ct = default)
    {
        var result = await repository.AddCrewAsync(guild.GuildId, id, userId, time.GetUtcNow(), ct);
        if (result.Succeeded)
        {
            await events.PublishAsync(new OrgEvent(Source, "job.crew_joined", new { job = JobDto.From(result.Job!), userId = userId.ToString() }), ct);
        }

        return result with { Message = Describe(result) };
    }

    public async Task<JobActionResult> LeaveAsync(long id, ulong userId, CancellationToken ct = default)
    {
        var result = await repository.RemoveCrewAsync(guild.GuildId, id, userId, ct);
        if (result.Succeeded)
        {
            await events.PublishAsync(new OrgEvent(Source, "job.crew_left", new { job = JobDto.From(result.Job!), userId = userId.ToString() }), ct);
        }

        return result with { Message = Describe(result) };
    }

    /// <param name="canManage">True if the caller may close anyone's job (for example they have Manage Server).</param>
    public async Task<JobActionResult> CloseAsync(long id, ulong userId, bool canManage, CancellationToken ct = default)
    {
        var job = await repository.GetAsync(guild.GuildId, id, ct);
        JobActionResult result;
        if (job is null)
        {
            result = new JobActionResult(JobOutcome.NotFound);
        }
        else if (job.PostedBy != userId && !canManage)
        {
            result = new JobActionResult(JobOutcome.NotAllowed, job);
        }
        else if (job.Status != JobStatus.Open)
        {
            result = new JobActionResult(JobOutcome.NotOpen, job);
        }
        else
        {
            var closed = await repository.SetStatusAsync(guild.GuildId, id, JobStatus.Closed, ct);
            await events.PublishAsync(new OrgEvent(Source, "job.closed", JobDto.From(closed!)), ct);
            result = new JobActionResult(JobOutcome.Ok, closed);
        }

        return result with { Message = Describe(result) };
    }

    public static string Describe(JobActionResult result) => result.Outcome switch
    {
        JobOutcome.Ok => "Done.",
        JobOutcome.NotFound => "No job with that number.",
        JobOutcome.NotOpen => "That job is already closed.",
        JobOutcome.Full => "That job's crew is full.",
        JobOutcome.AlreadyInCrew => "You're already on that crew.",
        JobOutcome.NotInCrew => "You're not on that crew.",
        JobOutcome.NotAllowed => "Only the person who posted the job, or a server manager, can do that.",
        _ => result.Outcome.ToString(),
    };
}
