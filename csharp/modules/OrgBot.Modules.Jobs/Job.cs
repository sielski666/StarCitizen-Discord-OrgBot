namespace OrgBot.Modules.Jobs;

/// <summary>Open → Completed (work done, waiting for Finance) → Paid. Open or Completed jobs can be Cancelled.</summary>
public enum JobStatus
{
    Open,
    Completed,
    Paid,
    Cancelled,
}

/// <summary>A normal job has a crew; an event has attendees, a start time and a matching Discord event.</summary>
public enum JobKind
{
    Job,
    Event,
}

public sealed record Job(
    long Id,
    string Title,
    string? Description,
    long Reward,
    int CrewSize,
    ulong PostedBy,
    JobStatus Status,
    DateTimeOffset CreatedAt,
    IReadOnlyList<ulong> Crew,
    ulong CardChannelId = 0,
    ulong CardMessageId = 0)
{
    public JobKind Kind { get; init; } = JobKind.Job;

    /// <summary>Key from <see cref="JobAreas"/>.</summary>
    public string Area { get; init; } = JobAreas.Default;

    /// <summary>Level needed to join (0 = anyone). Only enforced while the Accounts feature is on.</summary>
    public int MinLevel { get; init; }

    public DateTimeOffset? StartsAt { get; init; }

    public int DurationHours { get; init; }

    /// <summary>The linked Discord scheduled event, or 0.</summary>
    public ulong ScheduledEventId { get; init; }

    /// <summary>0 means no limit (events).</summary>
    public bool IsFull => CrewSize > 0 && Crew.Count >= CrewSize;

    public bool IsEvent => Kind == JobKind.Event;

    public string Noun => IsEvent ? "event" : "job";
}

/// <summary>What someone filled in to post a job or event.</summary>
public sealed record JobDraft(
    JobKind Kind, string Title, string? Description, long Reward, int CrewSize, string Area, int MinLevel,
    DateTimeOffset? StartsAt = null, int DurationHours = 0);

/// <summary>A saved job to post again with one click.</summary>
public sealed record JobTemplate(long Id, string Name, JobKind Kind, string Title, string? Description, long Reward, int CrewSize,
    string Area, int MinLevel, int DurationHours);

/// <summary>Kinds of work. Each can have its own channel.</summary>
public static class JobAreas
{
    public const string Default = "general";

    public static readonly IReadOnlyList<(string Key, string Name, string Emoji)> All =
    [
        ("general", "General", "📋"),
        ("hauling", "Hauling", "📦"),
        ("mining", "Mining", "⛏️"),
        ("salvage", "Salvage", "♻️"),
        ("combat", "Combat", "⚔️"),
        ("exploration", "Exploration", "🔭"),
    ];

    public static string Normalize(string? key) => All.Any(a => a.Key == key) ? key! : Default;

    public static string Name(string key) => All.FirstOrDefault(a => a.Key == key) is { Name: not null } a ? $"{a.Emoji} {a.Name}" : "📋 General";
}

public enum JobOutcome
{
    Ok,
    NotFound,
    WrongStatus,
    Full,
    AlreadyInCrew,
    NotInCrew,
    NotAllowed,
    NoCrew,
    PaymentFailed,
    LevelTooLow,
}

public sealed record JobActionResult(JobOutcome Outcome, Job? Job = null, string? Message = null)
{
    public bool Succeeded => Outcome == JobOutcome.Ok;
}

public sealed record CrewPayout(ulong UserId, long Amount);

/// <summary>JSON shape for the API and the event bus. Ids are strings so JavaScript doesn't round them.</summary>
public sealed record JobDto(
    string Id, string Title, string? Description, long Reward, int CrewSize, string PostedBy,
    string Status, DateTimeOffset CreatedAt, IReadOnlyList<string> Crew)
{
    public string Kind { get; init; } = "job";

    public string Area { get; init; } = JobAreas.Default;

    public int MinLevel { get; init; }

    public DateTimeOffset? StartsAt { get; init; }

    public static JobDto From(Job job) => new(
        job.Id.ToString(), job.Title, job.Description, job.Reward, job.CrewSize, job.PostedBy.ToString(),
        job.Status.ToString().ToLowerInvariant(), job.CreatedAt, job.Crew.Select(c => c.ToString()).ToList())
    {
        Kind = job.Kind.ToString().ToLowerInvariant(),
        Area = job.Area,
        MinLevel = job.MinLevel,
        StartsAt = job.StartsAt,
    };
}

/// <summary>Payload of every <c>job.*</c> event.</summary>
public sealed record JobEventData(JobDto Job, string? UserId = null, IReadOnlyList<CrewPayoutDto>? Payouts = null);

public sealed record CrewPayoutDto(string UserId, long Amount);
