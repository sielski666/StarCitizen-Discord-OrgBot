using Discord;

namespace OrgBot.Abstractions.Ui;

/// <summary>
/// An add-on's page in the bot's button menu. The core's Org Menu shows one button per switched-on add-on that
/// registers this; clicking it opens <see cref="BuildAsync"/> as a private (ephemeral) page for that member.
/// </summary>
/// <remarks>
/// Register with <c>services.AddSingleton&lt;IAddonMenu, MyMenu&gt;()</c>. Every button, dropdown and form on the page
/// must use a custom id from <see cref="CustomIds.For"/> so the core can block it while the add-on is switched off.
/// </remarks>
public interface IAddonMenu
{
    /// <summary>The add-on's id (same as <c>ModuleInfo.Id</c>).</summary>
    string AddonId { get; }

    /// <summary>Button text in the Org Menu, for example "Jobs".</summary>
    string Label { get; }

    /// <summary>Lower comes first in the Org Menu.</summary>
    int Order => 100;

    /// <summary>The member's page. Only include buttons this member is allowed to use.</summary>
    Task<MenuPage> BuildAsync(IGuildUser member, CancellationToken cancellationToken);

    /// <summary>Optional settings page, opened from the admin panel. Null if the add-on has no settings.</summary>
    Task<MenuPage?> BuildSettingsAsync(IGuildUser admin, CancellationToken cancellationToken) => Task.FromResult<MenuPage?>(null);
}

/// <summary>One screen of the button UI: an embed plus its buttons/dropdowns.</summary>
public sealed record MenuPage(Embed Embed, MessageComponent Components);
