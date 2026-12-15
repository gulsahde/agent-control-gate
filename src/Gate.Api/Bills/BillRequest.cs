namespace Gate.Api.Bills;

/// <summary>
/// A vendor bill as the agent asked for it. It is stored as JSON in an approval task, and the
/// stored copy is what the gate executes after approval.
/// </summary>
public sealed record BillRequest(
    string VendorReference, string VendorInvoiceNumber, DateOnly InvoiceDate, DateOnly? DueDate,
    string Description, decimal NetAmount, int VatRate, string Currency)
{
    // Odoo rounds VAT half away from zero (0.285 → 0.29). decimal.Round's default would give 0.28.
    public decimal GrossAmount() => NetAmount + decimal.Round(NetAmount * VatRate / 100m, 2, MidpointRounding.AwayFromZero);
}
