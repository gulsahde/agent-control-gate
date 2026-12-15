using System.Text.Json;
using Gate.Api.Bills;
using Gate.Approvals;
using Gate.Erp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Gate.Api.Tests;

// What happens to a bill after register_vendor_bill opened an approval task.
public sealed class ApprovedBillTests : IDisposable
{
    private static readonly BillRequest Bill = new(
        "AGC-V001", "NB-2026-118", new DateOnly(2026, 12, 10), new DateOnly(2027, 1, 9), "Office paper", 4201.68m, 19, "EUR");

    private readonly TestGate _gate = new(new NoReads());

    [Fact]
    public async Task Executes_the_stored_request()
    {
        var result = await ExecuteAsync(Task());

        Assert.True(result.Succeeded);
        Assert.Equal(42, result.ErpId);
        var bill = Assert.Single(_gate.Writer.Bills);
        Assert.Equal(4201.68m, bill.NetAmount);
        Assert.Equal("NB-2026-118", bill.VendorInvoiceNumber);
        Assert.Equal(["erp_write_succeeded"], _gate.Ledger.EventTypes);
    }

    // The person approved 5,000.00. A stored request that gives another amount is not executed.
    [Fact]
    public async Task Refuses_a_request_that_does_not_give_the_approved_amount()
    {
        var result = await ExecuteAsync(Task(gross: 4999.99m));

        Assert.False(result.Succeeded);
        Assert.Empty(_gate.Writer.Bills);
    }

    [Fact]
    public async Task Refuses_a_tool_it_does_not_know()
    {
        var result = await ExecuteAsync(Task(tool: "propose_payment"));

        Assert.False(result.Succeeded);
        Assert.Empty(_gate.Writer.Bills);
    }

    [Fact]
    public async Task Refuses_a_request_it_cannot_read()
    {
        var result = await ExecuteAsync(Task(json: "not json"));

        Assert.False(result.Succeeded);
        Assert.Empty(_gate.Writer.Bills);
    }

    [Fact]
    public async Task Reports_an_ERP_failure_as_a_failed_execution()
    {
        _gate.Writer.Failure = new ErpException("The ERP has no vendor with the reference 'AGC-V001'.");

        var result = await ExecuteAsync(Task());

        Assert.False(result.Succeeded);
        Assert.Contains("no vendor", result.Message);
        Assert.Equal(["erp_write_failed"], _gate.Ledger.EventTypes);
    }

    [Fact]
    public async Task Shows_the_agent_the_state_of_its_task()
    {
        var task = Task();
        task.Status = ApprovalStatus.Rejected;
        task.DecisionComment = "Wrong cost centre.";
        _gate.Approvals.Add(task);

        var result = await StatusAsync(task.Id);

        Assert.NotEqual(true, result.IsError);
        var content = result.StructuredContent!.Value;
        Assert.Equal("rejected", content.GetProperty("status").GetString());
        Assert.Equal("Wrong cost centre.", content.GetProperty("decisionComment").GetString());
        Assert.Equal(5000.00m, content.GetProperty("grossAmount").GetDecimal());
    }

    [Fact]
    public async Task Uses_one_word_for_a_failed_execution()
    {
        var task = Task();
        task.Status = ApprovalStatus.ExecutionFailed;
        _gate.Approvals.Add(task);

        var result = await StatusAsync(task.Id);

        Assert.Equal("execution_failed", result.StructuredContent!.Value.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Does_not_know_an_unknown_task()
    {
        var result = await StatusAsync(Guid.NewGuid());

        Assert.True(result.IsError);
        Assert.Contains("no approval task with this id", ErrorText(result));
    }

    // Another agent's task looks the same as a missing one: the agent learns nothing about it.
    [Fact]
    public async Task Hides_the_task_of_another_agent()
    {
        var task = Task(agentId: "other-agent");
        _gate.Approvals.Add(task);

        var result = await StatusAsync(task.Id);

        Assert.True(result.IsError);
        Assert.Contains("no approval task with this id", ErrorText(result));
    }

    public void Dispose() => _gate.Dispose();

    private static ApprovalTask Task(
        decimal gross = 5000.00m, string tool = "register_vendor_bill", string? json = null, string agentId = "ap-agent-dev")
    {
        var requestJson = json ?? JsonSerializer.Serialize(Bill, VendorBillExecutor.Json);
        return new ApprovalTask
        {
            Id = Guid.NewGuid(),
            CreatedAt = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero),
            ExpiresAt = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero),
            Status = ApprovalStatus.Approved,
            Tool = tool,
            AgentId = agentId,
            RequestJson = requestJson,
            RequestHash = ApprovalService.HashOf(requestJson),
            GrossAmount = gross,
            Currency = "EUR",
            RequiredRole = "manager",
            Reason = "Needs a manager.",
            PolicyVersion = "sha256:test",
            DecisionEventId = 7,
        };
    }

    private async Task<ExecutionResult> ExecuteAsync(ApprovalTask task)
    {
        using var scope = _gate.Factory.Services.CreateScope();
        var executor = scope.ServiceProvider.GetRequiredService<IApprovedActionExecutor>();
        return await executor.ExecuteAsync(task, CancellationToken.None);
    }

    private Task<CallToolResult> StatusAsync(Guid id) =>
        _gate.CallAsync("get_approval_status", new Dictionary<string, object?> { ["approvalTaskId"] = id });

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
