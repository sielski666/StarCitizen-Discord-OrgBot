using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OrgBot.Abstractions.Modules;
using OrgBot.Abstractions.Security;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Portal;

/// <summary>
/// The org's members website (for example the ArmorEx Members Portal): a button in the Org Menu, and the
/// <b>Portal</b> tab in the overlay app. Members log in on the site itself; the bot only hands out the address.
/// </summary>
public sealed class PortalModule : IWebModule
{
    public ModuleInfo Info { get; } = new("portal", "Members Portal", "1.0.0",
        "A button to the org's members website, in the Org Menu and in the overlay app.");

    public void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.Configure<PortalOptions>(context.Configuration);
        services.AddSingleton<PortalAccess>();
        services.AddSingleton<IAddonMenu, PortalMenu>();
    }

    public Task StartAsync(IServiceProvider services, CancellationToken cancellationToken) => Task.CompletedTask;

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/portal/api", async (PortalAccess portal, CancellationToken ct) =>
            {
                var link = await portal.GetAsync(ct);
                return link.IsSet ? Results.Ok(new { link.Name, link.Url }) : Results.NoContent();
            })
            .RequireAuthorization(OrgPolicies.Member)
            .WithTags("portal");
    }
}
