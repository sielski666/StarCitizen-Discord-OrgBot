using Discord;
using OrgBot.Abstractions.Ui;
using OrgBot.Core.Ui;
using OrgBot.Modules.Jobs;
using OrgBot.Modules.Treasury;

namespace OrgBot.Tests;

/// <summary>Checks the button screens show the right buttons to the right people.</summary>
public class UiTests
{
    private static List<string> ButtonIds(MessageComponent components) =>
        components.Components.SelectMany(row => ((ActionRowComponent)row).Components)
            .Select(c => c switch { ButtonComponent b => b.CustomId, SelectMenuComponent s => s.CustomId, _ => "" })
            .ToList();

    private static ButtonComponent Button(MessageComponent components, string id) =>
        components.Components.SelectMany(row => ((ActionRowComponent)row).Components).OfType<ButtonComponent>().Single(b => b.CustomId == id);

    private static Job SampleJob(JobStatus status, int crewSize = 2, params ulong[] crew) =>
        new(12, "Cargo haul", "Meet at Area18", 90_000, crewSize, 1, status, DateTimeOffset.UtcNow, crew);

    [Theory]
    [InlineData("250000", 250_000)]
    [InlineData("250,000", 250_000)]
    [InlineData("250k", 250_000)]
    [InlineData("1.5m", 1_500_000)]
    [InlineData(" 2B ", 2_000_000_000)]
    [InlineData("1,000 aUEC", 1_000)]
    public void Amounts_are_read_the_way_people_type_them(string text, long expected)
    {
        Assert.True(AmountParser.TryParse(text, out var amount));
        Assert.Equal(expected, amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("lots")]
    [InlineData("1.2345k")]
    [InlineData("99999999999b")]
    public void Nonsense_amounts_are_rejected(string text) => Assert.False(AmountParser.TryParse(text, out _));

    [Fact]
    public void Custom_ids_name_their_add_on()
    {
        Assert.Equal("jobs:join:12", CustomIds.For("jobs", "join", 12));
        Assert.Equal("jobs", CustomIds.OwnerOf("jobs:join:12"));
        Assert.Equal("core", CustomIds.OwnerOf("core:admin"));
        Assert.Null(CustomIds.OwnerOf("no-owner"));
        Assert.Throws<ArgumentException>(() => CustomIds.For("jobs", new string('x', 120)));
    }

    [Fact]
    public void Org_menu_has_a_button_per_feature_plus_admin()
    {
        var page = MenuBuilder.OrgMenu([new("jobs", "Jobs"), new("treasury", "Treasury")]);
        Assert.Equal(["core:open:jobs", "core:open:treasury", "core:admin"], ButtonIds(page.Components));

        Assert.Equal(["core:admin"], ButtonIds(MenuBuilder.OrgMenu([]).Components));
    }

    [Fact]
    public void Admin_panel_offers_the_opposite_switch_and_settings_only_when_on()
    {
        var page = MenuBuilder.AdminPanel([
            new("jobs", "Jobs", "", Active: true, HasSettings: true, []),
            new("treasury", "Treasury", "", Active: false, HasSettings: true, []),
        ]);

        Assert.Equal("Turn off Jobs", Button(page.Components, "core:toggle:jobs").Label);
        Assert.Equal("Turn on Treasury", Button(page.Components, "core:toggle:treasury").Label);
        Assert.False(Button(page.Components, "core:settings:jobs").IsDisabled);
        Assert.True(Button(page.Components, "core:settings:treasury").IsDisabled);
    }

    [Fact]
    public void Job_card_buttons_follow_the_job_through_its_life()
    {
        var open = JobViews.Card(SampleJob(JobStatus.Open, 2, 5));
        Assert.Equal(["jobs:join:12", "jobs:leave:12", "jobs:complete:12", "jobs:cancel:12"], ButtonIds(open.Components));
        Assert.False(Button(open.Components, "jobs:join:12").IsDisabled);

        var full = JobViews.Card(SampleJob(JobStatus.Open, 1, 5));
        Assert.True(Button(full.Components, "jobs:join:12").IsDisabled);

        Assert.Equal(["jobs:approve:12", "jobs:cancel:12"], ButtonIds(JobViews.Card(SampleJob(JobStatus.Completed, 1, 5)).Components));
        Assert.Empty(ButtonIds(JobViews.Card(SampleJob(JobStatus.Paid, 1, 5)).Components));
        Assert.Empty(ButtonIds(JobViews.Card(SampleJob(JobStatus.Cancelled)).Components));
    }

    [Fact]
    public void Payout_confirmation_blocks_when_the_treasury_is_short()
    {
        var job = SampleJob(JobStatus.Completed, 2, 5, 6);
        var payouts = JobsService.SplitReward(job.Reward, job.Crew);

        Assert.False(Button(JobViews.ConfirmPayout(job, payouts, 100_000).Components, "jobs:approve-yes:12").IsDisabled);
        Assert.True(Button(JobViews.ConfirmPayout(job, payouts, 50_000).Components, "jobs:approve-yes:12").IsDisabled);
        Assert.Equal("Yes, mark as paid", Button(JobViews.ConfirmPayout(job, payouts, null).Components, "jobs:approve-yes:12").Label);
    }

    [Fact]
    public void Jobs_home_shows_payout_approvals_only_to_approvers()
    {
        Assert.DoesNotContain("jobs:list:payout", ButtonIds(JobViews.Home(3, 2, 1, canApprove: false).Components));
        Assert.Contains("jobs:list:payout", ButtonIds(JobViews.Home(3, 2, 1, canApprove: true).Components));
        Assert.Equal(["jobs:post", "jobs:list:open", "jobs:list:mine"], ButtonIds(JobViews.Home(0, 0, 0, false).Components));
    }

    [Fact]
    public void Treasury_money_buttons_are_only_shown_to_finance()
    {
        var status = new TreasuryStatus(1_000, null, null);
        Assert.Equal(["treasury:earnings"], ButtonIds(TreasuryViews.Home(status, isFinance: false).Components));
        Assert.Equal(["treasury:earnings", "treasury:form:deposit", "treasury:form:withdraw", "treasury:form:set", "treasury:history"],
            ButtonIds(TreasuryViews.Home(status, isFinance: true).Components));
    }

    [Theory]
    [InlineData(true, new ulong[0], 0UL, true)]
    [InlineData(false, new ulong[] { 4 }, 4UL, true)]
    [InlineData(false, new ulong[] { 4 }, 0UL, false)]
    public void Job_admins_are_server_managers_or_the_job_admin_role(bool manageServer, ulong[] roles, ulong adminRole, bool expected)
    {
        Assert.Equal(expected, JobsAccess.IsJobAdmin(manageServer, roles, adminRole));
    }
}
