namespace Gate.Approvals;

/// <summary>
/// pending → approved → executed | execution_failed, or pending → rejected | expired.
/// Only pending tasks can be decided.
/// </summary>
public enum ApprovalStatus
{
    Pending,
    Approved,
    Rejected,
    Expired,
    Executed,
    ExecutionFailed,
}

/// <summary>
/// One request waiting for a person. The request itself never changes after insert: the
/// gate's database role may only update the decision columns.
/// </summary>
public sealed class ApprovalTask
{
    public Guid Id { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public ApprovalStatus Status { get; set; }

    public required string Tool { get; set; }

    public required string AgentId { get; set; }

    /// <summary>The request as JSON text. This, not anything the agent sends later, is executed.</summary>
    public required string RequestJson { get; set; }

    /// <summary>SHA-256 of <see cref="RequestJson"/>, checked again before execution.</summary>
    public required byte[] RequestHash { get; set; }

    public decimal GrossAmount { get; set; }

    public required string Currency { get; set; }

    public required string RequiredRole { get; set; }

    public required string Reason { get; set; }

    public required string PolicyVersion { get; set; }

    /// <summary>The ledger event with the gate's original decision.</summary>
    public long DecisionEventId { get; set; }

    public string? DecidedBy { get; set; }

    public string? DecidedRole { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public string? DecisionComment { get; set; }

    public int? ErpId { get; set; }

    public string? Failure { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}
