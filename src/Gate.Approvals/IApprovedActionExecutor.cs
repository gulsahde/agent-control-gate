namespace Gate.Approvals;

/// <summary>
/// Carries out the stored request of an approved task. The gate implements it; the agent
/// never does. Implementations record their own ERP events and do not throw for ERP errors.
/// </summary>
public interface IApprovedActionExecutor
{
    Task<ExecutionResult> ExecuteAsync(ApprovalTask task, CancellationToken cancellationToken);
}

/// <param name="ErpId">The ERP record that was created, if any.</param>
public sealed record ExecutionResult(bool Succeeded, int? ErpId, string Message);

/// <summary>A signed-in person and the role they act in.</summary>
public sealed record Approver(string UserName, string Role);

/// <param name="Succeeded">True when the person's action took effect as asked.</param>
public sealed record ApprovalOutcome(bool Succeeded, ApprovalStatus? Status, string Message);

public sealed record NewApprovalTask(
    string Tool,
    string AgentId,
    string RequestJson,
    decimal GrossAmount,
    string Currency,
    string RequiredRole,
    string Reason,
    long DecisionEventId);
