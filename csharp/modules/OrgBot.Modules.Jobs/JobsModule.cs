using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Modules;
using OrgBot.Abstractions.Security;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Jobs;

/// <summary>
/// Org jobs and events, all through buttons: post (pick options, fill a form), join/leave, mark complete, and Finance
/// approves the payout. Events also get a Discord event whose "Interested" list signs people up. Uses the Treasury,
/// IOUs and Accounts features when they're on. Also <c>/jobs/api/*</c> for the overlay.
/// </summary>
public sealed class JobsModule : IWebModule
{
    private IDisposable? _cardUpdates;
    private IDisposable? _discordEvents;

    public ModuleInfo Info { get; } = new("jobs", "Jobs & Events", "2.0.0",
        "Post jobs and events, fill the crew, and pay everyone from the treasury when it is done.");

    public void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.Configure<JobsOptions>(context.Configuration);
        services.AddSingleton<JobsRepository>();
        services.AddSingleton<JobsService>();
        services.AddSingleton<JobsAccess>();
        services.AddSingleton<JobCards>();
        services.AddSingleton<JobEvents>();
        services.AddSingleton<IAddonHealth, JobsHealth>();
        services.AddSingleton<JobsMenu>();
        services.AddSingleton<IAddonMenu>(sp => sp.GetRequiredService<JobsMenu>());
    }

    public async Task StartAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<JobsRepository>().EnsureSchemaAsync(cancellationToken);
        _cardUpdates = services.GetRequiredService<JobCards>().Start();
        _discordEvents = services.GetRequiredService<JobEvents>().Start();
    }

    public Task StopAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        _cardUpdates?.Dispose();
        _cardUpdates = null;
        _discordEvents?.Dispose();
        _discordEvents = null;
        return Task.CompletedTask;
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/jobs/api").RequireAuthorization(OrgPolicies.Member).WithTags("jobs");

        api.MapGet("/open", async (JobsService jobs, CancellationToken ct) =>
            (await jobs.ListOpenAsync(ct)).Select(JobDto.From));

        api.MapPost("/{id:long}/accept", async (long id, HttpContext http, JobsService jobs, CancellationToken ct) =>
            ToHttp(await jobs.AcceptAsync(id, http.User.GetDiscordUserId(), ct)));

        api.MapPost("/{id:long}/leave", async (long id, HttpContext http, JobsService jobs, CancellationToken ct) =>
            ToHttp(await jobs.LeaveAsync(id, http.User.GetDiscordUserId(), ct)));
    }

    private static IResult ToHttp(JobActionResult result) => result.Outcome switch
    {
        JobOutcome.Ok => Results.Ok(JobDto.From(result.Job!)),
        JobOutcome.NotFound => Results.NotFound(),
        _ => Results.Conflict(new { error = result.Outcome.ToString(), message = result.Message }),
    };
}
