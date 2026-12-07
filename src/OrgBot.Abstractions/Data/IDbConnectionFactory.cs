using System.Data.Common;

namespace OrgBot.Abstractions.Data;

/// <summary>
/// Shared database (SQLite by default). Each module owns its own tables and should prefix them
/// with its id (for example <c>jobs_postings</c>) and create them itself on start-up.
/// </summary>
public interface IDbConnectionFactory
{
    /// <summary>Returns an open connection. Dispose it when done.</summary>
    Task<DbConnection> OpenAsync(CancellationToken cancellationToken = default);
}
