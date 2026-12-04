using Discord;
using Discord.Interactions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace OrgBot.Modules.Treasury;

/// <summary>Server administrators, or members with the configured Finance role.</summary>
public sealed class RequireFinanceAttribute : PreconditionAttribute
{
    public override Task<PreconditionResult> CheckRequirementsAsync(IInteractionContext context, ICommandInfo commandInfo, IServiceProvider services)
    {
        if (context.User is not IGuildUser member)
        {
            return Task.FromResult(PreconditionResult.FromError("This only works inside the org's server."));
        }

        var financeRole = services.GetRequiredService<IOptionsMonitor<TreasuryOptions>>().CurrentValue.FinanceRoleId;
        var allowed = member.GuildPermissions.Administrator || (financeRole != 0 && member.RoleIds.Contains(financeRole));
        return Task.FromResult(allowed
            ? PreconditionResult.FromSuccess()
            : PreconditionResult.FromError("only Finance or server admins can change the treasury."));
    }
}
