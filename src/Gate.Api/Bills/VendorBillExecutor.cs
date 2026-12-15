using System.Text.Json;
using Gate.Api.Tools;
using Gate.Approvals;

namespace Gate.Api.Bills;

/// <summary>
/// Executes an approved task: the bill stored in the task, never a new request from the agent.
/// </summary>
public sealed class VendorBillExecutor(DraftBillCreator creator) : IApprovedActionExecutor
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ExecutionResult> ExecuteAsync(ApprovalTask task, CancellationToken cancellationToken)
    {
        if (task.Tool != ErpWriteTools.RegisterVendorBill)
        {
            return new ExecutionResult(false, null, $"The gate cannot execute tasks of '{task.Tool}'.");
        }

        BillRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<BillRequest>(task.RequestJson, Json);
        }
        catch (JsonException)
        {
            request = null;
        }

        if (request is null)
        {
            return new ExecutionResult(false, null, "The stored request cannot be read.");
        }

        // A person approved this amount. The stored request must still give exactly that amount.
        if (request.GrossAmount() != task.GrossAmount)
        {
            return new ExecutionResult(false, null, "The stored request does not give the approved amount.");
        }

        return await creator.CreateAsync(request, task.DecisionEventId, task.AgentId, cancellationToken);
    }
}
