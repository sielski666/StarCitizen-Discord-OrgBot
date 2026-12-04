namespace OrgBot.Overlay.Client;

/// <summary>Whether the overlay should be on screen right now.</summary>
public static class OverlayVisibility
{
    /// <param name="hiddenByKey">The member pressed the show/hide key.</param>
    /// <param name="autoHide">The "hide when I'm not in the game" setting.</param>
    /// <param name="gameRunning">Star Citizen is running.</param>
    /// <param name="gameOrOverlayInFront">Star Citizen or the overlay itself is the window in front.</param>
    public static bool ShouldShow(bool hiddenByKey, bool autoHide, bool gameRunning, bool gameOrOverlayInFront) =>
        !hiddenByKey && (!autoHide || !gameRunning || gameOrOverlayInFront);
}
