namespace OrgBot.Abstractions.Events;

/// <summary>In-process publish/subscribe channel between modules.</summary>
public interface IOrgEventBus
{
    /// <summary>Delivers the event to every matching subscriber. A failing subscriber is logged and skipped.</summary>
    Task PublishAsync(OrgEvent orgEvent, CancellationToken cancellationToken = default);

    /// <summary>Subscribe to events. Dispose the result to unsubscribe.</summary>
    /// <param name="handler">Called for each matching event.</param>
    /// <param name="typePrefix">Only events whose <see cref="OrgEvent.Type"/> starts with this, or null for all.</param>
    IDisposable Subscribe(Func<OrgEvent, CancellationToken, Task> handler, string? typePrefix = null);
}
