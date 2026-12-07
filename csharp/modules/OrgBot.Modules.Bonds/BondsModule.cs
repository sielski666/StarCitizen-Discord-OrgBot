using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Modules;
using OrgBot.Abstractions.Security;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Bonds;

/// <summary>
/// IOUs (bonds): when a payout is bigger than the treasury, pay what's there and owe the rest. Members cash them in
/// later from the IOUs page; Finance can pay the oldest ones in one click.
/// </summary>
public sealed class BondsModule : IWebModule
{
    public ModuleInfo Info { get; } = new("bonds", "IOUs", "1.0.0",
        "When the treasury is short, jobs still pay what they can and members get IOUs for the rest.")
    {
        DependsOn = ["treasury"],
    };

    public void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddSingleton<BondsRepository>();
        services.AddSingleton<BondsService>();
        services.AddSingleton<BondsMenu>();
        services.AddSingleton<IAddonMenu>(sp => sp.GetRequiredService<BondsMenu>());
        services.AddSingleton<IPayoutBonds, PayoutBonds>();
        services.AddSingleton<IAccountSummary, BondsSummary>();
    }

    public Task StartAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        services.GetRequiredService<BondsRepository>().EnsureSchemaAsync(cancellationToken);

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/bonds/api/mine", async (HttpContext http, BondsService bonds, CancellationToken ct) =>
                (await bonds.ListPendingAsync(http.User.GetDiscordUserId(), 50, ct)).Select(BondDto.From))
            .RequireAuthorization(OrgPolicies.Member)
            .WithTags("bonds");
    }
}
