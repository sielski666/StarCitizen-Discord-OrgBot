namespace OrgBot.Modules.Jobs;

/// <summary>Open → Completed (work done, waiting for Finance) → Paid. Open or Completed jobs can be Cancelled.</summary>
public enum JobStatus
{
    Open,
    Completed,
    Paid,
    Cancelled,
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
    public bool IsFull => Crew.Count >= CrewSize;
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
    public static JobDto From(Job job) => new(
        job.Id.ToString(), job.Title, job.Description, job.Reward, job.CrewSize, job.PostedBy.ToString(),
        job.Status.ToString().ToLowerInvariant(), job.CreatedAt, job.Crew.Select(c => c.ToString()).ToList());
}

/// <summary>Payload of every <c>job.*</c> event.</summary>
public sealed record JobEventData(JobDto Job, string? UserId = null, IReadOnlyList<CrewPayoutDto>? Payouts = null);

public sealed record CrewPayoutDto(string UserId, long Amount);
