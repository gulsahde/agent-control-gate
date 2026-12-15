using System.Text.Json;
using Gate.Api.Bills;
using Gate.Approvals;

namespace Gate.Api.Tests;

internal static class TestTasks
{
    public static readonly BillRequest Bill = new(
        "AGC-V001", "NB-2026-118", new DateOnly(2026, 12, 10), new DateOnly(2027, 1, 9), "Office paper", 4201.68m, 19, "EUR");

    public static ApprovalTask New(
        decimal gross = 5000.00m,
        string tool = "register_vendor_bill",
        string? json = null,
        string agentId = "ap-agent-dev",
        string requiredRole = "manager",
        ApprovalStatus status = ApprovalStatus.Pending)
    {
        var requestJson = json ?? JsonSerializer.Serialize(Bill, VendorBillExecutor.Json);
        return new ApprovalTask
        {
            Id = Guid.NewGuid(),
            CreatedAt = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero),
            ExpiresAt = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero),
            Status = status,
            Tool = tool,
            AgentId = agentId,
            RequestJson = requestJson,
            RequestHash = ApprovalService.HashOf(requestJson),
            GrossAmount = gross,
            Currency = "EUR",
            RequiredRole = requiredRole,
            Reason = "Needs a manager.",
            PolicyVersion = "sha256:test",
            DecisionEventId = 7,
        };
    }
}
