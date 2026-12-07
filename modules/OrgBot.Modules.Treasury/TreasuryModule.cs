using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Modules;
using OrgBot.Abstractions.Security;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Treasury;

/// <summary>
/// Org treasury, all through buttons in the Org Menu: balance, add / take out / correct (Finance), history,
/// and each member's earnings. Other add-ons pay members through <see cref="IOrgWallet"/>.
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
        services.AddSingleton<TreasuryAccess>();
        services.AddSingleton<IAddonMenu, TreasuryMenu>();
        services.AddSingleton<IAddonHealth, TreasuryHealth>();
        services.AddSingleton<IOrgWallet, TreasuryWallet>(); // lets the jobs add-on (and others) pay members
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
