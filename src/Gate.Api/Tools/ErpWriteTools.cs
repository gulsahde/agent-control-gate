using System.ComponentModel;
using System.Text.Json;
using Gate.Api.Bills;
using Gate.Approvals;
using Gate.Evidence;
using Gate.Policies;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Gate.Api.Tools;

/// <summary>Until agents authenticate, every request is recorded under one configured agent id.</summary>
public sealed record AgentIdentity(string AgentId);

[McpServerToolType]
public sealed class ErpWriteTools(
    DraftBillCreator drafts,
    IApprovalService approvals,
    IEvidenceLedger ledger,
    ApprovalMatrix approvalMatrix,
    AgentIdentity agent,
    TimeProvider clock,
    ILogger<ErpWriteTools> logger)
{
    public const string RegisterVendorBill = "register_vendor_bill";

    private const int MaxTextLength = 200;
    private const decimal MaxNetAmount = 1_000_000_000m;
    private static readonly int[] VatRates = [0, 7, 19];

    [McpServerTool(Name = RegisterVendorBill, ReadOnly = false, Destructive = false, Idempotent = false,
        UseStructuredContent = true)]
    [Description("Register one vendor bill. The gate checks it against the approval matrix and records "
        + "the decision. If no approval is needed, the gate creates the bill as a draft in the ERP. "
        + "If approval is needed, the gate opens an approval task and creates the bill only after a "
        + "person approves it. Use get_approval_status to follow the task.")]
    public async Task<RegisterBillResult> RegisterVendorBillAsync(
        [Description("The vendor reference, for example AGC-V001.")] string vendorReference,
        [Description("The bill number printed on the vendor's invoice.")] string vendorInvoiceNumber,
        [Description("The invoice date, yyyy-MM-dd.")] DateOnly invoiceDate,
        [Description("What was bought, in a few words.")] string description,
        [Description("The amount before VAT, with at most two decimals.")] decimal netAmount,
        [Description("The VAT rate in percent: 0, 7 or 19.")] int vatRate,
        [Description("The currency code, for example EUR.")] string currency,
        [Description("The due date, yyyy-MM-dd. Omit to use the ERP's payment terms.")] DateOnly? dueDate = null,
        CancellationToken cancellationToken = default)
    {
        var request = new BillRequest(
            vendorReference.Trim(), vendorInvoiceNumber.Trim(), invoiceDate, dueDate,
            description.Trim(), netAmount, vatRate, currency.Trim().ToUpperInvariant());

        // The gate, not the model, computes the gross amount the rule is applied to.
        var problem = Validate(request);
        decimal? gross = problem is null ? request.GrossAmount() : null;
        var decision = gross is { } amount
            ? approvalMatrix.Evaluate(amount, request.Currency)
            : new Decision(Outcome.Deny, null, problem!);

        // No decision acts before it is recorded. If the ledger is down, nothing happens.
        var recorded = await RecordDecisionAsync(request, gross, decision, cancellationToken);

        switch (decision.Outcome)
        {
            case Outcome.Deny:
                return new RegisterBillResult("denied", decision.Reason, null, gross, null, null, null, recorded.Id);

            case Outcome.RequireApproval:
                var task = await OpenTaskAsync(request, gross!.Value, decision, recorded.Id, cancellationToken);
                return new RegisterBillResult("approval_pending",
                    decision.Reason + " Nothing is created until a person approves.",
                    decision.Approver, gross, null, task.Id, task.ExpiresAt, recorded.Id);

            default:
                var result = await drafts.CreateAsync(request, recorded.Id, agent.AgentId, cancellationToken);
                return result.Succeeded
                    ? new RegisterBillResult("created_as_draft", decision.Reason + " " + result.Message,
                        null, gross, result.ErpId, null, null, recorded.Id)
                    : throw new McpException(result.Message);
        }
    }

    private async Task<EvidenceEvent> RecordDecisionAsync(
        BillRequest request, decimal? gross, Decision decision, CancellationToken cancellationToken)
    {
        try
        {
            return await ledger.AppendAsync(
                new NewEvidenceEvent("decision", agent.AgentId, RegisterVendorBill, approvalMatrix.Version, new
                {
                    request,
                    grossAmount = gross,
                    outcome = decision.Outcome.ToString(),
                    decision.Approver,
                    decision.Reason,
                }),
                cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogCritical(error, "Evidence ledger write failed for a decision");
            throw new McpException("The decision could not be recorded, so nothing was done.");
        }
    }

    private async Task<ApprovalTask> OpenTaskAsync(
        BillRequest request, decimal gross, Decision decision, long decisionId, CancellationToken cancellationToken)
    {
        try
        {
            return await approvals.CreateAsync(
                new NewApprovalTask(RegisterVendorBill, agent.AgentId,
                    JsonSerializer.Serialize(request, VendorBillExecutor.Json),
                    gross, request.Currency, decision.Approver!, decision.Reason, decisionId),
                cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogCritical(error, "Approval task for decision {DecisionId} could not be opened", decisionId);
            throw new McpException("The approval task could not be opened, so nothing was done.");
        }
    }

    private string? Validate(BillRequest request)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        string[] texts = [request.VendorReference, request.VendorInvoiceNumber, request.Description];

        if (texts.Any(string.IsNullOrEmpty))
        {
            return "vendorReference, vendorInvoiceNumber and description are required.";
        }

        if (texts.Any(text => text.Length > MaxTextLength))
        {
            return $"Text fields may have at most {MaxTextLength} characters.";
        }

        if (!VatRates.Contains(request.VatRate))
        {
            return $"vatRate must be 0, 7 or 19, not {request.VatRate}.";
        }

        if (request.NetAmount is <= 0 or > MaxNetAmount)
        {
            return $"netAmount must be greater than zero and at most {MaxNetAmount}.";
        }

        if (decimal.Round(request.NetAmount, 2) != request.NetAmount)
        {
            return "netAmount has more than two decimals.";
        }

        if (request.InvoiceDate > today)
        {
            return $"The invoice date {request.InvoiceDate:yyyy-MM-dd} is in the future.";
        }

        if (request.DueDate < request.InvoiceDate)
        {
            return "The due date is before the invoice date.";
        }

        return null;
    }
}

/// <param name="Status">created_as_draft, approval_pending or denied.</param>
/// <param name="GrossAmount">Computed by the gate. Empty when the request itself was invalid.</param>
/// <param name="ErpBillId">Set only when a draft bill was created.</param>
/// <param name="ApprovalTaskId">Set only when approval is needed. Pass it to get_approval_status.</param>
/// <param name="EvidenceId">The ledger event with the gate's decision.</param>
public sealed record RegisterBillResult(
    string Status, string Reason, string? Approver, decimal? GrossAmount, int? ErpBillId,
    Guid? ApprovalTaskId, DateTimeOffset? ApprovalExpiresAt, long EvidenceId);
