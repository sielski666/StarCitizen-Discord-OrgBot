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

    public int Starts { get; private set; }

    public int Stops { get; private set; }

    /// <summary>Makes StartAsync throw, like a broken add-on.</summary>
    public bool FailOnStart { get; set; }

    public Task StartAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        if (FailOnStart)
        {
            throw new InvalidOperationException("broken add-on");
        }

        Starts++;
        return Task.CompletedTask;
    }

    public Task StopAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        Stops++;
        return Task.CompletedTask;
    }
}

/// <summary>A treasury wallet held in memory.</summary>
public sealed class FakeWallet(long balance) : OrgBot.Abstractions.Capabilities.IOrgWallet
{
    public long Balance { get; set; } = balance;

    public List<OrgBot.Abstractions.Capabilities.WalletPayoutRequest> Requests { get; } = [];

    /// <summary>Makes the next payout fail even if there's money, like a concurrent withdrawal.</summary>
    public int FailNext { get; set; }

    public string ProvidedBy => "treasury";

    public Task<long> GetBalanceAsync(CancellationToken cancellationToken = default) => Task.FromResult(Balance);

    public Task<bool> IsFinanceAsync(IGuildUser member, CancellationToken cancellationToken = default) => Task.FromResult(true);

    public Task<OrgBot.Abstractions.Capabilities.WalletPayoutResult> PayOutAsync(
        OrgBot.Abstractions.Capabilities.WalletPayoutRequest request, CancellationToken cancellationToken = default)
    {
        var total = request.Payouts.Sum(p => p.Amount);
        if (FailNext > 0 || total > Balance)
        {
            FailNext = Math.Max(0, FailNext - 1);
            return Task.FromResult(new OrgBot.Abstractions.Capabilities.WalletPayoutResult(false, Balance, "Not enough in the treasury."));
        }

        Balance -= total;
        Requests.Add(request);
        return Task.FromResult(new OrgBot.Abstractions.Capabilities.WalletPayoutResult(true, Balance, "Paid."));
    }
}

/// <summary>Capabilities from other add-ons, switched on by setting the property (null = that add-on is off).</summary>
public sealed class FakeAddonServices : OrgBot.Abstractions.Capabilities.IAddonServices
{
    public List<OrgBot.Abstractions.Capabilities.IAddonCapability> Active { get; } = [];

    public FakeAddonServices With(params OrgBot.Abstractions.Capabilities.IAddonCapability?[] capabilities)
    {
        Active.AddRange(capabilities.OfType<OrgBot.Abstractions.Capabilities.IAddonCapability>());
        return this;
    }

    public T? GetActive<T>() where T : class, OrgBot.Abstractions.Capabilities.IAddonCapability => Active.OfType<T>().FirstOrDefault();

    public IReadOnlyList<T> GetAllActive<T>() where T : class, OrgBot.Abstractions.Capabilities.IAddonCapability => Active.OfType<T>().ToList();
}

/// <summary>IOptionsMonitor with a fixed value.</summary>
public sealed class FixedOptions<T>(T value) : Microsoft.Extensions.Options.IOptionsMonitor<T>
{
    public T CurrentValue => value;

    public T Get(string? name) => value;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}
