using System.Globalization;

namespace OrgBot.Abstractions.Ui;

/// <summary>
/// Reads aUEC amounts the way people type them in a form: <c>250000</c>, <c>250,000</c>, <c>250k</c>, <c>1.5m</c>, <c>2b</c>.
/// </summary>
public static class AmountParser
{
    public static bool TryParse(string? text, out long amount)
    {
        amount = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var cleaned = text.Trim().ToLowerInvariant()
            .Replace(",", "").Replace("_", "").Replace(" ", "").Replace("auec", "");
        var multiplier = 1m;
        if (cleaned.Length > 0 && cleaned[^1] is 'k' or 'm' or 'b')
        {
            multiplier = cleaned[^1] switch { 'k' => 1_000m, 'm' => 1_000_000m, _ => 1_000_000_000m };
            cleaned = cleaned[..^1];
        }

        if (!decimal.TryParse(cleaned, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        var total = value * multiplier;
        if (total != decimal.Truncate(total) || total > long.MaxValue || total < long.MinValue)
        {
            return false;
        }

        amount = (long)total;
        return true;
    }
}
