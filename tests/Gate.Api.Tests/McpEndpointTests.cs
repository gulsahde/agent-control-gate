using System.Net;
using System.Text.Json;
using Gate.Erp;
using ModelContextProtocol.Protocol;

namespace Gate.Api.Tests;

public sealed class McpEndpointTests : IDisposable
{
    private readonly FakeErp _erp = new();
    private readonly TestGate _gate;

    public McpEndpointTests()
    {
        _gate = new TestGate(_erp);
    }

    // A new tool must be a deliberate decision, so the list is pinned here.
    // There is no generic "write record" tool: each write is one narrow business action.
    // The agent can follow an approval, but no tool lets it approve.
    [Fact]
    public async Task Offers_read_tools_and_one_narrow_write_tool()
    {
        await using var client = await _gate.ConnectAsync();

        var tools = (await client.ListToolsAsync()).ToDictionary(t => t.Name);

        Assert.Equal(
            ["get_approval_status", "get_vendor", "list_open_bills", "list_purchase_orders", "register_vendor_bill"],
            tools.Keys.Order());
        Assert.All(
            tools.Values.Where(t => t.Name != "register_vendor_bill"),
            t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint));
        Assert.False(tools["register_vendor_bill"].ProtocolTool.Annotations?.ReadOnlyHint);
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
        using var http = _gate.Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        request.Headers.Host = "attacker.example";

        using var response = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    public void Dispose() => _gate.Dispose();

    private Task<CallToolResult> CallAsync(string tool, Dictionary<string, object?> arguments) =>
        _gate.CallAsync(tool, arguments);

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
