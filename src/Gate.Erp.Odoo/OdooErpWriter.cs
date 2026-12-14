using System.Text.Json;
using static Gate.Erp.Odoo.OdooApi;

namespace Gate.Erp.Odoo;

/// <param name="PurchaseTaxNames">Odoo tax name per VAT rate, for example 19 → "19% I".
/// Names differ between charts of accounts, so they are configuration, not code.</param>
public sealed record OdooWriterOptions(IReadOnlyDictionary<int, string> PurchaseTaxNames);

/// <summary>
/// Writes to Odoo with the gate's own write key. It only ever creates draft vendor bills;
/// it has no method to post, pay or change anything else.
/// </summary>
public sealed class OdooErpWriter(HttpClient http, OdooWriterOptions options) : IErpWriter
{
    private readonly OdooApi _odoo = new(http);

    public async Task<CreatedBill> CreateDraftBillAsync(DraftBill bill, CancellationToken cancellationToken)
    {
        var vendorId = await SingleIdAsync(
            "res.partner",
            [Where("ref", "=", bill.VendorReference), Where("supplier_rank", ">", 0)],
            $"vendor with the reference '{bill.VendorReference}'",
            cancellationToken);
        var currencyId = await SingleIdAsync(
            "res.currency", [Where("name", "=", bill.Currency)], $"currency {bill.Currency}", cancellationToken);
        int[] taxIds = bill.VatRate == 0 ? [] : [await PurchaseTaxIdAsync(bill.VatRate, cancellationToken)];

        var values = new Dictionary<string, object?>
        {
            ["move_type"] = "in_invoice",
            ["partner_id"] = vendorId,
            ["ref"] = bill.VendorInvoiceNumber,
            ["invoice_date"] = DateText(bill.InvoiceDate),
            ["currency_id"] = currencyId,
            // [0, 0, values] creates a line; [6, 0, ids] sets the taxes of the line.
            ["invoice_line_ids"] = new object[]
            {
                new object[]
                {
                    0, 0, new Dictionary<string, object>
                    {
                        ["name"] = bill.Description,
                        ["quantity"] = 1,
                        ["price_unit"] = bill.NetAmount,
                        ["tax_ids"] = new object[] { new object[] { 6, 0, taxIds } },
                    },
                },
            },
        };
        if (bill.DueDate is { } dueDate)
        {
            values["invoice_date_due"] = DateText(dueDate);
        }

        var created = await _odoo.CallAsync("account.move", "create", new { vals_list = new[] { values } }, cancellationToken);
        var id = created.ValueKind == JsonValueKind.Array && created.GetArrayLength() == 1
            ? created[0].GetInt32()
            : throw new ErpException("The ERP did not confirm the new bill.");

        // Read back what Odoo stored: the gate compares the total with the amount it judged.
        var rows = await _odoo.SearchReadAsync(
            "account.move", [Where("id", "=", id)], ["amount_total", "state"], order: "id", limit: 1, cancellationToken);
        if (rows.Count != 1)
        {
            throw new ErpException("The ERP did not return the new bill.");
        }

        return new CreatedBill(id, rows[0].GetProperty("amount_total").GetDecimal(), Text(rows[0], "state") ?? "");
    }

    private async Task<int> PurchaseTaxIdAsync(int vatRate, CancellationToken cancellationToken)
    {
        if (!options.PurchaseTaxNames.TryGetValue(vatRate, out var name))
        {
            throw new ErpException($"No purchase tax is configured for {vatRate}% VAT.");
        }

        return await SingleIdAsync(
            "account.tax",
            [Where("name", "=", name), Where("type_tax_use", "=", "purchase"), Where("amount", "=", vatRate)],
            $"purchase tax '{name}' with {vatRate}%",
            cancellationToken);
    }

    // None or more than one match is an error: guessing which record was meant is not safe.
    private async Task<int> SingleIdAsync(
        string model, IReadOnlyList<object[]> domain, string what, CancellationToken cancellationToken)
    {
        var rows = await _odoo.SearchReadAsync(model, domain, ["id"], order: "id", limit: 2, cancellationToken);
        return rows.Count switch
        {
            1 => rows[0].GetProperty("id").GetInt32(),
            0 => throw new ErpException($"The ERP has no {what}."),
            _ => throw new ErpException($"The ERP has more than one {what}."),
        };
    }
}
