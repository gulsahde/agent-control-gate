namespace Gate.Policies;

public enum Outcome
{
    Allow,
    RequireApproval,
    Deny,
}

/// <param name="Approver">The role that must approve. Set only when the outcome is <see cref="Outcome.RequireApproval"/>.</param>
/// <param name="Reason">A plain sentence that the agent, the approver and the ledger all see.</param>
public sealed record Decision(Outcome Outcome, string? Approver, string Reason);
