namespace OrgBot.Modules.Jobs;

/// <summary>
/// <c>Modules:Settings:jobs</c> in appsettings. Day-to-day settings (job board channel, job admin role)
/// are chosen by admins from the button menu instead.
/// </summary>
public sealed class JobsOptions
{
    /// <summary>Largest crew a job may ask for.</summary>
    public int MaxCrewSize { get; set; } = 50;
}
