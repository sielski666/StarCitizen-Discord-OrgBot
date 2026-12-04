namespace OrgBot.Core.Modules;

/// <summary>Tags every route an add-on maps, so the core can switch them off with the add-on.</summary>
public sealed record AddonEndpointMetadata(string ModuleId);

public static class AddonEndpointExtensions
{
    /// <summary>Lets each add-on add its routes, tagged with its id.</summary>
    public static void MapAddonEndpoints(this IEndpointRouteBuilder app, ModuleRegistry registry)
    {
        foreach (var module in registry.Modules)
        {
            if (module.Module is Abstractions.Modules.IWebModule web)
            {
                var group = app.MapGroup("");
                group.WithMetadata(new AddonEndpointMetadata(module.Info.Id));
                web.MapEndpoints(group);
            }
        }
    }

    /// <summary>Answers 404 for routes of add-ons that are switched off. Must run after routing.</summary>
    public static IApplicationBuilder UseAddonGate(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var addon = context.GetEndpoint()?.Metadata.GetMetadata<AddonEndpointMetadata>();
        if (addon is not null && !context.RequestServices.GetRequiredService<ModuleManager>().IsActive(addon.ModuleId))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new { error = "addon_disabled", addon = addon.ModuleId });
            return;
        }

        await next();
    });
}
