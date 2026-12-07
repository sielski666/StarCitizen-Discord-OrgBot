using OrgBot.Modules.Overlay;

namespace OrgBot.Tests;

public class MentionsTests
{
    private static readonly (ulong, string, string)[] Members =
        [(1, "Sielski", "sielski666"), (2, "Rook", "rook_sc"), (3, "Kaine", "kaine"), (4, "kaine", "other")];

    [Theory]
    [InlineData("@Sielski you on?", "<@1> you on?")]
    [InlineData("hey @rook_sc and @rook.", "hey <@2> and <@2>.")]
    [InlineData("@sielski666", "<@1>")]
    [InlineData("@Kaine?", "@Kaine?")]            // two members answer to that name: left alone
    [InlineData("@Nobody here", "@Nobody here")]
    [InlineData("@everyone form up", "@everyone form up")]
    [InlineData("mail me@sielski.com", "mail me@sielski.com")]
    [InlineData("<@1> already", "<@1> already")]
    public void Typed_names_become_real_mentions(string typed, string sent) => Assert.Equal(sent, Mentions.Link(typed, Members));

    [Theory]
    [InlineData("si", "Sielski")]
    [InlineData("@ro", "Rook")]
    [InlineData("666", "Sielski")]      // matches the username too
    [InlineData("", "Kaine,kaine,Rook,Sielski")]
    [InlineData("zz", "")]
    public void Suggestions_put_prefix_matches_first(string typed, string expected) =>
        Assert.Equal(expected, string.Join(",", Mentions.Suggest(Members, typed, m => m.Item2, m => m.Item3).Select(m => m.Item2)));
}
