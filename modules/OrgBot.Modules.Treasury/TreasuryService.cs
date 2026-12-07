using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Treasury;

/// <summary>Treasury rules, shared by the slash commands and the web API. Publishes <c>treasury.updated</c>.</summary>
public sealed class TreasuryService(
    TreasuryRepository repository, IOrgGuild guild, IOrgEventBus events, IOptionsMonitor<TreasuryOptions> options, TimeProvider time)
{
    public const string Source = "treasury";
    public const int MaxNoteLength = 200;

    public Task<TreasuryStatus> GetStatusAsync(CancellationToken ct = default) => repository.GetStatusAsync(guild.GuildId, ct);

    public Task<IReadOnlyList<TreasuryEntry>> GetHistoryAsync(int limit = 10, CancellationToken ct = default) =>
        repository.GetHistoryAsync(guild.GuildId, Math.Clamp(limit, 1, 50), ct);

    /// <summary>Overwrite the balance (for example after counting the org's actual aUEC).</summary>
    public Task<TreasuryResult> SetAsync(long amount, ulong actor, string? note = null, CancellationToken ct = default) =>
        amount < 0
            ? Task.FromResult(Fail(TreasuryOutcome.InvalidAmount, "The treasury can't be set below zero."))
            : ApplyAsync(TreasuryEntryKind.Set, _ => amount, actor, note, ct);

    public Task<TreasuryResult> DepositAsync(long amount, ulong actor, string? note = null, CancellationToken ct = default) =>
        amount <= 0
            ? Task.FromResult(Fail(TreasuryOutcome.InvalidAmount, "Deposit must be more than zero."))
            : ApplyAsync(TreasuryEntryKind.Deposit, current => checked(current + amount), actor, note, ct);

    public Task<TreasuryResult> WithdrawAsync(long amount, ulong actor, string? note = null, CancellationToken ct = default) =>
        amount <= 0
            ? Task.FromResult(Fail(TreasuryOutcome.InvalidAmount, "Withdrawal must be more than zero."))
            : ApplyAsync(TreasuryEntryKind.Withdraw,
                current => current - amount >= 0 || options.CurrentValue.AllowNegative ? current - amount : null,
                actor, note, ct, insufficientMessage: true);

    public Task<TreasuryReconcile> ReconcileAsync(CancellationToken ct = default) => repository.ReconcileAsync(guild.GuildId, ct);

    public Task<MemberEarnings> GetEarningsAsync(ulong userId, CancellationToken ct = default) =>
        repository.GetEarningsAsync(guild.GuildId, userId, 10, ct);

    /// <summary>Pays several members at once, or nobody if the treasury can't cover it.</summary>
    public async Task<TreasuryResult> PayOutAsync(string source, string reference, string description,
        IReadOnlyList<(ulong UserId, long Amount)> payouts, ulong approvedBy, CancellationToken ct = default)
    {
        if (payouts.Count == 0 || payouts.Any(p => p.Amount < 0) || payouts.Sum(p => p.Amount) <= 0)
        {
            return Fail(TreasuryOutcome.InvalidAmount, "Nothing to pay.");
        }

        var entry = await repository.PayOutAsync(guild.GuildId, payouts, source, reference, description, approvedBy,
            options.CurrentValue.AllowNegative, time.GetUtcNow(), ct);
        if (entry is null)
        {
            var balance = (await GetStatusAsync(ct)).Balance;
            return Fail(TreasuryOutcome.InsufficientFunds,
                $"The treasury has {balance:N0} aUEC, but this payout needs {payouts.Sum(p => p.Amount):N0} aUEC. Ask Finance to deposit more first.");
        }

        await events.PublishAsync(new OrgEvent(Source, "treasury.updated", TreasuryEntryDto.From(entry)), ct);
        await events.PublishAsync(new OrgEvent(Source, "treasury.payout", new
        {
            source,
            reference,
            description,
            payouts = payouts.Select(p => new { userId = p.UserId.ToString(), amount = p.Amount }).ToList(),
        })
        { Audience = payouts.Select(p => p.UserId).ToList() }, ct);
        return new TreasuryResult(TreasuryOutcome.Ok, entry, $"Paid {-entry.Delta:N0} aUEC. Treasury is now {entry.BalanceAfter:N0} aUEC.");
    }

    private async Task<TreasuryResult> ApplyAsync(TreasuryEntryKind kind, Func<long, long?> compute, ulong actor, string? note,
        CancellationToken ct, bool insufficientMessage = false)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > MaxNoteLength })
        {
            return Fail(TreasuryOutcome.InvalidAmount, $"Notes are limited to {MaxNoteLength} characters.");
        }

        var entry = await repository.ApplyAsync(guild.GuildId, kind, compute, actor, note, time.GetUtcNow(), ct);
        if (entry is null)
        {
            var status = await GetStatusAsync(ct);
            return Fail(TreasuryOutcome.InsufficientFunds,
                insufficientMessage ? $"Not enough in the treasury ({status.Balance:N0} aUEC)." : "Change rejected.");
        }

        await events.PublishAsync(new OrgEvent(Source, "treasury.updated", TreasuryEntryDto.From(entry)), ct);
        return new TreasuryResult(TreasuryOutcome.Ok, entry, $"Treasury is now {entry.BalanceAfter:N0} aUEC.");
    }

    private static TreasuryResult Fail(TreasuryOutcome outcome, string message) => new(outcome, null, message);
}
