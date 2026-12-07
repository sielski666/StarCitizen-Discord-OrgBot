using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Jobs;

/// <summary>
/// Job board rules, shared by the buttons and the web API. Publishes <c>job.posted</c>, <c>job.crew_joined</c>,
/// <c>job.crew_left</c>, <c>job.completed</c>, <c>job.paid</c> and <c>job.cancelled</c>.
/// </summary>
/// <remarks>
/// Works on its own, and does more when other features are on: Treasury pays the crew, IOUs cover a short treasury,
/// and Accounts puts the pay into Org Credits, gives reputation, and lets jobs require a level.
/// </remarks>
public sealed class JobsService(
    JobsRepository repository, IOrgGuild guild, IOrgEventBus events, IOptions<JobsOptions> options, TimeProvider time, IAddonServices addons)
{
    public const string Source = "jobs";
    public const int MaxEventHours = 24;

    public int MaxCrewSize => options.Value.MaxCrewSize;

    public IOrgWallet? Wallet => addons.GetActive<IOrgWallet>();

    public IPayoutBonds? Bonds => addons.GetActive<IPayoutBonds>();

    public IMemberAccounts? Accounts => addons.GetActive<IMemberAccounts>();

    public DateTimeOffset Now => time.GetUtcNow();

    /// <summary>Everything wrong with a draft, in plain words. Empty if it's fine.</summary>
    public IReadOnlyList<string> Validate(JobDraft draft)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(draft.Title) || draft.Title.Trim().Length > 100)
        {
            problems.Add("Name: give it a name of up to 100 characters.");
        }

        if (draft.Reward < 0)
        {
            problems.Add("Reward: it can't be negative.");
        }

        if (draft.Kind == JobKind.Job && (draft.CrewSize < 1 || draft.CrewSize > MaxCrewSize))
        {
            problems.Add($"Crew: enter a number from 1 to {MaxCrewSize}.");
        }

        if (draft.Kind == JobKind.Event)
        {
            if (draft.StartsAt is not { } start || start <= Now)
            {
                problems.Add($"Start time: it must be in the future. Try {EventTime.Examples}.");
            }

            if (draft.DurationHours is < 1 or > MaxEventHours)
            {
                problems.Add($"Length: enter a number of hours from 1 to {MaxEventHours}.");
            }
        }

        return problems;
    }

    public async Task<Job> PostAsync(JobDraft draft, ulong postedBy, CancellationToken ct = default)
    {
        if (Validate(draft) is { Count: > 0 } problems)
        {
            throw new ArgumentException(string.Join(" ", problems), nameof(draft));
        }

        draft = draft with
        {
            Title = draft.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(draft.Description) ? null : draft.Description.Trim(),
            Area = JobAreas.Normalize(draft.Area),
            MinLevel = Math.Max(0, draft.MinLevel),
            CrewSize = draft.Kind == JobKind.Event ? Math.Max(0, draft.CrewSize) : draft.CrewSize,
        };
        var id = await repository.InsertAsync(guild.GuildId, draft, postedBy, Now, ct);
        var job = (await repository.GetAsync(guild.GuildId, id, ct))!;
        await PublishAsync("job.posted", job, ct: ct);
        return job;
    }

    public Task<Job?> GetAsync(long id, CancellationToken ct = default) => repository.GetAsync(guild.GuildId, id, ct);

    public Task<Job?> FindByScheduledEventAsync(ulong eventId, CancellationToken ct = default) =>
        repository.FindByScheduledEventAsync(guild.GuildId, eventId, ct);

    public Task SetScheduledEventAsync(long id, ulong eventId, CancellationToken ct = default) =>
        repository.SetScheduledEventAsync(guild.GuildId, id, eventId, ct);

    public Task<IReadOnlyList<Job>> ListOpenAsync(CancellationToken ct = default) =>
        repository.ListByStatusAsync(guild.GuildId, JobStatus.Open, ct);

    public Task<IReadOnlyList<Job>> ListWaitingForPayoutAsync(CancellationToken ct = default) =>
        repository.ListByStatusAsync(guild.GuildId, JobStatus.Completed, ct);

    public Task<IReadOnlyList<Job>> ListMineAsync(ulong userId, CancellationToken ct = default) =>
        repository.ListActiveForUserAsync(guild.GuildId, userId, ct);

    public Task SetCardAsync(long id, ulong channelId, ulong messageId, CancellationToken ct = default) =>
        repository.SetCardAsync(guild.GuildId, id, channelId, messageId, ct);

    /// <summary>The tier needed for a level, for display ("🟦 Contractor (level 5+)"). Null if no Accounts feature.</summary>
    public string? Requirement(int minLevel)
    {
        if (minLevel <= 0)
        {
            return null;
        }

        var tier = Accounts?.Tiers.LastOrDefault(t => t.Level <= minLevel);
        return tier is not null && tier.Level == minLevel ? tier.Display : $"Level {minLevel}+";
    }

    public async Task<JobActionResult> AcceptAsync(long id, ulong userId, CancellationToken ct = default)
    {
        var job = await repository.GetAsync(guild.GuildId, id, ct);
        if (job is { MinLevel: > 0, Status: JobStatus.Open } && Accounts is { } accounts)
        {
            var account = await accounts.GetAsync(userId, ct);
            if (account.Level < job.MinLevel)
            {
                return new JobActionResult(JobOutcome.LevelTooLow, job,
                    $"This {job.Noun} needs **{Requirement(job.MinLevel)}**. You're level {account.Level}: finish more jobs to level up.");
            }
        }

        var result = await repository.AddCrewAsync(guild.GuildId, id, userId, Now, ct);
        if (result.Succeeded)
        {
            await PublishAsync("job.crew_joined", result.Job!, userId, ct: ct);
        }

        return Describe(result, result.Job?.IsEvent == true
            ? $"You're going to **{result.Job.Title}**."
            : $"You're on the crew for **{result.Job?.Title}**.");
    }

    public async Task<JobActionResult> LeaveAsync(long id, ulong userId, CancellationToken ct = default)
    {
        var result = await repository.RemoveCrewAsync(guild.GuildId, id, userId, ct);
        if (result.Succeeded)
        {
            await PublishAsync("job.crew_left", result.Job!, userId, ct: ct);
        }

        return Describe(result, result.Job?.IsEvent == true ? $"You're no longer going to **{result.Job.Title}**." : $"You left the crew for **{result.Job?.Title}**.");
    }

    /// <summary>The poster or a job admin adds someone (no level check: they're vouching for them).</summary>
    public async Task<JobActionResult> AddByOrganiserAsync(long id, ulong userId, ulong actorId, bool isJobAdmin, CancellationToken ct = default)
    {
        if (await CheckOrganiserAsync(id, actorId, isJobAdmin, ct) is { } refused)
        {
            return refused;
        }

        var result = await repository.AddCrewAsync(guild.GuildId, id, userId, Now, ct);
        if (result.Succeeded)
        {
            await PublishAsync("job.crew_joined", result.Job!, userId, ct: ct);
        }

        var described = Describe(result, $"Added <@{userId}>.");
        return result.Outcome == JobOutcome.AlreadyInCrew ? described with { Message = $"<@{userId}> is already on it." } : described;
    }

    /// <summary>The poster or a job admin removes someone, including no-shows after the job is marked complete.</summary>
    public async Task<JobActionResult> RemoveByOrganiserAsync(long id, ulong userId, ulong actorId, bool isJobAdmin, CancellationToken ct = default)
    {
        if (await CheckOrganiserAsync(id, actorId, isJobAdmin, ct) is { } refused)
        {
            return refused;
        }

        var result = await repository.RemoveCrewAsync(guild.GuildId, id, userId, ct, allowCompleted: true);
        if (result.Succeeded)
        {
            await PublishAsync("job.crew_left", result.Job!, userId, ct: ct);
        }

        var described = Describe(result, $"Removed <@{userId}>. They won't be paid for it.");
        return result.Outcome == JobOutcome.NotInCrew ? described with { Message = $"<@{userId}> isn't on it." } : described;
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

        return Describe(result, job?.IsEvent == true
            ? "Marked complete. Remove any no-shows with **Manage attendees** before Finance approves the payout."
            : "Marked complete. Finance has been asked to approve the payout.");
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

        return Describe(result, job?.IsEvent == true ? "Event cancelled." : "Job cancelled.");
    }

    /// <summary>What approving would do right now, for the "Are you sure?" screen.</summary>
    public async Task<PayoutPreview> PreviewPayoutAsync(Job job, CancellationToken ct = default)
    {
        var payouts = SplitReward(job.Reward, job.Crew);
        var balance = Wallet is { } wallet ? await wallet.GetBalanceAsync(ct) : (long?)null;
        return new PayoutPreview(job, payouts, balance, Bonds is not null, Accounts is not null);
    }

    /// <summary>
    /// Pays a completed job: from the treasury if it's on (with IOUs for any shortfall if that's on), into Org Credits if
    /// Accounts is on, plus reputation for the crew. Without the treasury the job is just marked as paid.
    /// </summary>
    public async Task<JobActionResult> ApproveAsync(long id, ulong approverId, CancellationToken ct = default)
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
        IReadOnlyList<CrewPayout> paidNow = payouts;
        IReadOnlyList<CrewPayout> owed = [];
        var wallet = Wallet;
        if (wallet is not null && job.Reward > 0)
        {
            var request = new WalletPayoutRequest(Source, job.Id.ToString(), $"{(job.IsEvent ? "Event" : "Job")} #{job.Id}: {job.Title}",
                payouts.Select(p => new WalletPayout(p.UserId, p.Amount)).ToList(), approverId);
            string? failure = null;
            if (Bonds is { } bonds)
            {
                var settled = await bonds.SettleAsync(request, ct);
                failure = settled.Succeeded ? null : settled.Message;
                paidNow = settled.PaidNow.Select(p => new CrewPayout(p.UserId, p.Amount)).ToList();
                owed = settled.Bonded.Select(p => new CrewPayout(p.UserId, p.Amount)).ToList();
            }
            else
            {
                var paid = await wallet.PayOutAsync(request, ct);
                failure = paid.Succeeded ? null : paid.Message;
            }

            if (failure is not null)
            {
                await repository.TransitionAsync(guild.GuildId, id, [JobStatus.Paid], JobStatus.Completed, ct);
                return new JobActionResult(JobOutcome.PaymentFailed, job, failure);
            }
        }

        var accounts = Accounts;
        if (accounts is not null)
        {
            if (wallet is not null)
            {
                foreach (var payout in paidNow.Where(p => p.Amount > 0))
                {
                    await accounts.CreditAsync(payout.UserId, payout.Amount, "payout", $"{job.Noun} #{job.Id}: {job.Title}", ct);
                }
            }

            await accounts.AwardJobReputationAsync(job.Crew, $"{job.Noun} #{job.Id}", ct);
        }

        var updated = (await repository.GetAsync(guild.GuildId, id, ct))!;
        await PublishAsync("job.paid", updated, approverId, paidNow, ct);
        return new JobActionResult(JobOutcome.Ok, updated, PaidMessage(job, wallet is not null, accounts is not null, paidNow, owed));
    }

    public static string PaidMessage(Job job, bool treasury, bool credits, IReadOnlyList<CrewPayout> paidNow, IReadOnlyList<CrewPayout> owed)
    {
        if (!treasury || job.Reward == 0)
        {
            return "Marked as paid." + (job.Reward > 0 ? " Remember to pay the crew in-game." : "") +
                   (credits ? " The crew got their reputation." : "");
        }

        var where = credits ? " into the crew's Org Credits" : "";
        var text = paidNow.Count == 0
            ? "The treasury is empty, so nothing was paid now."
            : $"Paid {paidNow.Sum(p => p.Amount):N0} aUEC from the treasury{where}: {string.Join(", ", paidNow.Select(p => $"<@{p.UserId}> {p.Amount:N0}"))}.";
        if (owed.Count > 0)
        {
            text += $"\nIOUs written for the rest: {string.Join(", ", owed.Select(p => $"<@{p.UserId}> {p.Amount:N0}"))}. " +
                    "They cash them in from **IOUs** when the treasury has money.";
        }

        return text;
    }

    public async Task<JobTemplate> SaveTemplateAsync(string name, Job job, CancellationToken ct = default)
    {
        name = name.Trim();
        if (name.Length is 0 or > 50)
        {
            throw new ArgumentException("Template names are 1 to 50 characters.", nameof(name));
        }

        var draft = new JobDraft(job.Kind, job.Title, job.Description, job.Reward, job.CrewSize, job.Area, job.MinLevel, null, job.DurationHours);
        var id = await repository.InsertTemplateAsync(guild.GuildId, name, draft, ct);
        return (await ListTemplatesAsync(ct)).First(t => t.Id == id);
    }

    public Task<IReadOnlyList<JobTemplate>> ListTemplatesAsync(CancellationToken ct = default) => repository.ListTemplatesAsync(guild.GuildId, ct);

    public async Task<JobTemplate?> GetTemplateAsync(long id, CancellationToken ct = default) =>
        (await ListTemplatesAsync(ct)).FirstOrDefault(t => t.Id == id);

    public Task<bool> DeleteTemplateAsync(long id, CancellationToken ct = default) => repository.DeleteTemplateAsync(guild.GuildId, id, ct);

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

    private async Task<JobActionResult?> CheckOrganiserAsync(long id, ulong actorId, bool isJobAdmin, CancellationToken ct)
    {
        var job = await repository.GetAsync(guild.GuildId, id, ct);
        return job switch
        {
            null => Describe(new JobActionResult(JobOutcome.NotFound), ""),
            _ when job.PostedBy != actorId && !isJobAdmin => Describe(new JobActionResult(JobOutcome.NotAllowed, job), ""),
            _ => null,
        };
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
                JobStatus.Completed => $"That {result.Job.Noun} is already finished and waiting for payout.",
                JobStatus.Paid => $"That {result.Job.Noun} has already been paid.",
                JobStatus.Cancelled => $"That {result.Job.Noun} was cancelled.",
                _ => "That can't be done right now.",
            },
            JobOutcome.Full => "Sorry, the crew is already full.",
            JobOutcome.AlreadyInCrew => result.Job?.IsEvent == true ? "You're already going." : "You're already on this crew.",
            JobOutcome.NotInCrew => result.Job?.IsEvent == true ? "You weren't signed up." : "You're not on this crew.",
            JobOutcome.NotAllowed => $"Only the person who posted the {result.Job?.Noun ?? "job"}, or a job admin, can do that.",
            JobOutcome.NoCrew => result.Job?.IsEvent == true
                ? "Nobody is signed up, so there's no one to pay. Cancel the event instead if it's off."
                : "Nobody has joined the crew yet, so there's no one to pay. Cancel the job instead if it's off.",
            _ => result.Message ?? result.Outcome.ToString(),
        },
    };
}

/// <summary>What approving a payout would do.</summary>
public sealed record PayoutPreview(Job Job, IReadOnlyList<CrewPayout> Payouts, long? TreasuryBalance, bool BondsOn, bool CreditsOn)
{
    /// <summary>Without IOUs, a short treasury blocks the payout.</summary>
    public bool Blocked => TreasuryBalance is { } balance && balance < Job.Reward && !BondsOn;

    public long Shortfall => TreasuryBalance is { } balance ? Math.Max(0, Job.Reward - Math.Max(0, balance)) : 0;
}
