using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Jobs;

/// <summary>
/// Job board rules, shared by the buttons and the web API. Publishes <c>job.posted</c>, <c>job.crew_joined</c>,
/// <c>job.crew_left</c>, <c>job.completed</c>, <c>job.paid</c> and <c>job.cancelled</c>.
/// </summary>
public sealed class JobsService(JobsRepository repository, IOrgGuild guild, IOrgEventBus events, IOptions<JobsOptions> options, TimeProvider time)
{
    public const string Source = "jobs";

    public int MaxCrewSize => options.Value.MaxCrewSize;

    public async Task<Job> PostAsync(string title, string? description, long reward, int crewSize, ulong postedBy, CancellationToken ct = default)
    {
        title = title.Trim();
        if (title.Length is 0 or > 100)
        {
            throw new ArgumentException("The job name must be 1 to 100 characters.", nameof(title));
        }

        if (crewSize < 1 || crewSize > MaxCrewSize)
        {
            throw new ArgumentOutOfRangeException(nameof(crewSize), $"Crew size must be between 1 and {MaxCrewSize}.");
        }

        if (reward < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(reward), "The reward can't be negative.");
        }

        var id = await repository.InsertAsync(guild.GuildId, title, string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            reward, crewSize, postedBy, time.GetUtcNow(), ct);
        var job = (await repository.GetAsync(guild.GuildId, id, ct))!;
        await PublishAsync("job.posted", job, ct: ct);
        return job;
    }

    public Task<Job?> GetAsync(long id, CancellationToken ct = default) => repository.GetAsync(guild.GuildId, id, ct);

    public Task<IReadOnlyList<Job>> ListOpenAsync(CancellationToken ct = default) =>
        repository.ListByStatusAsync(guild.GuildId, JobStatus.Open, ct);

    public Task<IReadOnlyList<Job>> ListWaitingForPayoutAsync(CancellationToken ct = default) =>
        repository.ListByStatusAsync(guild.GuildId, JobStatus.Completed, ct);

    public Task<IReadOnlyList<Job>> ListMineAsync(ulong userId, CancellationToken ct = default) =>
        repository.ListActiveForUserAsync(guild.GuildId, userId, ct);

    public Task SetCardAsync(long id, ulong channelId, ulong messageId, CancellationToken ct = default) =>
        repository.SetCardAsync(guild.GuildId, id, channelId, messageId, ct);

    public async Task<JobActionResult> AcceptAsync(long id, ulong userId, CancellationToken ct = default)
    {
        var result = await repository.AddCrewAsync(guild.GuildId, id, userId, time.GetUtcNow(), ct);
        if (result.Succeeded)
        {
            await PublishAsync("job.crew_joined", result.Job!, userId, ct: ct);
        }

        return Describe(result, $"You're on the crew for **{result.Job?.Title}**.");
    }

    public async Task<JobActionResult> LeaveAsync(long id, ulong userId, CancellationToken ct = default)
    {
        var result = await repository.RemoveCrewAsync(guild.GuildId, id, userId, ct);
        if (result.Succeeded)
        {
            await PublishAsync("job.crew_left", result.Job!, userId, ct: ct);
        }

        return Describe(result, $"You left the crew for **{result.Job?.Title}**.");
    }

    /// <summary>The poster (or a job admin) says the work is done. Finance then approves the payout.</summary>
    public async Task<JobActionResult> CompleteAsync(long id, ulong userId, bool isJobAdmin, CancellationToken ct = default)
    {
        var job = await repository.GetAsync(guild.GuildId, id, ct);
        JobActionResult result = job switch
        {
            null => new(JobOutcome.NotFound),
            _ when job.PostedBy != userId && !isJobAdmin => new(JobOutcome.NotAllowed, job),
            { Status: not JobStatus.Open } => new(JobOutcome.WrongStatus, job),
            { Crew.Count: 0 } => new(JobOutcome.NoCrew, job),
            _ => await repository.TransitionAsync(guild.GuildId, id, [JobStatus.Open], JobStatus.Completed, ct)
                ? new(JobOutcome.Ok, await repository.GetAsync(guild.GuildId, id, ct))
                : new(JobOutcome.WrongStatus, job),
        };
        if (result.Succeeded)
        {
            await PublishAsync("job.completed", result.Job!, userId, ct: ct);
        }

        return Describe(result, "Marked complete. Finance has been asked to approve the payout.");
    }

    public async Task<JobActionResult> CancelAsync(long id, ulong userId, bool isJobAdmin, CancellationToken ct = default)
    {
        var job = await repository.GetAsync(guild.GuildId, id, ct);
        JobActionResult result = job switch
        {
            null => new(JobOutcome.NotFound),
            _ when job.PostedBy != userId && !isJobAdmin => new(JobOutcome.NotAllowed, job),
            _ => await repository.TransitionAsync(guild.GuildId, id, [JobStatus.Open, JobStatus.Completed], JobStatus.Cancelled, ct)
                ? new(JobOutcome.Ok, await repository.GetAsync(guild.GuildId, id, ct))
                : new(JobOutcome.WrongStatus, job),
        };
        if (result.Succeeded)
        {
            await PublishAsync("job.cancelled", result.Job!, userId, ct: ct);
        }

        return Describe(result, "Job cancelled.");
    }

    /// <summary>
    /// Pays a completed job. With a wallet (the treasury add-on is on), the reward is paid out of the treasury,
    /// split across the crew. Without one, the job is just marked as paid (the org pays outside the bot).
    /// </summary>
    public async Task<JobActionResult> ApproveAsync(long id, ulong approverId, IOrgWallet? wallet, CancellationToken ct = default)
    {
        var job = await repository.GetAsync(guild.GuildId, id, ct);
        if (job is null)
        {
            return Describe(new JobActionResult(JobOutcome.NotFound), "");
        }

        // Claim the job first so a double click can't pay twice.
        if (!await repository.TransitionAsync(guild.GuildId, id, [JobStatus.Completed], JobStatus.Paid, ct))
        {
            return Describe(new JobActionResult(JobOutcome.WrongStatus, job), "");
        }

        var payouts = SplitReward(job.Reward, job.Crew);
        if (wallet is not null && job.Reward > 0)
        {
            var paid = await wallet.PayOutAsync(new WalletPayoutRequest(
                Source, job.Id.ToString(), $"Job #{job.Id}: {job.Title}",
                payouts.Select(p => new WalletPayout(p.UserId, p.Amount)).ToList(), approverId), ct);
            if (!paid.Succeeded)
            {
                await repository.TransitionAsync(guild.GuildId, id, [JobStatus.Paid], JobStatus.Completed, ct);
                return new JobActionResult(JobOutcome.PaymentFailed, job, paid.Message);
            }
        }

        var updated = (await repository.GetAsync(guild.GuildId, id, ct))!;
        await PublishAsync("job.paid", updated, approverId, payouts, ct);
        var message = wallet is null || job.Reward == 0
            ? "Marked as paid. Remember to pay the crew in-game."
            : $"Paid {job.Reward:N0} aUEC from the treasury: {string.Join(", ", payouts.Select(p => $"<@{p.UserId}> {p.Amount:N0}"))}.";
        return new JobActionResult(JobOutcome.Ok, updated, message);
    }

    /// <summary>Splits a reward evenly. Any leftover aUEC goes one each to the first members to join.</summary>
    public static IReadOnlyList<CrewPayout> SplitReward(long reward, IReadOnlyList<ulong> crew)
    {
        if (crew.Count == 0)
        {
            return [];
        }

        var share = reward / crew.Count;
        var leftover = reward % crew.Count;
        return crew.Select((userId, index) => new CrewPayout(userId, share + (index < leftover ? 1 : 0))).ToList();
    }

    private Task PublishAsync(string type, Job job, ulong? userId = null, IReadOnlyList<CrewPayout>? payouts = null, CancellationToken ct = default) =>
        events.PublishAsync(new OrgEvent(Source, type, new JobEventData(
            JobDto.From(job), userId?.ToString(), payouts?.Select(p => new CrewPayoutDto(p.UserId.ToString(), p.Amount)).ToList())), ct);

    private static JobActionResult Describe(JobActionResult result, string success) => result with
    {
        Message = result.Outcome switch
        {
            JobOutcome.Ok => success,
            JobOutcome.NotFound => "That job doesn't exist any more.",
            JobOutcome.WrongStatus => result.Job?.Status switch
            {
                JobStatus.Completed => "That job is already finished and waiting for payout.",
                JobStatus.Paid => "That job has already been paid.",
                JobStatus.Cancelled => "That job was cancelled.",
                _ => "That job can't do that right now.",
            },
            JobOutcome.Full => "Sorry, the crew is already full.",
            JobOutcome.AlreadyInCrew => "You're already on this crew.",
            JobOutcome.NotInCrew => "You're not on this crew.",
            JobOutcome.NotAllowed => "Only the person who posted the job, or a job admin, can do that.",
            JobOutcome.NoCrew => "Nobody has joined the crew yet, so there's no one to pay. Cancel the job instead if it's off.",
            _ => result.Message ?? result.Outcome.ToString(),
        },
    };
}
