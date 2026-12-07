using System.Text.RegularExpressions;

namespace OrgBot.Modules.Overlay;

/// <summary>Turns "@Name" typed in the overlay into a real Discord mention, so the person gets pinged in Discord.</summary>
public static partial class Mentions
{
    [GeneratedRegex(@"(?<![<\w@])@([\p{L}\p{N}_.\-]{2,32})")]
    private static partial Regex AtName();

    /// <summary>
    /// Replaces each <c>@Name</c> (display name or username, any case) with <c>&lt;@id&gt;</c>. Names that fit more than
    /// one member, and anything that isn't a member, are left as they are.
    /// </summary>
    public static string Link(string content, IEnumerable<(ulong Id, string DisplayName, string Username)> members)
    {
        if (!content.Contains('@'))
        {
            return content;
        }

        var byName = new Dictionary<string, ulong?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, display, user) in members)
        {
            foreach (var name in new[] { display, user }.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                byName[name] = byName.TryGetValue(name, out var other) && other != id ? null : id; // null: ambiguous
            }
        }

        return AtName().Replace(content, m =>
        {
            var name = m.Groups[1].Value.TrimEnd('.', '-'); // "@Rook." ends a sentence
            var rest = m.Groups[1].Value[name.Length..];
            return name.ToLowerInvariant() is "everyone" or "here" || !byName.TryGetValue(name, out var id) || id is not { } found
                ? m.Value
                : $"<@{found}>{rest}";
        });
    }

    /// <summary>
    /// Who to suggest after "@" in the overlay: names that start with what was typed come first, then names that contain
    /// it, each shortest-first. An empty query lists everyone (alphabetically).
    /// </summary>
    public static IReadOnlyList<T> Suggest<T>(IEnumerable<T> members, string? query, Func<T, string> display, Func<T, string> username, int limit = 8)
    {
        var q = (query ?? "").Trim().TrimStart('@');
        int Rank(T m)
        {
            if (q.Length == 0) return 0;
            var d = display(m);
            var u = username(m);
            if (d.StartsWith(q, StringComparison.OrdinalIgnoreCase) || u.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 0;
            if (d.Split(' ', '_', '.', '-').Any(w => w.StartsWith(q, StringComparison.OrdinalIgnoreCase))) return 1;
            return d.Contains(q, StringComparison.OrdinalIgnoreCase) || u.Contains(q, StringComparison.OrdinalIgnoreCase) ? 2 : -1;
        }

        return members
            .Select(m => (Member: m, Rank: Rank(m)))
            .Where(x => x.Rank >= 0)
            .OrderBy(x => x.Rank).ThenBy(x => q.Length == 0 ? 0 : display(x.Member).Length)
            .ThenBy(x => display(x.Member), StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Select(x => x.Member)
            .ToList();
    }
}
