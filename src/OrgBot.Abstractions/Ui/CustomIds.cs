namespace OrgBot.Abstractions.Ui;

/// <summary>
/// Button/dropdown/form ids are <c>addon:action[:arg...]</c>. The leading add-on id lets the core switch the
/// controls off with their add-on, and keeps add-ons from clashing with each other.
/// </summary>
public static class CustomIds
{
    public const char Separator = ':';

    /// <summary>Builds an id such as <c>jobs:join:42</c>. Discord allows 100 characters.</summary>
    public static string For(string addonId, string action, params object[] args)
    {
        var id = string.Join(Separator, new object[] { addonId, action }.Concat(args));
        return id.Length <= 100 ? id : throw new ArgumentException($"Custom id '{id}' is over Discord's 100 character limit.");
    }

    /// <summary>The add-on that owns a custom id (the part before the first ':'), or null.</summary>
    public static string? OwnerOf(string customId)
    {
        var index = customId.IndexOf(Separator);
        return index > 0 ? customId[..index] : null;
    }
}
