using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OrgBot.Abstractions.Modules;
using OrgBot.Abstractions.Security;

namespace OrgBot.Modules.Treasury;

/// <summary>
/// Org treasury: <c>/treasury status|set|deposit|withdraw|history</c>, and <c>GET /treasury/api/status</c> for the overlay.
/// The balance is kept by hand (Star Citizen has no API for it), and every change is recorded.
/// </summary>
public sealed class TreasuryModule : IWebModule
{
    private IDisposable? _announcer;

    public ModuleInfo Info { get; } = new("treasury", "Treasury", "1.0.0",
        "The org's aUEC balance, kept by Finance, with a full history of changes.");

    public void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.Configure<TreasuryOptions>(context.Configuration);
        services.AddSingleton<TreasuryRepository>();
        services.AddSingleton<TreasuryService>();
        services.AddSingleton<TreasuryAnnouncer>();
    }

    public async Task StartAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<TreasuryRepository>().EnsureSchemaAsync(cancellationToken);
        _announcer = services.GetRequiredService<TreasuryAnnouncer>().Start();
    }

    public Task StopAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        _announcer?.Dispose();
        _announcer = null;
        return Task.CompletedTask;
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/treasury/api/status", async (TreasuryService treasury, CancellationToken ct) =>
                TreasuryStatusDto.From(await treasury.GetStatusAsync(ct)))
            .RequireAuthorization(OrgPolicies.Member)
            .WithTags("treasury");
    }
}
