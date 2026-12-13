using System.Net;
using System.Text.Json;
using Gate.Erp;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Gate.Api.Tests;

public sealed class McpEndpointTests : IDisposable
{
    private readonly FakeErp _erp = new();
    private readonly WebApplicationFactory<Program> _factory;

    public McpEndpointTests()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ODOO_API_KEY", "test-key");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IErpReader>(_erp);
                services.AddSingleton<TimeProvider>(new FixedClock());
            });
        });
    }

    // A new tool must be a deliberate decision, so the list is pinned here.
    [Fact]
    public async Task Offers_only_the_three_read_tools()
    {
        await using var client = await ConnectAsync();

        var tools = await client.ListToolsAsync();

        Assert.Equal(
            ["get_vendor", "list_open_bills", "list_purchase_orders"],
            tools.Select(t => t.Name).Order());
        Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint));
    }

    [Fact]
    public async Task Never_sends_a_full_bank_account_number()
    {
        var result = await CallAsync("get_vendor", new() { ["vendorReference"] = "AGC-V001" });

        var json = JsonSerializer.Serialize(result);
        Assert.Contains("****0001", json);
        Assert.DoesNotContain(FakeErp.AccountNumber, json);
    }

    [Fact]
    public async Task Computes_due_dates_in_the_gate()
    {
        var result = await CallAsync("list_open_bills", new() { ["dueWithinDays"] = 7 });

        var content = result.StructuredContent!.Value;
        Assert.Equal("2026-12-13", content.GetProperty("today").GetString());
        Assert.Equal(-4, content.GetProperty("bills")[0].GetProperty("daysUntilDue").GetInt32());
        Assert.Equal(new DateOnly(2026, 12, 20), _erp.RequestedDueDate);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10000)]
    public async Task Rejects_an_out_of_range_window(int days)
    {
        var result = await CallAsync("list_open_bills", new() { ["dueWithinDays"] = days });

        Assert.True(result.IsError);
    }

    [Fact]
    public async Task Reports_an_ERP_failure_without_internal_details()
    {
        _erp.Failure = new ErpException("The ERP could not be read.", new Exception("internal host name"));

        var result = await CallAsync("list_purchase_orders", []);

        Assert.True(result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("The ERP could not be read.", text);
        Assert.DoesNotContain("internal host name", text);
    }

    // Guards against DNS rebinding: a web page must not reach the gate under its own host name.
    [Fact]
    public async Task Rejects_a_foreign_host_name()
    {
        using var http = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        request.Headers.Host = "attacker.example";

        using var response = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    public void Dispose() => _factory.Dispose();

    private async Task<McpClient> ConnectAsync()
    {
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri("http://localhost/mcp") },
            _factory.CreateClient(),
            ownsHttpClient: true);
        return await McpClient.CreateAsync(transport);
    }

    private async Task<CallToolResult> CallAsync(string tool, Dictionary<string, object?> arguments)
    {
        await using var client = await ConnectAsync();
        return await client.CallToolAsync(tool, arguments);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class FakeErp : IErpReader
    {
        public const string AccountNumber = "DE02 0000 0000 0000 0000 01";

        public ErpException? Failure { get; set; }

        public DateOnly? RequestedDueDate { get; private set; }

        public Task<Vendor?> FindVendorAsync(string reference, CancellationToken cancellationToken) =>
            Task.FromResult<Vendor?>(new Vendor(reference, "Acme", "Berlin", "Germany", null, [AccountNumber]));

        public Task<Page<VendorBill>> ListOpenBillsAsync(DateOnly? dueOnOrBefore, CancellationToken cancellationToken)
        {
            RequestedDueDate = dueOnOrBefore;
            var bill = new VendorBill(
                "BILL/1", "SM-318", "AGC-V005", "Acme", null, new DateOnly(2026, 12, 9),
                2975m, 2975m, "EUR", "not_paid");
            return Task.FromResult(new Page<VendorBill>([bill], false));
        }

        public Task<Page<PurchaseOrder>> ListPurchaseOrdersAsync(
            string? vendorReference, CancellationToken cancellationToken) =>
            Failure is null
                ? Task.FromResult(new Page<PurchaseOrder>([], false))
                : Task.FromException<Page<PurchaseOrder>>(Failure);
    }
}
