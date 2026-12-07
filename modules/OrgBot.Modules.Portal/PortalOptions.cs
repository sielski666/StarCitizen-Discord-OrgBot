namespace OrgBot.Modules.Portal;

/// <summary>
/// <c>Modules:Settings:portal</c> in appsettings: the portal used until an admin picks another one with the
/// <b>Change portal</b> button.
/// </summary>
public sealed class PortalOptions
{
    public string Name { get; set; } = "";

    public string Url { get; set; } = "";
}
