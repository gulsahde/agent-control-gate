using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Gate.Evidence.Tests;

/// <summary>
/// One real PostgreSQL server for all ledger tests. Each test gets its own database,
/// because an append-only table cannot be emptied between tests.
/// </summary>
public sealed class LedgerServer : IAsyncLifetime
{
    public const string WriterPassword = "writer-test-password";
    public const string ReaderPassword = "reader-test-password";

    // The same image as deploy/docker-compose.yml.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.7").Build();

    public async Task<LedgerDatabase> CreateDatabaseAsync()
    {
        var name = "ledger_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(_container.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE {name}", connection);
            await create.ExecuteNonQueryAsync();
        }

        var database = new LedgerDatabase(_container.GetConnectionString(), name);
        await using var owner = database.Owner();
        await owner.Database.MigrateAsync();
        await LedgerRoles.EnableLoginAsync(owner, LedgerRoles.Writer, WriterPassword, default);
        await LedgerRoles.EnableLoginAsync(owner, LedgerRoles.Reader, ReaderPassword, default);
        return database;
    }

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

public sealed class LedgerDatabase(string serverConnectionString, string name)
{
    /// <summary>The container's superuser, who also owns the table, like evidence_owner in deploy/.</summary>
    public EvidenceDbContext Owner() => Connect(null, null);

    public EvidenceDbContext Writer() => Connect(LedgerRoles.Writer, LedgerServer.WriterPassword);

    public EvidenceDbContext Reader() => Connect(LedgerRoles.Reader, LedgerServer.ReaderPassword);

    private EvidenceDbContext Connect(string? user, string? password)
    {
        var builder = new NpgsqlConnectionStringBuilder(serverConnectionString) { Database = name };
        if (user is not null)
        {
            builder.Username = user;
            builder.Password = password;
        }

        return new EvidenceDbContext(EvidenceDbContext.Options(builder.ConnectionString));
    }
}

[CollectionDefinition(nameof(LedgerServer))]
public sealed class LedgerServerCollection : ICollectionFixture<LedgerServer>;
