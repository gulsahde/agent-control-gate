using System.ComponentModel;
using Gate.Erp;
using Gate.Evidence;
using Gate.Policies;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Gate.Api.Tools;

/// <summary>Until agents authenticate, every request is recorded under one configured agent id.</summary>
public sealed record AgentIdentity(string AgentId);

[McpServerToolType]
public sealed class ErpWriteTools(
    IErpWriter erp,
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
        + "Otherwise nothing is created and the result says who must approve.")]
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
        decimal? gross = problem is null ? GrossAmount(request.NetAmount, request.VatRate) : null;
        var decision = gross is { } amount
            ? approvalMatrix.Evaluate(amount, request.Currency)
            : new Decision(Outcome.Deny, null, problem!);

        // No decision acts before it is recorded. If the ledger is down, nothing happens.
        var recorded = await RecordAsync(
            "decision",
            new { request, grossAmount = gross, outcome = decision.Outcome.ToString(), decision.Approver, decision.Reason },
            "The decision could not be recorded, so nothing was done.",
            cancellationToken);

        if (decision.Outcome == Outcome.Deny)
        {
            return new RegisterBillResult("denied", decision.Reason, null, gross, null, recorded.Id);
        }

        if (decision.Outcome == Outcome.RequireApproval)
        {
            return new RegisterBillResult("approval_required",
                decision.Reason + " Nothing was created in the ERP.", decision.Approver, gross, null, recorded.Id);
        }

        return await CreateDraftAsync(request, gross!.Value, recorded.Id, decision.Reason, cancellationToken);
    }

    private async Task<RegisterBillResult> CreateDraftAsync(
        BillRequest request, decimal gross, long decisionId, string reason, CancellationToken cancellationToken)
    {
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
            await RecordAsync("erp_write_failed", new { decisionId, error = error.Message },
                "The ERP write failed, and the failure could not be recorded.", cancellationToken);
            throw new McpException(error.Message);
        }

        // The decision was made on the gate's gross amount. The ERP must have booked the same one.
        if (created.TotalAmount != gross)
        {
            await RecordAsync("erp_amount_mismatch",
                new { decisionId, created.ErpId, grossAmount = gross, erpTotalAmount = created.TotalAmount },
                $"Draft bill {created.ErpId} has a different total, and this could not be recorded.",
                cancellationToken);
            throw new McpException(FormattableString.Invariant(
                $"The ERP computed a total of {created.TotalAmount} instead of {gross} for draft bill {created.ErpId}. ")
                + "A person must check this bill.");
        }

        var done = await RecordAsync("erp_write_succeeded",
            new { decisionId, created.ErpId, erpTotalAmount = created.TotalAmount, created.State },
            $"Draft bill {created.ErpId} was created, but this could not be recorded.",
            cancellationToken);
        return new RegisterBillResult("created_as_draft",
            reason + " The bill was created as a draft.", null, gross, created.ErpId, done.Id);
    }

    private async Task<EvidenceEvent> RecordAsync(
        string eventType, object payload, string failureMessage, CancellationToken cancellationToken)
    {
        try
        {
            return await ledger.AppendAsync(
                new NewEvidenceEvent(eventType, agent.AgentId, RegisterVendorBill, approvalMatrix.Version, payload),
                cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogCritical(error, "Evidence ledger write failed for {EventType}", eventType);
            throw new McpException(failureMessage);
        }
    }

    // Odoo rounds VAT half away from zero (0.285 → 0.29). decimal.Round's default would give 0.28.
    internal static decimal GrossAmount(decimal netAmount, int vatRate) =>
        netAmount + decimal.Round(netAmount * vatRate / 100m, 2, MidpointRounding.AwayFromZero);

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

public sealed record BillRequest(
    string VendorReference, string VendorInvoiceNumber, DateOnly InvoiceDate, DateOnly? DueDate,
    string Description, decimal NetAmount, int VatRate, string Currency);

/// <param name="Status">created_as_draft, approval_required or denied.</param>
/// <param name="GrossAmount">Computed by the gate. Empty when the request itself was invalid.</param>
/// <param name="ErpBillId">Set only when a draft bill was created.</param>
/// <param name="EvidenceId">The ledger event that records the outcome.</param>
public sealed record RegisterBillResult(
    string Status, string Reason, string? Approver, decimal? GrossAmount, int? ErpBillId, long EvidenceId);
