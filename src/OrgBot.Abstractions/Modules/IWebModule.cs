using Microsoft.AspNetCore.Routing;

namespace OrgBot.Abstractions.Modules;

/// <summary>
/// Optional: a module that exposes HTTP or WebSocket endpoints through the core's web host.
/// Put routes under a prefix named after the module (for example <c>/jobs/...</c>).
/// Use <c>.RequireAuthorization(OrgPolicies.Member)</c> on routes that need a signed-in org member.
/// </summary>
public interface IWebModule : IBotModule
{
    void MapEndpoints(IEndpointRouteBuilder endpoints);
}
