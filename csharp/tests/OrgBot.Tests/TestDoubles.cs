using Discord;
using Discord.WebSocket;
using Microsoft.Data.Sqlite;
using System.Data.Common;
using OrgBot.Abstractions.Data;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Modules;
using OrgBot.Core.Modules;

namespace OrgBot.Tests;

/// <summary>A private in-memory SQLite database that lives as long as this object.</summary>
public sealed class InMemoryDb : IDbConnectionFactory, IDisposable
{
    private readonly string _connectionString = $"Data Source=test-{Guid.NewGuid():N};Mode=Memory;Cache=Shared;Foreign Keys=True";
    private readonly SqliteConnection _keepAlive;

    public InMemoryDb()
    {
        _keepAlive = new SqliteConnection(_connectionString);
        _keepAlive.Open();
    }

    public async Task<DbConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    public void Dispose() => _keepAlive.Dispose();
}

public sealed class FakeOrgGuild(ulong guildId = 1234) : IOrgGuild
{
    public ulong GuildId { get; } = guildId;

    public SocketGuild? Guild => null;

    public Task<IGuildUser?> GetMemberAsync(ulong userId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IGuildUser?>(null);
}

public sealed class StubModule(string id, params string[] dependsOn) : IBotModule
{
    public ModuleInfo Info { get; } = new(id, id, "1.0.0", "test") { DependsOn = dependsOn };

    public LoadedModule Loaded => new(this, typeof(StubModule).Assembly, "");
}
