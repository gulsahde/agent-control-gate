using System.ComponentModel;
using Gate.Approvals;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Gate.Api.Tools;

/// <summary>Lets the agent follow its own approval tasks. The agent cannot decide them.</summary>
[McpServerToolType]
public sealed class ApprovalTools(IApprovalService approvals, AgentIdentity agent)
{
    [McpServerTool(Name = "get_approval_status", ReadOnly = true, UseStructuredContent = true)]
    [Description("Get the state of an approval task that register_vendor_bill opened: pending, approved, "
        + "rejected, expired, executed or execution_failed.")]
    public async Task<ApprovalStatusResult> GetApprovalStatusAsync(
        [Description("The approvalTaskId from register_vendor_bill.")] Guid approvalTaskId,
        CancellationToken cancellationToken)
    {
        var task = await approvals.FindAsync(approvalTaskId, cancellationToken);

        // Another agent's task is reported as missing, not as forbidden: its existence is not shared.
        if (task is null || task.AgentId != agent.AgentId)
        {
            throw new McpException("There is no approval task with this id.");
        }

        return new ApprovalStatusResult(
            task.Id, StatusName(task.Status), task.RequiredRole, task.GrossAmount, task.Currency,
            task.ExpiresAt, task.DecidedAt, task.DecisionComment, task.ErpId, task.Failure);
    }

    // The same style as the other status values the agent sees, such as approval_pending.
    private static string StatusName(ApprovalStatus status) => status switch
    {
        ApprovalStatus.ExecutionFailed => "execution_failed",
        _ => status.ToString().ToLowerInvariant(),
    };
}

public sealed record ApprovalStatusResult(
    Guid ApprovalTaskId, string Status, string RequiredRole, decimal GrossAmount, string Currency,
    DateTimeOffset ExpiresAt, DateTimeOffset? DecidedAt, string? DecisionComment, int? ErpBillId, string? Failure);
