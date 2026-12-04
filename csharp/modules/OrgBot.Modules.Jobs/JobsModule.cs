using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Modules;
using OrgBot.Abstractions.Security;

namespace OrgBot.Modules.Jobs;

/// <summary>Org job board: <c>/job post|list|accept|leave|close</c>, plus <c>/jobs/api/*</c> for the overlay.</summary>
public sealed class JobsModule : IWebModule
{
    private IDisposable? _announcer;

    public ModuleInfo Info { get; } = new("jobs", "Job Board", "1.0.0", "Post org jobs, fill crew slots and close them out.");

    public void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.Configure<JobsOptions>(context.Configuration);
        services.AddSingleton<JobsRepository>();
        services.AddSingleton<JobsService>();
        services.AddSingleton<JobsAnnouncer>();
    }

    public async Task StartAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<JobsRepository>().EnsureSchemaAsync(cancellationToken);
        _announcer = services.GetRequiredService<JobsAnnouncer>().Start();
    }

    public Task StopAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        _announcer?.Dispose();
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
