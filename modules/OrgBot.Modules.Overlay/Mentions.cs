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
}
