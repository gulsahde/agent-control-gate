using System.Globalization;
using System.Text.Json;
using Gate.Api.Bills;
using Gate.Erp;
using ModelContextProtocol.Protocol;

namespace Gate.Api.Tests;

// Through the real MCP endpoint: the same path an agent takes.
public sealed class RegisterVendorBillTests : IDisposable
{
    private readonly TestGate _gate = new(new NoReads());

    [Fact]
    public async Task Creates_a_draft_below_the_limit_and_records_both_steps()
    {
        var result = await RegisterAsync(netAmount: 1000.00m, vatRate: 19);

        Assert.Equal("created_as_draft", Text(result, "status"));
        Assert.Equal(1190.00m, Number(result, "grossAmount"));
        Assert.Equal(42, (int)Number(result, "erpBillId"));
        var bill = Assert.Single(_gate.Writer.Bills);
        Assert.Equal("AGC-V001", bill.VendorReference);
        Assert.Equal(["decision", "erp_write_succeeded"], _gate.Ledger.EventTypes);
        Assert.Equal("Allow", _gate.Ledger.PayloadOf(0).GetProperty("outcome").GetString());
    }

    // Net 4,201.68 is below 5,000, but the gross amount is exactly 5,000.00.
    [Fact]
    public async Task Judges_the_gross_amount_and_opens_an_approval_task()
    {
        var result = await RegisterAsync(netAmount: 4201.68m, vatRate: 19);

        Assert.Equal("approval_pending", Text(result, "status"));
        Assert.Equal("manager", Text(result, "approver"));
        Assert.Equal(5000.00m, Number(result, "grossAmount"));
        var task = Assert.Single(_gate.Approvals.Tasks);
        Assert.Equal(task.Id.ToString(), Text(result, "approvalTaskId"));
        Assert.Equal("manager", task.RequiredRole);
        Assert.Equal(5000.00m, task.GrossAmount);
        Assert.Equal(1, task.DecisionEventId);
        Assert.Empty(_gate.Writer.Bills);
        Assert.Equal(["decision"], _gate.Ledger.EventTypes);
    }

    // The stored request is what the gate executes after approval, so it must be complete.
    [Fact]
    public async Task Stores_the_full_request_in_the_task()
    {
        await RegisterAsync(netAmount: 4201.68m, vatRate: 19);

        var request = JsonSerializer.Deserialize<BillRequest>(
            Assert.Single(_gate.Approvals.Tasks).RequestJson, VendorBillExecutor.Json)!;
        Assert.Equal(new BillRequest("AGC-V001", "NB-2026-118", new DateOnly(2026, 12, 10), new DateOnly(2027, 1, 9),
            "Office paper", 4201.68m, 19, "EUR"), request);
    }

    [Fact]
    public async Task Sends_a_large_bill_to_the_finance_director()
    {
        var result = await RegisterAsync(netAmount: 50000.00m, vatRate: 19);

        Assert.Equal("finance_director", Text(result, "approver"));
        Assert.Equal("finance_director", Assert.Single(_gate.Approvals.Tasks).RequiredRole);
        Assert.Empty(_gate.Writer.Bills);
    }

    [Fact]
    public async Task Does_nothing_when_the_approval_task_cannot_be_opened()
    {
        _gate.Approvals.IsDown = true;

        var result = await RegisterAsync(netAmount: 4201.68m, vatRate: 19);

        Assert.True(result.IsError);
        Assert.Contains("could not be opened, so nothing was done", ErrorText(result));
        Assert.Empty(_gate.Writer.Bills);
    }

    // 1.50 × 19 % = 0.285. The ERP rounds it to 0.29; banker's rounding would give 0.28.
    [Fact]
    public async Task Rounds_VAT_the_way_the_ERP_does()
    {
        var result = await RegisterAsync(netAmount: 1.50m, vatRate: 19);

        Assert.Equal(1.79m, Number(result, "grossAmount"));
    }

