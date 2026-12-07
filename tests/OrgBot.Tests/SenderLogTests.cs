using OrgBot.Modules.Overlay;

namespace OrgBot.Tests;

public class SenderLogTests
{
    [Fact]
    public void Overlay_messages_are_credited_to_the_member_who_sent_them()
    {
        var log = new SenderLog();
        log.Expect(1, "o7", 42);
        Assert.Equal(42ul, log.SenderOf(900, 1, "o7"));   // the live event beat the send's reply
        log.Sent(1, "o7", 900, 42);
        Assert.Equal(42ul, log.SenderOf(900, 1, "anything")); // known by id from then on
        Assert.Null(log.SenderOf(901, 1, "o7"));
        Assert.Null(log.SenderOf(902, 2, "hi"));
    }

    [Fact]
    public void Only_the_newest_are_remembered()
    {
        var log = new SenderLog();
        for (ulong i = 0; i < SenderLog.Kept + 10; i++)
        {
            log.Sent(1, "x" + i, i, 7);
        }

        Assert.Null(log.SenderOf(0, 1, "x0"));
        Assert.Equal(7ul, log.SenderOf(SenderLog.Kept + 9, 1, ""));
    }
}
