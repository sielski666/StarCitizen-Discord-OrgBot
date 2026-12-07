using Microsoft.Extensions.Logging.Abstractions;
using OrgBot.Abstractions.Events;
using OrgBot.Core.Events;
using OrgBot.Modules.Overlay;

namespace OrgBot.Tests;

public class EventBusAndOverlayTests
{
    [Fact]
    public async Task Event_bus_filters_by_prefix_isolates_failures_and_unsubscribes()
    {
        var bus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
        var all = new List<string>();
        var jobsOnly = new List<string>();
        bus.Subscribe((_, _) => throw new InvalidOperationException("broken subscriber"));
        var allSub = bus.Subscribe((e, _) => { all.Add(e.Type); return Task.CompletedTask; });
        bus.Subscribe((e, _) => { jobsOnly.Add(e.Type); return Task.CompletedTask; }, "job.");

        await bus.PublishAsync(new OrgEvent("jobs", "job.posted", null));
        await bus.PublishAsync(new OrgEvent("events", "event.started", null));
        allSub.Dispose();
        await bus.PublishAsync(new OrgEvent("jobs", "job.closed", null));

        Assert.Equal(["job.posted", "event.started"], all);
        Assert.Equal(["job.posted", "job.closed"], jobsOnly);
    }

    [Theory]
    [InlineData("Vex", "Vex")]
    [InlineData("", "Org member")]
    [InlineData("Discord Dave", "D​iscord Dave")]
    [InlineData("clyde", "c​lyde")]
    public void Webhook_usernames_avoid_names_discord_rejects(string input, string expected)
    {
        Assert.Equal(expected, OverlayWebhooks.SafeUsername(input));
    }

    [Fact]
    public void Webhook_usernames_are_capped_at_80_characters()
    {
        Assert.Equal(80, OverlayWebhooks.SafeUsername(new string('x', 200)).Length);
    }
}
