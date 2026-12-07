namespace OrgBot.Abstractions.Events;

/// <summary>
/// Something that happened in the org, published by one module for any other module to react to
/// (the overlay forwards these to connected clients, a logging module could audit them, and so on).
/// </summary>
/// <param name="Source">Id of the publishing module, for example <c>jobs</c>.</param>
/// <param name="Type">Dotted event name, for example <c>job.posted</c>.</param>
/// <param name="Data">JSON-serialisable payload. Keep it to plain data (records, primitives).</param>
public sealed record OrgEvent(string Source, string Type, object? Data)
{
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// When set, only these Discord users should be shown the event (for example a DM-style notice).
    /// Null means everyone in the org may see it.
    /// </summary>
    public IReadOnlyCollection<ulong>? Audience { get; init; }
}
