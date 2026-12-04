namespace OrgBot.Modules.Jobs;

public enum JobStatus
{
    Open,
    Closed,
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
    IReadOnlyList<ulong> Crew)
{
    public bool IsFull => Crew.Count >= CrewSize;
}

public enum JobOutcome
{
    Ok,
    NotFound,
    NotOpen,
    Full,
    AlreadyInCrew,
    NotInCrew,
    NotAllowed,
}

public sealed record JobActionResult(JobOutcome Outcome, Job? Job = null, string? Message = null)
{
    public bool Succeeded => Outcome == JobOutcome.Ok;
}

/// <summary>JSON shape for the API and the event bus. Ids are strings so JavaScript doesn't round them.</summary>
public sealed record JobDto(
    string Id, string Title, string? Description, long Reward, int CrewSize, string PostedBy,
    string Status, DateTimeOffset CreatedAt, IReadOnlyList<string> Crew)
{
    public static JobDto From(Job job) => new(
        job.Id.ToString(), job.Title, job.Description, job.Reward, job.CrewSize, job.PostedBy.ToString(),
        job.Status.ToString().ToLowerInvariant(), job.CreatedAt, job.Crew.Select(c => c.ToString()).ToList());
}
