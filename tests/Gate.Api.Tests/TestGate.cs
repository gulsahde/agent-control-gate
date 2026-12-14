using System.Text.Json;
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
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(reader);
                services.AddSingleton<IErpWriter>(Writer);
                services.AddSingleton<IEvidenceLedger>(Ledger);
                services.AddSingleton<TimeProvider>(new FixedClock());
            });
        });
    }

    public WebApplicationFactory<Program> Factory { get; }

    public FakeErpWriter Writer { get; } = new();

    public FakeLedger Ledger { get; } = new();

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
