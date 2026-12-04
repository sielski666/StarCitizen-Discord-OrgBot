using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Modules;
using OrgBot.Abstractions.Security;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Accounts;

/// <summary>
/// Member accounts: Org Credits (paid into by jobs, spent on stocks), reputation from finished jobs, levels, tiers and
/// tier roles. Other add-ons use it through <see cref="IMemberAccounts"/> and add lines to "My account" with
/// <see cref="IAccountSummary"/>.
/// </summary>
public sealed class AccountsModule : IWebModule
{
    private IDisposable? _tierRoles;

    public ModuleInfo Info { get; } = new("accounts", "Accounts", "1.0.0",
        "Org Credits, reputation, levels and tier roles. Members earn them by finishing jobs.");

    public void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.Configure<AccountsOptions>(context.Configuration);
        services.AddSingleton<AccountsRepository>();
        services.AddSingleton<AccountsService>();
        services.AddSingleton<AccountsAccess>();
        services.AddSingleton<TierRoles>();
        services.AddSingleton<AccountsMenu>();
        services.AddSingleton<IAddonMenu>(sp => sp.GetRequiredService<AccountsMenu>());
        services.AddSingleton<IAddonHealth, AccountsHealth>();
        services.AddSingleton<IMemberAccounts, MemberAccounts>();
    }

    public async Task StartAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<AccountsRepository>().EnsureSchemaAsync(cancellationToken);
        _tierRoles = services.GetRequiredService<TierRoles>().Start();
    }

    public Task StopAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        _tierRoles?.Dispose();
        _tierRoles = null;
        return Task.CompletedTask;
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/accounts/api/me", async (HttpContext http, AccountsService accounts, CancellationToken ct) =>
                AccountsService.ToDto(await accounts.GetAsync(http.User.GetDiscordUserId(), ct)))
            .RequireAuthorization(OrgPolicies.Member)
            .WithTags("accounts");
    }
}
