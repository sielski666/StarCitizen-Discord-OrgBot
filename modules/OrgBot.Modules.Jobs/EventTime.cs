using System.Globalization;
using System.Text.RegularExpressions;

namespace OrgBot.Modules.Jobs;

/// <summary>
/// Reads the start time people type into the event form. Everything is UTC (the confirmation shows it in each
/// reader's own time zone). Understands "in 2h", "in 30 minutes", "today 20:00", "tomorrow 20:00", "sat 20:00",
/// "20:00", "2026-12-06 20:00", "8pm", and Discord timestamps such as &lt;t:1765051200:F&gt;.
/// </summary>
public static partial class EventTime
{
    public const string Examples = "`in 2h`, `tomorrow 20:00`, `sat 19:30`, `2026-12-24 18:00` (UTC)";

    public static bool TryParse(string? text, DateTimeOffset now, out DateTimeOffset result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim().ToLowerInvariant().Replace("utc", "").Replace(" at ", " ").Trim();
        now = now.ToUniversalTime();

        if (Discord().Match(s) is { Success: true } d)
        {
            result = DateTimeOffset.FromUnixTimeSeconds(long.Parse(d.Groups[1].Value, CultureInfo.InvariantCulture));
            return Valid(result, now);
        }

        if (Relative().Match(s) is { Success: true } r)
        {
            var amount = double.Parse(r.Groups[1].Value, CultureInfo.InvariantCulture);
            var span = r.Groups[2].Value[0] switch
            {
                'm' => TimeSpan.FromMinutes(amount),
                'h' => TimeSpan.FromHours(amount),
                'd' => TimeSpan.FromDays(amount),
                _ => TimeSpan.FromDays(amount * 7),
            };
            result = now + span;
            return Valid(result, now);
        }

        if (Iso().Match(s) is { Success: true } iso && TryTime(iso.Groups[4].Value, out var isoTime))
        {
            try
            {
                result = new DateTimeOffset(int.Parse(iso.Groups[1].Value), int.Parse(iso.Groups[2].Value), int.Parse(iso.Groups[3].Value),
                    0, 0, 0, TimeSpan.Zero) + isoTime;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }

            return Valid(result, now);
        }

        if (DayAndTime().Match(s) is { Success: true } dt && TryTime(dt.Groups[2].Value, out var time))
        {
            var day = dt.Groups[1].Value;
            var date = now.Date;
            if (day is "tomorrow" or "tmrw")
            {
                date = date.AddDays(1);
            }
            else if (day is not ("" or "today" or "tonight"))
            {
                if (Weekday(day) is not { } weekday)
                {
                    return false;
                }

                var ahead = ((int)weekday - (int)date.DayOfWeek + 7) % 7;
                date = date.AddDays(ahead);
                if (ahead == 0 && new DateTimeOffset(date, TimeSpan.Zero) + time <= now)
                {
                    date = date.AddDays(7); // "sat 20:00" said on Saturday at 21:00 means next week
                }
            }

            result = new DateTimeOffset(date, TimeSpan.Zero) + time;
            if (day == "" && result <= now)
            {
                result = result.AddDays(1); // a bare "20:00" that has passed means tomorrow
            }

            return Valid(result, now);
        }

        return false;
    }

    private static bool Valid(DateTimeOffset when, DateTimeOffset now) => when > now && when < now.AddDays(366);

    private static bool TryTime(string text, out TimeSpan time)
    {
        time = default;
        var m = Clock().Match(text.Trim());
        if (!m.Success)
        {
            return false;
        }

        var hour = int.Parse(m.Groups[1].Value);
        var minute = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        var ampm = m.Groups[3].Value;
        if (ampm.Length > 0)
        {
            if (hour is < 1 or > 12)
            {
                return false;
            }

            hour = hour % 12 + (ampm == "pm" ? 12 : 0);
        }

        if (hour > 23 || minute > 59 || (!m.Groups[2].Success && ampm.Length == 0))
        {
            return false; // a bare "20" is too ambiguous
        }

        time = new TimeSpan(hour, minute, 0);
        return true;
    }

    private static DayOfWeek? Weekday(string text) => text.Length < 3
        ? null
        : Enum.GetValues<DayOfWeek>().Cast<DayOfWeek?>().FirstOrDefault(d => d!.Value.ToString().ToLowerInvariant().StartsWith(text));

    [GeneratedRegex(@"^(?:<t:)?(\d{9,11})(?::[a-z])?>?$", RegexOptions.IgnoreCase)]
    private static partial Regex Discord();

    [GeneratedRegex(@"^in\s+(\d+(?:\.\d+)?)\s*(m|min|mins|minute|minutes|h|hr|hrs|hour|hours|d|day|days|w|week|weeks)$")]
    private static partial Regex Relative();

    [GeneratedRegex(@"^(\d{4})-(\d{1,2})-(\d{1,2})[ t]+(.+)$")]
    private static partial Regex Iso();

    [GeneratedRegex(@"^([a-z]*)\s*(\d{1,2}(?::\d{2})?\s*(?:am|pm)?)$")]
    private static partial Regex DayAndTime();

    [GeneratedRegex(@"^(\d{1,2})(?::(\d{2}))?\s*(am|pm)?$")]
    private static partial Regex Clock();
}
