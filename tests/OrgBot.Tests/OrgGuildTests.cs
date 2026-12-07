using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using OrgBot.Core.Auth;
using OrgBot.Core.Configuration;
using OrgBot.Core.Discord;
using Seat = OrgBot.Core.Discord.OrgGuild.GuildSeat;

namespace OrgBot.Tests;

public class OrgGuildTests
{
    private static readonly DateTimeOffset Then = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Not_in_any_server_yet_means_none() => Assert.Equal(0UL, OrgGuild.Choose(0, []));

    [Fact]
    public void The_server_it_was_invited_to_is_the_orgs() =>
        Assert.Equal(493694093868662794UL, OrgGuild.Choose(0, [new Seat(493694093868662794, Then)]));

    [Fact]
    public void While_moving_the_newest_server_wins()
    {
        Seat test = new(493694093868662794, Then), live = new(513699739653373962, Then.AddDays(30));
        Assert.Equal(live.Id, OrgGuild.Choose(0, [test, live]));
        Assert.Equal(live.Id, OrgGuild.Choose(0, [live, test]));
    }

    [Fact]
    public void A_configured_server_always_wins() =>
        Assert.Equal(7UL, OrgGuild.Choose(7, [new Seat(513699739653373962, Then)]));

    [Fact]
    public void Unknown_join_times_fall_back_to_the_newer_server() =>
        Assert.Equal(20UL, OrgGuild.Choose(0, [new Seat(10, null), new Seat(20, null)]));

    [Fact]
    public void Tokens_remember_the_server_they_were_issued_through()
    {
        var tokens = new MemberTokenService(new EphemeralDataProtectionProvider(), Options.Create(new AuthOptions()), TimeProvider.System);
        Assert.True(tokens.TryValidate(tokens.Issue(1, "Vex", 513699739653373962), out var member));
        Assert.Equal(513699739653373962UL, member!.GuildId);
        Assert.True(tokens.TryValidate(tokens.Issue(1, "Vex"), out var old));
        Assert.Equal(0UL, old!.GuildId);
    }
}
