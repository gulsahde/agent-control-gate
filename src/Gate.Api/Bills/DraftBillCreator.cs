using Gate.Api.Tools;
using Gate.Approvals;
using Gate.Erp;
using Gate.Evidence;
using Gate.Policies;

namespace Gate.Api.Bills;

/// <summary>
/// Creates a draft bill that is already allowed, and records the result. Used for bills below
/// the approval limit and, after approval, by <see cref="VendorBillExecutor"/>.
/// The caller must have recorded the decision first.
/// </summary>
public sealed class DraftBillCreator(
    IErpWriter erp, IEvidenceLedger ledger, ApprovalMatrix policy, ILogger<DraftBillCreator> logger)
{
    public async Task<ExecutionResult> CreateAsync(
        BillRequest request, long decisionId, string agentId, CancellationToken cancellationToken)
    {
        var gross = request.GrossAmount();
        CreatedBill created;
        try
        {
            created = await erp.CreateDraftBillAsync(
                new DraftBill(request.VendorReference, request.VendorInvoiceNumber, request.InvoiceDate,
                    request.DueDate, request.Description, request.NetAmount, request.VatRate, request.Currency),
                cancellationToken);
        }
        catch (ErpException error)
        {
            logger.LogError(error, "ERP write failed after decision {DecisionId}", decisionId);
            await TryRecordAsync(agentId, "erp_write_failed", new { decisionId, error = error.Message }, cancellationToken);
            return new ExecutionResult(false, null, error.Message);
        }

        // The decision was made on the gate's gross amount. The ERP must have booked the same one.
        if (created.TotalAmount != gross)
        {
            await TryRecordAsync(agentId, "erp_amount_mismatch",
                new { decisionId, created.ErpId, grossAmount = gross, erpTotalAmount = created.TotalAmount },
                cancellationToken);
            return new ExecutionResult(false, created.ErpId, FormattableString.Invariant(
                $"The ERP computed a total of {created.TotalAmount} instead of {gross} for draft bill {created.ErpId}. ")
                + "A person must check this bill.");
        }

        var recorded = await TryRecordAsync(agentId, "erp_write_succeeded",
            new { decisionId, created.ErpId, erpTotalAmount = created.TotalAmount, created.State }, cancellationToken);
        return recorded
            ? new ExecutionResult(true, created.ErpId, $"Draft bill {created.ErpId} was created.")
            : new ExecutionResult(false, created.ErpId,
                $"Draft bill {created.ErpId} was created, but this could not be recorded. A person must check it.");
    }

    // The ERP has already acted, so a ledger failure here cannot stop anything. It must be loud.
    private async Task<bool> TryRecordAsync(
        string agentId, string eventType, object payload, CancellationToken cancellationToken)
    {
        try
        {
            await ledger.AppendAsync(
                new NewEvidenceEvent(eventType, agentId, ErpWriteTools.RegisterVendorBill, policy.Version, payload),
                cancellationToken);
            return true;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogCritical(error, "Evidence ledger write failed for {EventType}", eventType);
            return false;
        }
    }
}
