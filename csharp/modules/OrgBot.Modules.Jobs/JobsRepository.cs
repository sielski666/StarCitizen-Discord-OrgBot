using System.Data.Common;
using Dapper;
using OrgBot.Abstractions.Data;

namespace OrgBot.Modules.Jobs;

/// <summary>Storage for jobs. Tables are prefixed <c>jobs_</c> because the database is shared with other modules.</summary>
public sealed class JobsRepository(IDbConnectionFactory db)
{
    public async Task EnsureSchemaAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE IF NOT EXISTS jobs_postings (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                guild_id    INTEGER NOT NULL,
                title       TEXT    NOT NULL,
                description TEXT,
                reward      INTEGER NOT NULL DEFAULT 0,
                crew_size   INTEGER NOT NULL,
                posted_by   INTEGER NOT NULL,
                status      TEXT    NOT NULL DEFAULT 'Open',
                created_at  TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS jobs_postings_open ON jobs_postings (guild_id, status);
            CREATE TABLE IF NOT EXISTS jobs_crew (
                job_id    INTEGER NOT NULL REFERENCES jobs_postings (id) ON DELETE CASCADE,
                user_id   INTEGER NOT NULL,
                joined_at TEXT    NOT NULL,
                PRIMARY KEY (job_id, user_id)
            );
            """, cancellationToken: ct));
    }

    public async Task<long> InsertAsync(ulong guildId, string title, string? description, long reward, int crewSize,
        ulong postedBy, DateTimeOffset createdAt, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition("""
            INSERT INTO jobs_postings (guild_id, title, description, reward, crew_size, posted_by, status, created_at)
            VALUES (@guildId, @title, @description, @reward, @crewSize, @postedBy, 'Open', @createdAt);
            SELECT last_insert_rowid();
            """,
            new { guildId = (long)guildId, title, description, reward, crewSize, postedBy = (long)postedBy, createdAt = createdAt.ToString("O") },
            cancellationToken: ct));
    }

    public async Task<Job?> GetAsync(ulong guildId, long id, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        return await GetAsync(connection, null, guildId, id, ct);
    }

    public async Task<IReadOnlyList<Job>> ListOpenAsync(ulong guildId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var rows = (await connection.QueryAsync<JobRow>(new CommandDefinition(
            SelectJobs + " WHERE guild_id = @guildId AND status = 'Open' ORDER BY id",
            new { guildId = (long)guildId }, cancellationToken: ct))).ToList();
        var crew = (await connection.QueryAsync<CrewRow>(new CommandDefinition("""
            SELECT c.job_id AS JobId, c.user_id AS UserId FROM jobs_crew c
            JOIN jobs_postings p ON p.id = c.job_id
            WHERE p.guild_id = @guildId AND p.status = 'Open' ORDER BY c.joined_at
            """, new { guildId = (long)guildId }, cancellationToken: ct)))
            .ToLookup(c => c.JobId, c => (ulong)c.UserId);
        return rows.Select(r => r.ToJob(crew[r.Id].ToList())).ToList();
    }

    /// <summary>Adds a crew member if there is room. Runs in one write transaction so two people can't take the last slot.</summary>
    public async Task<JobActionResult> AddCrewAsync(ulong guildId, long id, ulong userId, DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var job = await GetAsync(connection, tx, guildId, id, ct);
        var check = job switch
        {
            null => JobOutcome.NotFound,
            { Status: not JobStatus.Open } => JobOutcome.NotOpen,
            _ when job.Crew.Contains(userId) => JobOutcome.AlreadyInCrew,
            { IsFull: true } => JobOutcome.Full,
            _ => JobOutcome.Ok,
        };
        if (check != JobOutcome.Ok)
        {
            return new JobActionResult(check, job);
        }

        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO jobs_crew (job_id, user_id, joined_at) VALUES (@id, @userId, @now)",
            new { id, userId = (long)userId, now = now.ToString("O") }, tx, cancellationToken: ct));
        var updated = await GetAsync(connection, tx, guildId, id, ct);
        await tx.CommitAsync(ct);
        return new JobActionResult(JobOutcome.Ok, updated);
    }

    public async Task<JobActionResult> RemoveCrewAsync(ulong guildId, long id, ulong userId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var job = await GetAsync(connection, null, guildId, id, ct);
        if (job is null)
        {
            return new JobActionResult(JobOutcome.NotFound);
        }

        var removed = await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM jobs_crew WHERE job_id = @id AND user_id = @userId",
            new { id, userId = (long)userId }, cancellationToken: ct));
        return removed == 0
            ? new JobActionResult(JobOutcome.NotInCrew, job)
            : new JobActionResult(JobOutcome.Ok, await GetAsync(connection, null, guildId, id, ct));
    }

    public async Task<Job?> SetStatusAsync(ulong guildId, long id, JobStatus status, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE jobs_postings SET status = @status WHERE id = @id AND guild_id = @guildId",
            new { id, guildId = (long)guildId, status = status.ToString() }, cancellationToken: ct));
        return await GetAsync(connection, null, guildId, id, ct);
    }

    private const string SelectJobs = """
        SELECT id AS Id, title AS Title, description AS Description, reward AS Reward, crew_size AS CrewSize,
               posted_by AS PostedBy, status AS Status, created_at AS CreatedAt
        FROM jobs_postings
        """;

    private static async Task<Job?> GetAsync(DbConnection connection, DbTransaction? tx, ulong guildId, long id, CancellationToken ct)
    {
        var row = await connection.QuerySingleOrDefaultAsync<JobRow>(new CommandDefinition(
            SelectJobs + " WHERE id = @id AND guild_id = @guildId", new { id, guildId = (long)guildId }, tx, cancellationToken: ct));
        if (row is null)
        {
            return null;
        }

        var crew = await connection.QueryAsync<long>(new CommandDefinition(
            "SELECT user_id FROM jobs_crew WHERE job_id = @id ORDER BY joined_at", new { id }, tx, cancellationToken: ct));
        return row.ToJob(crew.Select(c => (ulong)c).ToList());
    }

    private sealed class JobRow
    {
        public long Id { get; init; }
        public string Title { get; init; } = "";
        public string? Description { get; init; }
        public long Reward { get; init; }
        public long CrewSize { get; init; }
        public long PostedBy { get; init; }
        public string Status { get; init; } = "";
        public string CreatedAt { get; init; } = "";

        public Job ToJob(IReadOnlyList<ulong> crew) => new(
            Id, Title, Description, Reward, (int)CrewSize, (ulong)PostedBy,
            Enum.Parse<JobStatus>(Status), DateTimeOffset.Parse(CreatedAt), crew);
    }

    private sealed class CrewRow
    {
        public long JobId { get; init; }
        public long UserId { get; init; }
    }
}
