namespace Gate.Erp;

public sealed record Vendor(
    string Reference,
    string Name,
    string? City,
    string? Country,
    string? Email,
    IReadOnlyList<string> BankAccountNumbers);

public sealed record VendorBill(
    string Number,
    string? VendorInvoiceNumber,
    string? VendorReference,
    string VendorName,
    DateOnly? InvoiceDate,
    DateOnly? DueDate,
    decimal TotalAmount,
    decimal AmountDue,
    string Currency,
    string PaymentStatus);

public sealed record PurchaseOrder(
    string Number,
    string? VendorQuoteReference,
    string? VendorReference,
    string VendorName,
    DateOnly? OrderDate,
    decimal TotalAmount,
    string Currency,
    string InvoiceStatus);

/// <param name="Truncated">True when more records exist than were returned.</param>
public sealed record Page<T>(IReadOnlyList<T> Items, bool Truncated);
