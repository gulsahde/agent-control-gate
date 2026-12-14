namespace Gate.Erp;

/// <summary>
/// Write access to the ERP. Only the gate calls it, and only after a decision was recorded.
/// Implementations throw <see cref="ErpException"/> on any failure.
/// </summary>
public interface IErpWriter
{
    /// <summary>Creates a vendor bill in draft state. A draft is not yet part of the books.</summary>
    Task<CreatedBill> CreateDraftBillAsync(DraftBill bill, CancellationToken cancellationToken);
}

/// <param name="VatRate">Percent: 0, 7 or 19.</param>
public sealed record DraftBill(
    string VendorReference,
    string VendorInvoiceNumber,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    string Description,
    decimal NetAmount,
    int VatRate,
    string Currency);

/// <param name="ErpId">The ERP's record id. Draft bills have no bill number yet.</param>
/// <param name="TotalAmount">The gross total as the ERP computed it.</param>
public sealed record CreatedBill(int ErpId, decimal TotalAmount, string State);
