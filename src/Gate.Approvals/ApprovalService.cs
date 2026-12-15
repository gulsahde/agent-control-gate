using System.Security.Cryptography;
using System.Text;
using Gate.Evidence;
using Gate.Policies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gate.Approvals;

/// <summary>
/// Opens, decides and expires approval tasks. Every change of state is also written to the
/// evidence ledger; the task table is working state, the ledger is the evidence.
/// </summary>
public interface IApprovalService
{
    Task<ApprovalTask> CreateAsync(NewApprovalTask input, CancellationToken cancellationToken);

    Task<ApprovalTask?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<ApprovalTask>> ListAsync(int limit, CancellationToken cancellationToken);

    Task<ApprovalOutcome> ApproveAsync(Guid id, Approver approver, string? comment, CancellationToken cancellationToken);

    Task<ApprovalOutcome> RejectAsync(Guid id, Approver approver, string comment, CancellationToken cancellationToken);

    Task<int> ExpireDueAsync(CancellationToken cancellationToken);
}

public sealed class ApprovalService(
    ApprovalDbContext db,
    IEvidenceLedger ledger,
    ApprovalMatrix policy,
    IApprovedActionExecutor executor,
    TimeProvider clock,
    ILogger<ApprovalService> logger) : IApprovalService
{
    public const string GateActor = "gate";
    private const int MaxCommentLength = 500;

    /// <summary>Records the request in the ledger, then opens the task. If the ledger fails, no task exists.</summary>
    public async Task<ApprovalTask> CreateAsync(NewApprovalTask input, CancellationToken cancellationToken)
    {
        // PostgreSQL keeps microseconds. Cut the rest now, so the agent sees the stored expiry time.
        var now = clock.GetUtcNow();
        now = now.AddTicks(-(now.Ticks % 10));
        var task = new ApprovalTask
        {
            Id = Guid.NewGuid(),
            CreatedAt = now,
            ExpiresAt = now + policy.Approval.ExpiresAfter,
            Status = ApprovalStatus.Pending,
            Tool = input.Tool,
            AgentId = input.AgentId,
            RequestJson = input.RequestJson,
            RequestHash = HashOf(input.RequestJson),
            GrossAmount = input.GrossAmount,
            Currency = input.Currency,
            RequiredRole = input.RequiredRole,
            Reason = input.Reason,
            PolicyVersion = policy.Version,
            DecisionEventId = input.DecisionEventId,
        };

        await RecordAsync(task, "approval_requested", new
        {
            taskId = task.Id,
            task.RequiredRole,
            task.GrossAmount,
            task.Currency,
            requestHash = Convert.ToHexStringLower(task.RequestHash),
            task.ExpiresAt,
            task.DecisionEventId,
        }, cancellationToken);

        db.Tasks.Add(task);
        await db.SaveChangesAsync(cancellationToken);
        return task;
    }

    public Task<ApprovalTask?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Tasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ApprovalTask>> ListAsync(int limit, CancellationToken cancellationToken) =>
        await db.Tasks.AsNoTracking()
            .OrderBy(t => t.Status != ApprovalStatus.Pending)
            .ThenByDescending(t => t.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<ApprovalOutcome> ApproveAsync(
        Guid id, Approver approver, string? comment, CancellationToken cancellationToken)
    {
        if (comment?.Length > MaxCommentLength)
        {
            return new ApprovalOutcome(false, null, $"The comment may have at most {MaxCommentLength} characters.");
        }

        var (task, refusal) = await LoadDecidableAsync(id, approver, cancellationToken);
        if (task is null)
        {
            return refusal!;
        }

        // The rules may have changed since the request. They must still ask for this approval.
        var current = policy.Evaluate(task.GrossAmount, task.Currency);
        if (current.Outcome != Outcome.RequireApproval || current.Approver != task.RequiredRole)
        {
            return await RejectByGateAsync(task,
                "The approval matrix has changed since the request. The agent must send it again.", cancellationToken);
        }

        if (!HashOf(task.RequestJson).AsSpan().SequenceEqual(task.RequestHash))
        {
            return await RejectByGateAsync(task, "The stored request does not match its hash.", cancellationToken);
        }

        if (!await DecideAsync(task.Id, ApprovalStatus.Approved, approver, comment, cancellationToken))
        {
            return await AlreadyDecidedAsync(task.Id, cancellationToken);
        }

        // Record before acting: without a recorded approval, the bill is not created.
        try
        {
            await RecordAsync(task, "approval_granted", new
            {
                taskId = task.Id,
                approver = approver.UserName,
                role = approver.Role,
                comment,
                requestHash = Convert.ToHexStringLower(task.RequestHash),
            }, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogCritical(error, "Approval of task {TaskId} could not be recorded", task.Id);
            const string message = "The approval could not be recorded, so nothing was done.";
            await CompleteAsync(task.Id, ApprovalStatus.ExecutionFailed, null, message, cancellationToken);
            return new ApprovalOutcome(false, ApprovalStatus.ExecutionFailed, message);
        }

        var result = await executor.ExecuteAsync(task, cancellationToken);
        var status = result.Succeeded ? ApprovalStatus.Executed : ApprovalStatus.ExecutionFailed;
        await CompleteAsync(task.Id, status, result.ErpId, result.Succeeded ? null : result.Message, cancellationToken);
        return new ApprovalOutcome(result.Succeeded, status, result.Message);
    }

    public async Task<ApprovalOutcome> RejectAsync(
        Guid id, Approver approver, string comment, CancellationToken cancellationToken)
    {
        comment = comment.Trim();
        if (comment.Length is 0 or > MaxCommentLength)
        {
            return new ApprovalOutcome(false, null,
                $"A rejection needs a reason of 1 to {MaxCommentLength} characters.");
        }

        var (task, refusal) = await LoadDecidableAsync(id, approver, cancellationToken);
        if (task is null)
        {
            return refusal!;
        }

        if (!await DecideAsync(task.Id, ApprovalStatus.Rejected, approver, comment, cancellationToken))
        {
            return await AlreadyDecidedAsync(task.Id, cancellationToken);
        }

        await RecordAfterTheFactAsync(task, "approval_rejected",
            new { taskId = task.Id, rejectedBy = approver.UserName, role = approver.Role, comment }, cancellationToken);
        return new ApprovalOutcome(true, ApprovalStatus.Rejected, "The task was rejected. Nothing was created.");
    }

    /// <summary>Expires every pending task whose time is up. Returns how many were expired.</summary>
    public async Task<int> ExpireDueAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var due = await db.Tasks.AsNoTracking()
            .Where(t => t.Status == ApprovalStatus.Pending && t.ExpiresAt <= now)
            .ToListAsync(cancellationToken);

        var expired = 0;
        foreach (var task in due)
        {
            expired += await ExpireAsync(task, cancellationToken) ? 1 : 0;
        }

        return expired;
    }

    public static byte[] HashOf(string requestJson) => SHA256.HashData(Encoding.UTF8.GetBytes(requestJson));

    /// <summary>Returns the task if this approver may decide it now, otherwise the reason why not.</summary>
    private async Task<(ApprovalTask? Task, ApprovalOutcome? Refusal)> LoadDecidableAsync(
        Guid id, Approver approver, CancellationToken cancellationToken)
    {
        var task = await FindAsync(id, cancellationToken);
        if (task is null)
        {
            return (null, new ApprovalOutcome(false, null, "There is no such task."));
        }

        if (task.Status != ApprovalStatus.Pending)
        {
            return (null, new ApprovalOutcome(false, task.Status, $"The task is already {Describe(task.Status)}."));
        }

        // The background job may not have run yet. An expired task is never decided.
        if (clock.GetUtcNow() >= task.ExpiresAt)
        {
            await ExpireAsync(task, cancellationToken);
            return (null, new ApprovalOutcome(false, ApprovalStatus.Expired, "The task has expired. Nothing was created."));
        }

        if (!policy.Approval.CanApprove(approver.Role, task.RequiredRole))
        {
            logger.LogWarning("{User} ({Role}) tried to decide task {TaskId}, which needs {Required}",
                approver.UserName, approver.Role, task.Id, task.RequiredRole);
            return (null, new ApprovalOutcome(false, task.Status,
                $"The role {approver.Role} cannot decide a task that needs {task.RequiredRole}."));
        }

        return (task, null);
    }

    // One UPDATE with the status in the WHERE clause: if two people click at the same time,
    // only one of them changes the row.
    private async Task<bool> DecideAsync(
        Guid id, ApprovalStatus status, Approver approver, string? comment, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var changed = await db.Tasks
            .Where(t => t.Id == id && t.Status == ApprovalStatus.Pending && t.ExpiresAt > now)
            .ExecuteUpdateAsync(set => set
                .SetProperty(t => t.Status, status)
                .SetProperty(t => t.DecidedBy, approver.UserName)
                .SetProperty(t => t.DecidedRole, approver.Role)
                .SetProperty(t => t.DecidedAt, now)
                .SetProperty(t => t.DecisionComment, comment), cancellationToken);
        return changed == 1;
    }

    private async Task CompleteAsync(
        Guid id, ApprovalStatus status, int? erpId, string? failure, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await db.Tasks
            .Where(t => t.Id == id && t.Status == ApprovalStatus.Approved)
            .ExecuteUpdateAsync(set => set
                .SetProperty(t => t.Status, status)
                .SetProperty(t => t.ErpId, erpId)
                .SetProperty(t => t.Failure, failure)
                .SetProperty(t => t.CompletedAt, now), cancellationToken);
    }

    private async Task<bool> ExpireAsync(ApprovalTask task, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var changed = await db.Tasks
            .Where(t => t.Id == task.Id && t.Status == ApprovalStatus.Pending && t.ExpiresAt <= now)
            .ExecuteUpdateAsync(set => set
                .SetProperty(t => t.Status, ApprovalStatus.Expired)
                .SetProperty(t => t.DecidedBy, GateActor)
                .SetProperty(t => t.DecidedAt, now), cancellationToken);
        if (changed == 1)
        {
            await RecordAfterTheFactAsync(task, "approval_expired",
                new { taskId = task.Id, task.ExpiresAt }, cancellationToken);
        }

        return changed == 1;
    }

    private async Task<ApprovalOutcome> RejectByGateAsync(ApprovalTask task, string reason, CancellationToken cancellationToken)
    {
        if (await DecideAsync(task.Id, ApprovalStatus.Rejected, new Approver(GateActor, GateActor), reason, cancellationToken))
        {
            await RecordAfterTheFactAsync(task, "approval_rejected",
                new { taskId = task.Id, rejectedBy = GateActor, comment = reason }, cancellationToken);
        }

        return new ApprovalOutcome(false, ApprovalStatus.Rejected, reason);
    }

    private async Task<ApprovalOutcome> AlreadyDecidedAsync(Guid id, CancellationToken cancellationToken)
    {
        var status = (await FindAsync(id, cancellationToken))?.Status;
        return new ApprovalOutcome(false, status,
            $"Someone else decided this task first. It is now {Describe(status ?? ApprovalStatus.Pending)}.");
    }

    private Task RecordAsync(ApprovalTask task, string eventType, object payload, CancellationToken cancellationToken) =>
        ledger.AppendAsync(
            new NewEvidenceEvent(eventType, task.AgentId, task.Tool, task.PolicyVersion, payload), cancellationToken);

    // For rejections and expiries: nothing is created either way, so a ledger failure is
    // logged loudly but does not undo the safe outcome.
    private async Task RecordAfterTheFactAsync(
        ApprovalTask task, string eventType, object payload, CancellationToken cancellationToken)
    {
        try
        {
            await RecordAsync(task, eventType, payload, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogCritical(error, "{EventType} for task {TaskId} could not be recorded", eventType, task.Id);
        }
    }

    private static string Describe(ApprovalStatus status) => status switch
    {
        ApprovalStatus.ExecutionFailed => "approved, but execution failed",
        _ => status.ToString().ToLowerInvariant(),
    };
}
