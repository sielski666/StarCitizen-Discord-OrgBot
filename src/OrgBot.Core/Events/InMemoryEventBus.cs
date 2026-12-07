using OrgBot.Abstractions.Events;

namespace OrgBot.Core.Events;

/// <summary>Delivers events to subscribers in-process, one after another, isolating failures.</summary>
public sealed class InMemoryEventBus(ILogger<InMemoryEventBus> logger) : IOrgEventBus
{
    private readonly Lock _gate = new();
    private Subscription[] _subscriptions = [];

    public async Task PublishAsync(OrgEvent orgEvent, CancellationToken cancellationToken = default)
    {
        foreach (var subscription in Volatile.Read(ref _subscriptions))
        {
            if (subscription.TypePrefix is not null &&
                !orgEvent.Type.StartsWith(subscription.TypePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                await subscription.Handler(orgEvent, cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Subscriber failed handling {Source}/{Type}", orgEvent.Source, orgEvent.Type);
            }
        }
    }

    public IDisposable Subscribe(Func<OrgEvent, CancellationToken, Task> handler, string? typePrefix = null)
    {
        var subscription = new Subscription(this, handler, typePrefix);
        lock (_gate)
        {
            _subscriptions = [.. _subscriptions, subscription];
        }

        return subscription;
    }

    private void Remove(Subscription subscription)
    {
        lock (_gate)
        {
            _subscriptions = _subscriptions.Where(s => s != subscription).ToArray();
        }
    }

    private sealed class Subscription(InMemoryEventBus bus, Func<OrgEvent, CancellationToken, Task> handler, string? typePrefix)
        : IDisposable
    {
        public Func<OrgEvent, CancellationToken, Task> Handler { get; } = handler;

        public string? TypePrefix { get; } = typePrefix;

        public void Dispose() => bus.Remove(this);
    }
}
