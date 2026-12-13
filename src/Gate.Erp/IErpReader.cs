namespace Gate.Erp;

/// <summary>Read access to the ERP. Implementations throw <see cref="ErpException"/> on any failure.</summary>
public interface IErpReader
{
    Task<Vendor?> FindVendorAsync(string reference, CancellationToken cancellationToken);

    Task<Page<VendorBill>> ListOpenBillsAsync(DateOnly? dueOnOrBefore, CancellationToken cancellationToken);

    Task<Page<PurchaseOrder>> ListPurchaseOrdersAsync(string? vendorReference, CancellationToken cancellationToken);
}
