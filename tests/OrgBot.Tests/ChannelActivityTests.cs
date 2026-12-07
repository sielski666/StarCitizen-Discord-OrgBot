using OrgBot.Modules.Overlay;

namespace OrgBot.Tests;

public class ChannelActivityTests
{
    [Fact]
    public void The_latest_message_time_wins_and_the_join_link_opens_discord()
    {
        var activity = new ChannelActivity();
        var now = DateTimeOffset.UtcNow;
        activity.Note(5, now);
        activity.Note(5, now.AddMinutes(-3)); // a late, older message doesn't move it back
        activity.Note(5, now.AddMinutes(1));
        Assert.Equal(now.AddMinutes(1), activity.Known(5));
        Assert.Null(activity.Known(6));
        Assert.Equal("discord://-/channels/1/2", OverlayModule.JoinUrl(1, 2));
    }
}
