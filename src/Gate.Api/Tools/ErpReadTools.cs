using System.ComponentModel;
using Gate.Erp;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Gate.Api.Tools;

[McpServerToolType]
public sealed class ErpReadTools(IErpReader erp, TimeProvider clock, ILogger<ErpReadTools> logger)
{
    private const int MaxDueWithinDays = 365;

    [McpServerTool(Name = "get_vendor", ReadOnly = true, UseStructuredContent = true)]
    [Description("Get one vendor by its reference, for example AGC-V001. Bank account numbers are masked.")]
    public async Task<VendorResult> GetVendorAsync(
        [Description("The vendor reference.")] string vendorReference,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vendorReference))
        {
            throw new McpException("vendorReference is required.");
        }

        var vendor = await ReadAsync(() => erp.FindVendorAsync(vendorReference.Trim(), cancellationToken))
            ?? throw new McpException($"No vendor has the reference '{vendorReference}'.");

        // The agent never needs a full account number, so it does not get one.
        return new VendorResult(
            vendor.Reference, vendor.Name, vendor.City, vendor.Country, vendor.Email,
            [.. vendor.BankAccountNumbers.Select(Mask)]);
    }

    [McpServerTool(Name = "list_open_bills", ReadOnly = true, UseStructuredContent = true)]
    [Description("List posted vendor bills that are not fully paid, earliest due date first. "
        + "The result contains today's date and the days until each bill is due (negative means overdue).")]
    public async Task<OpenBillsResult> ListOpenBillsAsync(
        [Description("Only bills due within this many days from today, including overdue ones. Omit for all open bills.")]
        int? dueWithinDays = null,
        CancellationToken cancellationToken = default)
    {
        if (dueWithinDays is < 0 or > MaxDueWithinDays)
        {
            throw new McpException($"dueWithinDays must be between 0 and {MaxDueWithinDays}.");
        }

        // Date arithmetic happens here, not in the model.
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        DateOnly? dueOnOrBefore = dueWithinDays is { } days ? today.AddDays(days) : null;
        var page = await ReadAsync(() => erp.ListOpenBillsAsync(dueOnOrBefore, cancellationToken));

        return new OpenBillsResult(
            today,
            [.. page.Items.Select(bill => new OpenBill(bill, bill.DueDate?.DayNumber - today.DayNumber))],
            page.Truncated);
    }

    [McpServerTool(Name = "list_purchase_orders", ReadOnly = true, UseStructuredContent = true)]
    [Description("List confirmed purchase orders, oldest first.")]
    public async Task<PurchaseOrdersResult> ListPurchaseOrdersAsync(
        [Description("Only orders of this vendor reference, for example AGC-V001. Omit for all vendors.")]
        string? vendorReference = null,
        CancellationToken cancellationToken = default)
    {
        var reference = string.IsNullOrWhiteSpace(vendorReference) ? null : vendorReference.Trim();
        var page = await ReadAsync(() => erp.ListPurchaseOrdersAsync(reference, cancellationToken));
        return new PurchaseOrdersResult(page.Items, page.Truncated);
    }

    private async Task<T> ReadAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (ErpException error)
        {
            logger.LogError(error, "ERP read failed");
            throw new McpException(error.Message);
        }
    }

    private static string Mask(string accountNumber)
    {
        // Odoo stores IBANs grouped with spaces.
        var compact = accountNumber.Replace(" ", "");
        return compact.Length <= 4 ? "****" : "****" + compact[^4..];
    }
}

public sealed record VendorResult(
    string Reference, string Name, string? City, string? Country, string? Email,
    IReadOnlyList<string> MaskedBankAccounts);

public sealed record OpenBill(VendorBill Bill, int? DaysUntilDue);

public sealed record OpenBillsResult(DateOnly Today, IReadOnlyList<OpenBill> Bills, bool Truncated);

public sealed record PurchaseOrdersResult(IReadOnlyList<PurchaseOrder> Orders, bool Truncated);
