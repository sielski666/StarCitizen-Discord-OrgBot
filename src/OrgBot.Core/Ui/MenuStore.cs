using Dapper;
using OrgBot.Abstractions.Data;

namespace OrgBot.Core.Ui;

/// <summary>Where the permanent Org Menu messages are, so they can be refreshed when add-ons are switched on or off.</summary>
public sealed class MenuStore(IDbConnectionFactory db)
{
    public async Task EnsureSchemaAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE IF NOT EXISTS core_menu_messages (
                message_id INTEGER PRIMARY KEY,
                channel_id INTEGER NOT NULL
            );
            """, cancellationToken: ct));
    }

    public async Task AddAsync(ulong channelId, ulong messageId, CancellationToken ct)
    {
        await EnsureSchemaAsync(ct);
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT OR REPLACE INTO core_menu_messages (message_id, channel_id) VALUES (@messageId, @channelId)",
            new { messageId = (long)messageId, channelId = (long)channelId }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<(ulong ChannelId, ulong MessageId)>> ListAsync(CancellationToken ct)
    {
        await EnsureSchemaAsync(ct);
        await using var connection = await db.OpenAsync(ct);
        var rows = await connection.QueryAsync<(long ChannelId, long MessageId)>(new CommandDefinition(
            "SELECT channel_id, message_id FROM core_menu_messages", cancellationToken: ct));
        return rows.Select(r => ((ulong)r.ChannelId, (ulong)r.MessageId)).ToList();
    }

    public async Task RemoveAsync(ulong messageId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM core_menu_messages WHERE message_id = @messageId", new { messageId = (long)messageId }, cancellationToken: ct));
    }
}
