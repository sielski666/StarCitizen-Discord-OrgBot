namespace OrgBot.Modules.Jobs;

/// <summary><c>Modules:Settings:jobs</c></summary>
public sealed class JobsOptions
{
    /// <summary>Channel where new jobs are announced. 0 = don't announce.</summary>
    public ulong AnnounceChannelId { get; set; }

    /// <summary>Largest crew a job may ask for.</summary>
    public int MaxCrewSize { get; set; } = 50;
}
