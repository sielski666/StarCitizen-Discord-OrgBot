using Discord;
using Discord.Interactions;

namespace OrgBot.Modules.Treasury;

[Group("treasury", "The org's aUEC treasury")]
public sealed class TreasuryCommands(TreasuryService treasury) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("status", "Show the treasury balance.")]
    public async Task StatusAsync()
    {
        var status = await treasury.GetStatusAsync();
        await RespondAsync(embed: TreasuryEmbeds.Status(status), ephemeral: true);
    }

    [SlashCommand("set", "(Finance) Set the treasury to an exact amount.")]
    [RequireFinance]
    public Task SetAsync(
        [Summary(description: "New balance in aUEC"), MinValue(0)] long amount,
        [Summary(description: "Why (shown in history)"), MaxLength(TreasuryService.MaxNoteLength)] string? note = null) =>
        ReplyAsync(treasury.SetAsync(amount, Context.User.Id, note));

    [SlashCommand("deposit", "(Finance) Add aUEC to the treasury.")]
    [RequireFinance]
    public Task DepositAsync(
        [Summary(description: "Amount in aUEC"), MinValue(1)] long amount,
        [Summary(description: "Where it came from"), MaxLength(TreasuryService.MaxNoteLength)] string? note = null) =>
        ReplyAsync(treasury.DepositAsync(amount, Context.User.Id, note));

    [SlashCommand("withdraw", "(Finance) Take aUEC out of the treasury.")]
    [RequireFinance]
    public Task WithdrawAsync(
        [Summary(description: "Amount in aUEC"), MinValue(1)] long amount,
        [Summary(description: "What it was for"), MaxLength(TreasuryService.MaxNoteLength)] string? note = null) =>
        ReplyAsync(treasury.WithdrawAsync(amount, Context.User.Id, note));

    [SlashCommand("history", "(Finance) Recent treasury changes.")]
    [RequireFinance]
    public async Task HistoryAsync([Summary(description: "How many (max 25)"), MinValue(1), MaxValue(25)] int count = 10)
    {
        var entries = await treasury.GetHistoryAsync(count);
        await RespondAsync(entries.Count == 0 ? "No treasury changes yet." : string.Join('\n', entries.Select(TreasuryEmbeds.Line)),
            ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    private async Task ReplyAsync(Task<TreasuryResult> change)
    {
        var result = await change;
        await RespondAsync(result.Message, ephemeral: true);
    }
}

internal static class TreasuryEmbeds
{
    public static Embed Status(TreasuryStatus status) => new EmbedBuilder()
        .WithTitle("Treasury")
        .WithDescription($"**{status.Balance:N0} aUEC**")
        .AddField("Last updated by", status.UpdatedBy is { } by ? $"<@{by}>" : "—", inline: true)
        .AddField("Last updated", status.UpdatedAt is { } at ? TimestampTag.FromDateTimeOffset(at).ToString() : "—", inline: true)
        .WithFooter("Kept by hand: Star Citizen has no API for org funds.")
        .WithColor(new Color(0x20, 0x29, 0x4A))
        .Build();

    public static Embed Change(TreasuryEntryDto entry) => new EmbedBuilder()
        .WithTitle(entry.Kind switch { "deposit" => "Treasury deposit", "withdraw" => "Treasury withdrawal", _ => "Treasury set" })
        .WithDescription($"Balance is now **{entry.BalanceAfter:N0} aUEC** ({Signed(entry.Delta)})")
        .AddField("By", $"<@{entry.Actor}>", inline: true)
        .AddField("Note", string.IsNullOrEmpty(entry.Note) ? "—" : entry.Note, inline: true)
        .WithColor(entry.Delta >= 0 ? new Color(0x4A, 0xDE, 0x80) : new Color(0xF2, 0xA9, 0x3B))
        .Build();

    public static string Line(TreasuryEntry e) =>
        $"`#{e.Id}` {TimestampTag.FromDateTimeOffset(e.CreatedAt, TimestampTagStyles.ShortDate)} · {e.Kind.ToString().ToLowerInvariant()} " +
        $"{Signed(e.Delta)} → **{e.BalanceAfter:N0}** · <@{e.Actor}>{(e.Note is null ? "" : $" · {e.Note}")}";

    private static string Signed(long delta) => delta >= 0 ? $"+{delta:N0}" : $"{delta:N0}";
}
