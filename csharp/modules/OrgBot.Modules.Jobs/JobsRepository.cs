using System.Data.Common;
using Dapper;
using OrgBot.Abstractions.Data;

namespace OrgBot.Modules.Jobs;

/// <summary>Storage for jobs. Tables are prefixed <c>jobs_</c> because the database is shared with other add-ons.</summary>
public sealed class JobsRepository(IDbConnectionFactory db)
{
    public async Task EnsureSchemaAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE IF NOT EXISTS jobs_postings (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                guild_id        INTEGER NOT NULL,
                title           TEXT    NOT NULL,
                description     TEXT,
                reward          INTEGER NOT NULL DEFAULT 0,
                crew_size       INTEGER NOT NULL,
                posted_by       INTEGER NOT NULL,
                status          TEXT    NOT NULL DEFAULT 'Open',
                created_at      TEXT    NOT NULL,
                card_channel_id INTEGER NOT NULL DEFAULT 0,
                card_message_id INTEGER NOT NULL DEFAULT 0,
                kind               TEXT    NOT NULL DEFAULT 'Job',
                area               TEXT    NOT NULL DEFAULT 'general',
                min_level          INTEGER NOT NULL DEFAULT 0,
                starts_at          TEXT,
                duration_hours     INTEGER NOT NULL DEFAULT 0,
                scheduled_event_id INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS jobs_postings_status ON jobs_postings (guild_id, status);
            CREATE TABLE IF NOT EXISTS jobs_crew (
                job_id    INTEGER NOT NULL REFERENCES jobs_postings (id) ON DELETE CASCADE,
                user_id   INTEGER NOT NULL,
                joined_at TEXT    NOT NULL,
                PRIMARY KEY (job_id, user_id)
            );
            CREATE TABLE IF NOT EXISTS jobs_templates (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                guild_id       INTEGER NOT NULL,
                name           TEXT    NOT NULL,
                kind           TEXT    NOT NULL,
                title          TEXT    NOT NULL,
                description    TEXT,
                reward         INTEGER NOT NULL,
                crew_size      INTEGER NOT NULL,
                area           TEXT    NOT NULL,
                min_level      INTEGER NOT NULL,
                duration_hours INTEGER NOT NULL DEFAULT 0
            );
            """, cancellationToken: ct));

        // Databases made by the first version of this add-on.
        var columns = (await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT name FROM pragma_table_info('jobs_postings')", cancellationToken: ct))).ToHashSet();
        var added = new (string Name, string Definition)[]
        {
            ("card_channel_id", "INTEGER NOT NULL DEFAULT 0"),
            ("card_message_id", "INTEGER NOT NULL DEFAULT 0"),
            ("kind", "TEXT NOT NULL DEFAULT 'Job'"),
            ("area", "TEXT NOT NULL DEFAULT 'general'"),
            ("min_level", "INTEGER NOT NULL DEFAULT 0"),
            ("starts_at", "TEXT"),
            ("duration_hours", "INTEGER NOT NULL DEFAULT 0"),
            ("scheduled_event_id", "INTEGER NOT NULL DEFAULT 0"),
        };
        foreach (var (name, definition) in added.Where(c => !columns.Contains(c.Name)))
        {
            await connection.ExecuteAsync(new CommandDefinition(
                $"ALTER TABLE jobs_postings ADD COLUMN {name} {definition}", cancellationToken: ct));
        }

        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE jobs_postings SET status = 'Cancelled' WHERE status = 'Closed'", cancellationToken: ct));
    }

    public async Task<long> InsertAsync(ulong guildId, JobDraft draft, ulong postedBy, DateTimeOffset createdAt, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition("""
            INSERT INTO jobs_postings (guild_id, title, description, reward, crew_size, posted_by, status, created_at,
                                       kind, area, min_level, starts_at, duration_hours)
            VALUES (@guildId, @Title, @Description, @Reward, @CrewSize, @postedBy, 'Open', @createdAt,
                    @kind, @Area, @MinLevel, @startsAt, @DurationHours);
            SELECT last_insert_rowid();
            """,
            new
            {
                guildId = (long)guildId, draft.Title, draft.Description, draft.Reward, draft.CrewSize, postedBy = (long)postedBy,
                createdAt = createdAt.ToString("O"), kind = draft.Kind.ToString(), draft.Area, draft.MinLevel,
                startsAt = draft.StartsAt?.ToString("O"), draft.DurationHours,
            },
            cancellationToken: ct));
    }

    public async Task<Job?> FindByScheduledEventAsync(ulong guildId, ulong eventId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var id = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT id FROM jobs_postings WHERE guild_id = @guildId AND scheduled_event_id = @eventId",
            new { guildId = (long)guildId, eventId = (long)eventId }, cancellationToken: ct));
        return id is { } jobId ? await GetAsync(connection, null, guildId, jobId, ct) : null;
    }

    public async Task SetScheduledEventAsync(ulong guildId, long id, ulong eventId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE jobs_postings SET scheduled_event_id = @eventId WHERE id = @id AND guild_id = @guildId",
            new { id, guildId = (long)guildId, eventId = (long)eventId }, cancellationToken: ct));
    }

    public async Task<long> InsertTemplateAsync(ulong guildId, string name, JobDraft draft, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition("""
            INSERT INTO jobs_templates (guild_id, name, kind, title, description, reward, crew_size, area, min_level, duration_hours)
            VALUES (@guildId, @name, @kind, @Title, @Description, @Reward, @CrewSize, @Area, @MinLevel, @DurationHours);
            SELECT last_insert_rowid();
            """, new
        {
            guildId = (long)guildId, name, kind = draft.Kind.ToString(), draft.Title, draft.Description, draft.Reward, draft.CrewSize,
            draft.Area, draft.MinLevel, draft.DurationHours,
        }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<JobTemplate>> ListTemplatesAsync(ulong guildId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var rows = await connection.QueryAsync<(long Id, string Name, string Kind, string Title, string? Description, long Reward, long CrewSize,
            string Area, long MinLevel, long DurationHours)>(new CommandDefinition("""
            SELECT id, name, kind, title, description, reward, crew_size, area, min_level, duration_hours
            FROM jobs_templates WHERE guild_id = @guildId ORDER BY name COLLATE NOCASE
            """, new { guildId = (long)guildId }, cancellationToken: ct));
        return rows.Select(r => new JobTemplate(r.Id, r.Name, Enum.Parse<JobKind>(r.Kind), r.Title, r.Description, r.Reward, (int)r.CrewSize,
            r.Area, (int)r.MinLevel, (int)r.DurationHours)).ToList();
    }

    public async Task<bool> DeleteTemplateAsync(ulong guildId, long id, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        return await connection.ExecuteAsync(new CommandDefinition("DELETE FROM jobs_templates WHERE guild_id = @guildId AND id = @id",
            new { guildId = (long)guildId, id }, cancellationToken: ct)) == 1;
    }

    public async Task<Job?> GetAsync(ulong guildId, long id, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        return await GetAsync(connection, null, guildId, id, ct);
    }

    public Task<IReadOnlyList<Job>> ListByStatusAsync(ulong guildId, JobStatus status, CancellationToken ct) =>
        ListAsync(guildId, "status = @status", new { status = status.ToString() }, ct);

    /// <summary>Unfinished jobs the member posted or crews.</summary>
    public Task<IReadOnlyList<Job>> ListActiveForUserAsync(ulong guildId, ulong userId, CancellationToken ct) =>
        ListAsync(guildId,
            "status IN ('Open', 'Completed') AND (posted_by = @userId OR id IN (SELECT job_id FROM jobs_crew WHERE user_id = @userId))",
            new { userId = (long)userId }, ct);

    /// <summary>Adds a crew member if there is room. One write transaction, so two people can't take the last slot.</summary>
    public async Task<JobActionResult> AddCrewAsync(ulong guildId, long id, ulong userId, DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var job = await GetAsync(connection, tx, guildId, id, ct);
        var check = job switch
        {
            null => JobOutcome.NotFound,
            { Status: not JobStatus.Open } => JobOutcome.WrongStatus,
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

    /// <param name="allowCompleted">Organisers may still remove no-shows after the job is marked complete, before it's paid.</param>
    public async Task<JobActionResult> RemoveCrewAsync(ulong guildId, long id, ulong userId, CancellationToken ct, bool allowCompleted = false)
    {
        await using var connection = await db.OpenAsync(ct);
        var job = await GetAsync(connection, null, guildId, id, ct);
        if (job is null)
        {
            return new JobActionResult(JobOutcome.NotFound);
        }

        if (job.Status != JobStatus.Open && !(allowCompleted && job.Status == JobStatus.Completed))
        {
            return new JobActionResult(JobOutcome.WrongStatus, job);
        }

        var removed = await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM jobs_crew WHERE job_id = @id AND user_id = @userId",
            new { id, userId = (long)userId }, cancellationToken: ct));
        return removed == 0
            ? new JobActionResult(JobOutcome.NotInCrew, job)
            : new JobActionResult(JobOutcome.Ok, await GetAsync(connection, null, guildId, id, ct));
    }

    /// <summary>Moves a job to <paramref name="to"/> only if it is currently in one of <paramref name="from"/>. Atomic, so two clicks can't both win.</summary>
    public async Task<bool> TransitionAsync(ulong guildId, long id, JobStatus[] from, JobStatus to, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var changed = await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE jobs_postings SET status = @to WHERE id = @id AND guild_id = @guildId AND status IN @from",
            new { id, guildId = (long)guildId, to = to.ToString(), from = from.Select(f => f.ToString()).ToArray() }, cancellationToken: ct));
        return changed == 1;
    }

    public async Task SetCardAsync(ulong guildId, long id, ulong channelId, ulong messageId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE jobs_postings SET card_channel_id = @channelId, card_message_id = @messageId WHERE id = @id AND guild_id = @guildId",
            new { id, guildId = (long)guildId, channelId = (long)channelId, messageId = (long)messageId }, cancellationToken: ct));
    }

    private const string SelectJobs = """
        SELECT id AS Id, title AS Title, description AS Description, reward AS Reward, crew_size AS CrewSize,
               posted_by AS PostedBy, status AS Status, created_at AS CreatedAt,
               card_channel_id AS CardChannelId, card_message_id AS CardMessageId,
               kind AS Kind, area AS Area, min_level AS MinLevel, starts_at AS StartsAt, duration_hours AS DurationHours,
               scheduled_event_id AS ScheduledEventId
        FROM jobs_postings
        """;

    private async Task<IReadOnlyList<Job>> ListAsync(ulong guildId, string where, object args, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var parameters = new DynamicParameters(args);
        parameters.Add("guildId", (long)guildId);
        var rows = (await connection.QueryAsync<JobRow>(new CommandDefinition(
            $"{SelectJobs} WHERE guild_id = @guildId AND {where} ORDER BY id", parameters, cancellationToken: ct))).ToList();
        if (rows.Count == 0)
        {
            return [];
        }

        var crew = (await connection.QueryAsync<(long JobId, long UserId)>(new CommandDefinition(
                "SELECT job_id, user_id FROM jobs_crew WHERE job_id IN @ids ORDER BY joined_at",
                new { ids = rows.Select(r => r.Id).ToArray() }, cancellationToken: ct)))
            .ToLookup(c => c.JobId, c => (ulong)c.UserId);
        return rows.Select(r => r.ToJob(crew[r.Id].ToList())).ToList();
    }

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
        public long CardChannelId { get; init; }
        public long CardMessageId { get; init; }
        public string Kind { get; init; } = "Job";
        public string Area { get; init; } = JobAreas.Default;
        public long MinLevel { get; init; }
        public string? StartsAt { get; init; }
        public long DurationHours { get; init; }
        public long ScheduledEventId { get; init; }

        public Job ToJob(IReadOnlyList<ulong> crew) => new(
            Id, Title, Description, Reward, (int)CrewSize, (ulong)PostedBy,
            Enum.Parse<JobStatus>(Status), DateTimeOffset.Parse(CreatedAt), crew, (ulong)CardChannelId, (ulong)CardMessageId)
        {
            Kind = Enum.Parse<JobKind>(Kind),
            Area = JobAreas.Normalize(Area),
            MinLevel = (int)MinLevel,
            StartsAt = StartsAt is null ? null : DateTimeOffset.Parse(StartsAt),
            DurationHours = (int)DurationHours,
            ScheduledEventId = (ulong)ScheduledEventId,
        };
    }
}
