using System.Text.Json;
using Gate.Approvals;
using Gate.Erp;
using Gate.Evidence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Gate.Api.Tests;

/// <summary>The real gate over HTTP, with the ERP and the ledger replaced by fakes.</summary>
internal sealed class TestGate : IDisposable
{
    public TestGate(IErpReader reader)
    {
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ODOO_API_KEY", "test-key");
            builder.UseSetting("ODOO_WRITE_API_KEY", "test-write-key");
            builder.UseSetting("GATE_WRITER_PASSWORD", "test-password");
            builder.UseSetting("APPROVER_ANNA_PASSWORD", AnnaPassword);
            builder.UseSetting("APPROVER_FELIX_PASSWORD", FelixPassword);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(reader);
                services.AddSingleton<IErpWriter>(Writer);
                services.AddSingleton<IEvidenceLedger>(Ledger);
                services.AddSingleton<IApprovalService>(Approvals);
                services.AddSingleton<TimeProvider>(new FixedClock());
            });
        });
    }

    public const string AnnaPassword = "anna-test-password";

    public const string FelixPassword = "felix-test-password";

    public WebApplicationFactory<Program> Factory { get; }

    public FakeErpWriter Writer { get; } = new();

    public FakeLedger Ledger { get; } = new();

    public FakeApprovals Approvals { get; } = new();

    public async Task<McpClient> ConnectAsync()
    {
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri("http://localhost/mcp") },
            Factory.CreateClient(),
            ownsHttpClient: true);
        return await McpClient.CreateAsync(transport);
    }

    public async Task<CallToolResult> CallAsync(string tool, Dictionary<string, object?> arguments)
    {
        await using var client = await ConnectAsync();
        return await client.CallToolAsync(tool, arguments);
    }

    public void Dispose() => Factory.Dispose();
}

/// <summary>Today is 2026-12-13.</summary>
internal sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

internal sealed class FakeLedger : IEvidenceLedger
{
    private readonly List<NewEvidenceEvent> _events = [];

    public bool IsDown { get; set; }

    public IReadOnlyList<NewEvidenceEvent> Events => _events;

    public IEnumerable<string> EventTypes => _events.Select(e => e.EventType);

    public JsonElement PayloadOf(int index) => JsonSerializer.SerializeToElement(
        _events[index].Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public Task<EvidenceEvent> AppendAsync(NewEvidenceEvent input, CancellationToken cancellationToken)
    {
        if (IsDown)
        {
            throw new TimeoutException("ledger unreachable");
        }

        _events.Add(input);
        return Task.FromResult(new EvidenceEvent
        {
            Id = _events.Count,
            EventType = input.EventType,
            AgentId = input.AgentId,
            Tool = input.Tool,
            Payload = "{}",
            PrevHash = new byte[32],
        });
    }
}

internal sealed class FakeErpWriter : IErpWriter
{
    private readonly List<DraftBill> _bills = [];

    public IReadOnlyList<DraftBill> Bills => _bills;

    public ErpException? Failure { get; set; }

    /// <summary>The total the fake ERP reports. By default the correct gross amount.</summary>
    public decimal? TotalOverride { get; set; }

    public Task<CreatedBill> CreateDraftBillAsync(DraftBill bill, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            return Task.FromException<CreatedBill>(Failure);
        }

        _bills.Add(bill);
        var total = TotalOverride
            ?? bill.NetAmount + decimal.Round(bill.NetAmount * bill.VatRate / 100m, 2, MidpointRounding.AwayFromZero);
        return Task.FromResult(new CreatedBill(42, total, "draft"));
    }
}

/// <summary>Keeps tasks in memory. The real service is tested against PostgreSQL in Gate.Approvals.Tests.</summary>
internal sealed class FakeApprovals : IApprovalService
{
    private readonly List<ApprovalTask> _tasks = [];

    public bool IsDown { get; set; }

    public IReadOnlyList<ApprovalTask> Tasks => _tasks;

    public Task<ApprovalTask> CreateAsync(NewApprovalTask input, CancellationToken cancellationToken)
    {
        if (IsDown)
        {
            throw new TimeoutException("approval store unreachable");
        }

        var task = new ApprovalTask
        {
            Id = Guid.NewGuid(),
            CreatedAt = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero),
            ExpiresAt = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero),
            Status = ApprovalStatus.Pending,
            Tool = input.Tool,
            AgentId = input.AgentId,
            RequestJson = input.RequestJson,
            RequestHash = ApprovalService.HashOf(input.RequestJson),
            GrossAmount = input.GrossAmount,
            Currency = input.Currency,
            RequiredRole = input.RequiredRole,
            Reason = input.Reason,
            PolicyVersion = "sha256:test",
            DecisionEventId = input.DecisionEventId,
        };
        _tasks.Add(task);
        return Task.FromResult(task);
    }

    public void Add(ApprovalTask task) => _tasks.Add(task);

    public Task<ApprovalTask?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(_tasks.FirstOrDefault(t => t.Id == id));

    public Task<IReadOnlyList<ApprovalTask>> ListAsync(int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ApprovalTask>>([.. _tasks.Take(limit)]);

    /// <summary>Every approve and reject call, as the screen made it.</summary>
    public List<(string Action, Guid Id, Approver Approver, string? Comment)> Decisions { get; } = [];

    public Task<ApprovalOutcome> ApproveAsync(Guid id, Approver approver, string? comment, CancellationToken cancellationToken)
    {
        Decisions.Add(("approve", id, approver, comment));
        return Task.FromResult(new ApprovalOutcome(true, ApprovalStatus.Executed, "Draft bill 42 was created."));
    }

    public Task<ApprovalOutcome> RejectAsync(Guid id, Approver approver, string comment, CancellationToken cancellationToken)
    {
        Decisions.Add(("reject", id, approver, comment));
        return Task.FromResult(new ApprovalOutcome(true, ApprovalStatus.Rejected, "The task was rejected. Nothing was created."));
    }

    public Task<int> ExpireDueAsync(CancellationToken cancellationToken) => Task.FromResult(0);
}