    [Theory]
    [InlineData("vatRate", 16)]
    [InlineData("currency", "USD")]
    [InlineData("netAmount", "0")]
    [InlineData("netAmount", "10.005")]
    [InlineData("invoiceDate", "2026-12-14")]
    [InlineData("dueDate", "2026-12-01")]
    [InlineData("vendorInvoiceNumber", "  ")]
    public async Task Denies_a_bad_request_and_still_records_it(string field, object value)
    {
        // Amounts are written as text above, because a double cannot hold 10.005 exactly.
        var argument = field == "netAmount" ? decimal.Parse((string)value, CultureInfo.InvariantCulture) : value;

        var result = await RegisterAsync(change: (field, argument));

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("denied", Text(result, "status"));
        Assert.Empty(_gate.Writer.Bills);
        Assert.Equal(["decision"], _gate.Ledger.EventTypes);
    }

    [Fact]
    public async Task Does_nothing_when_the_decision_cannot_be_recorded()
    {
        _gate.Ledger.IsDown = true;

        var result = await RegisterAsync(netAmount: 100.00m, vatRate: 19);

        Assert.True(result.IsError);
        Assert.Contains("could not be recorded, so nothing was done", ErrorText(result));
        Assert.Empty(_gate.Writer.Bills);
    }

    [Fact]
    public async Task Records_an_ERP_failure()
    {
        _gate.Writer.Failure = new ErpException("The ERP has no vendor with the reference 'AGC-V001'.");

        var result = await RegisterAsync(netAmount: 100.00m, vatRate: 19);

        Assert.True(result.IsError);
        Assert.Contains("no vendor", ErrorText(result));
        Assert.Equal(["decision", "erp_write_failed"], _gate.Ledger.EventTypes);
    }

    [Fact]
    public async Task Flags_an_ERP_total_that_differs_from_the_judged_amount()
    {
        _gate.Writer.TotalOverride = 119.01m;

        var result = await RegisterAsync(netAmount: 100.00m, vatRate: 19);

        Assert.True(result.IsError);
        Assert.Contains("119.01 instead of 119.00", ErrorText(result));
        Assert.Equal(["decision", "erp_amount_mismatch"], _gate.Ledger.EventTypes);
    }

    [Fact]
    public async Task Records_who_asked_and_under_which_policy()
    {
        await RegisterAsync(netAmount: 100.00m, vatRate: 19);

        var decision = _gate.Ledger.Events[0];
        Assert.Equal("ap-agent-dev", decision.AgentId);
        Assert.Equal("register_vendor_bill", decision.Tool);
        Assert.StartsWith("sha256:", decision.PolicyVersion);
    }

    public void Dispose() => _gate.Dispose();

    private Task<CallToolResult> RegisterAsync(
        decimal netAmount = 100.00m, int vatRate = 19, (string Field, object Value)? change = null)
    {
        var arguments = new Dictionary<string, object?>
        {
            ["vendorReference"] = "AGC-V001",
            ["vendorInvoiceNumber"] = "NB-2026-118",
            ["invoiceDate"] = "2026-12-10",
            ["dueDate"] = "2027-01-09",
            ["description"] = "Office paper",
            ["netAmount"] = netAmount,
            ["vatRate"] = vatRate,
            ["currency"] = "EUR",
        };
        if (change is { } c)
        {
            arguments[c.Field] = c.Value;
        }

        return _gate.CallAsync("register_vendor_bill", arguments);
    }

    private static string? Text(CallToolResult result, string name) =>
        result.StructuredContent!.Value.GetProperty(name).GetString();

    private static decimal Number(CallToolResult result, string name) =>
        result.StructuredContent!.Value.GetProperty(name).GetDecimal();

    private static string ErrorText(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private sealed class NoReads : IErpReader
    {
        public Task<Vendor?> FindVendorAsync(string reference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Page<VendorBill>> ListOpenBillsAsync(DateOnly? dueOnOrBefore, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Page<PurchaseOrder>> ListPurchaseOrdersAsync(string? vendorReference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
