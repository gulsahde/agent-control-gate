using Gate.Evidence;
using Gate.Policies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Gate.Approvals.Tests;

/// <summary>One PostgreSQL server for all approval tests; each test gets its own database.</summary>
public sealed class DatabaseServer : IAsyncLifetime
{
    public const string WriterPassword = "writer-test-password";
    public const string ReaderPassword = "reader-test-password";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.7").Build();

    public async Task<TestDatabase> CreateDatabaseAsync()
    {
        var name = "approvals_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(_container.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE {name}", connection);
            await create.ExecuteNonQueryAsync();
        }

        var database = new TestDatabase(_container.GetConnectionString(), name);
        await using var ledger = new EvidenceDbContext(EvidenceDbContext.Options(database.Owner));
        await ledger.Database.MigrateAsync();
        await using (var approvals = new ApprovalDbContext(ApprovalDbContext.Options(database.Owner)))
        {
            await approvals.Database.MigrateAsync();
        }

        await LedgerRoles.EnableLoginAsync(ledger, LedgerRoles.Writer, WriterPassword, default);
        await LedgerRoles.EnableLoginAsync(ledger, LedgerRoles.Reader, ReaderPassword, default);
        return database;
    }

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

public sealed class TestDatabase(string serverConnectionString, string name)
{
    public string Owner => Connect(null, null);

    public string Writer => Connect(LedgerRoles.Writer, DatabaseServer.WriterPassword);

    public string Reader => Connect(LedgerRoles.Reader, DatabaseServer.ReaderPassword);

    private string Connect(string? user, string? password)
    {
        var builder = new NpgsqlConnectionStringBuilder(serverConnectionString) { Database = name };
        if (user is not null)
        {
            builder.Username = user;
            builder.Password = password;
        }

        return builder.ConnectionString;
    }
}

[CollectionDefinition(nameof(DatabaseServer))]
public sealed class DatabaseServerCollection : ICollectionFixture<DatabaseServer>;

public sealed class MovableClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class FakeExecutor : IApprovedActionExecutor
{
    private int _calls;

    public int Calls => _calls;

    public ExecutionResult Result { get; set; } = new(true, 11, "The bill was created as a draft.");

    public async Task<ExecutionResult> ExecuteAsync(ApprovalTask task, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        // A little time, so that parallel approvals really overlap.
        await Task.Delay(50, cancellationToken);
        return Result;
    }
}

/// <summary>A real ledger that can be told to fail for one event type.</summary>
public sealed class SwitchableLedger(IEvidenceLedger inner) : IEvidenceLedger
{
    public string? FailOn { get; set; }

    public Task<EvidenceEvent> AppendAsync(NewEvidenceEvent input, CancellationToken cancellationToken) =>
        input.EventType == FailOn
            ? throw new TimeoutException("ledger unreachable")
            : inner.AppendAsync(input, cancellationToken);
}

/// <summary>An approval service on the gate's real database role, as in production.</summary>
public sealed class ApprovalHarness : IAsyncDisposable
{
    public const string Policy = """
        currency: EUR
        bands:
          - from: 0.01
            outcome: allow
          - from: 5000.00
            outcome: require_approval
            approver: manager
          - from: 50000.01
            outcome: require_approval
            approver: finance_director
        approval:
          expires_after_hours: 48
          roles: [manager, finance_director]
        """;

    public static readonly Approver Manager = new("anna.manager", "manager");
    public static readonly Approver Director = new("felix.director", "finance_director");

    private readonly List<IAsyncDisposable> _contexts = [];

    public ApprovalHarness(TestDatabase database, MovableClock? clock = null, string policy = Policy)
    {
        Database = database;
        Clock = clock ?? new MovableClock(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));
        Ledger = new SwitchableLedger(new EvidenceLedger(NewLedgerContext(), Clock));
        Service = NewService(ApprovalMatrixLoader.Parse(policy), Ledger);
    }

    public TestDatabase Database { get; }

    public MovableClock Clock { get; }

    public FakeExecutor Executor { get; } = new();

    public SwitchableLedger Ledger { get; }

    public ApprovalService Service { get; }

    /// <summary>
    /// Another service with its own connections, like a second web request.
    /// A DbContext must not be used by two operations at the same time.
    /// </summary>
    public ApprovalService NewService(ApprovalMatrix matrix, IEvidenceLedger? ledger = null)
    {
        var db = new ApprovalDbContext(ApprovalDbContext.Options(Database.Writer));
        _contexts.Add(db);
        ledger ??= new EvidenceLedger(NewLedgerContext(), Clock);
        return new ApprovalService(db, ledger, matrix, Executor, Clock, NullLogger<ApprovalService>.Instance);
    }

    public Task<ApprovalTask> CreateAsync(decimal grossAmount = 7500.00m, string requiredRole = "manager") =>
        Service.CreateAsync(new NewApprovalTask(
            "register_vendor_bill", "ap-agent-test",
            """{"vendorReference":"AGC-V001","netAmount":6302.52}""",
            grossAmount, "EUR", requiredRole, "manager approval required.", 1), default);

    public async Task<ApprovalTask> ReloadAsync(Guid id) =>
        (await Service.FindAsync(id, default))!;

    public async Task<List<string>> EventTypesAsync()
    {
        await using var reader = new EvidenceDbContext(EvidenceDbContext.Options(Database.Reader));
        return await reader.Events.OrderBy(e => e.Id).Select(e => e.EventType).ToListAsync();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var context in _contexts)
        {
            await context.DisposeAsync();
        }
    }

    private EvidenceDbContext NewLedgerContext()
    {
        var db = new EvidenceDbContext(EvidenceDbContext.Options(Database.Writer));
        _contexts.Add(db);
        return db;
    }
}
