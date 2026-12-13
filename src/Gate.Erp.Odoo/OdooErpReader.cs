using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Gate.Erp.Odoo;

/// <summary>
/// Reads Odoo through its JSON-2 API. The <see cref="HttpClient"/> must already carry the
/// base address (ending in /json/2/), the API key and the database header.
/// </summary>
public sealed class OdooErpReader(HttpClient http) : IErpReader
{
    public const int PageSize = 100;

    public async Task<Vendor?> FindVendorAsync(string reference, CancellationToken cancellationToken)
    {
        var partners = await SearchReadAsync(
            "res.partner",
            [Where("ref", "=", reference), Where("supplier_rank", ">", 0)],
            ["ref", "name", "city", "country_id", "email"],
            order: "id",
            limit: 2,
            cancellationToken);

        if (partners.Count == 0)
        {
            return null;
        }

        // Odoo does not enforce unique references. Guessing which vendor was meant is not safe.
        if (partners.Count > 1)
        {
            throw new ErpException($"More than one vendor has the reference '{reference}'.");
        }

        var partner = partners[0];
        var accounts = await SearchReadAsync(
            "res.partner.bank",
            [Where("partner_id", "=", partner.GetProperty("id").GetInt32())],
            ["account_number"],
            order: "id",
            limit: PageSize,
            cancellationToken);

        return new Vendor(
            reference,
            Text(partner, "name") ?? "",
            Text(partner, "city"),
            LinkName(partner, "country_id"),
            Text(partner, "email"),
            [.. accounts.Select(a => Text(a, "account_number")).OfType<string>()]);
    }

    public async Task<Page<VendorBill>> ListOpenBillsAsync(DateOnly? dueOnOrBefore, CancellationToken cancellationToken)
    {
        List<object[]> domain =
        [
            Where("move_type", "=", "in_invoice"),
            Where("state", "=", "posted"),
            Where("payment_state", "in", new[] { "not_paid", "partial" }),
        ];
        if (dueOnOrBefore is { } limitDate)
        {
            domain.Add(Where("invoice_date_due", "<=", limitDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }

        var rows = await SearchReadAsync(
            "account.move",
            domain,
            ["name", "ref", "partner_id", "invoice_date", "invoice_date_due", "amount_total", "amount_residual", "currency_id", "payment_state"],
            order: "invoice_date_due, id",
            limit: PageSize + 1,
            cancellationToken);
        var vendorReferences = await VendorReferencesAsync(rows, cancellationToken);

        return ToPage(rows, row => new VendorBill(
            Text(row, "name") ?? "",
            Text(row, "ref"),
            vendorReferences.GetValueOrDefault(LinkId(row, "partner_id")),
            LinkName(row, "partner_id") ?? "",
            Date(row, "invoice_date"),
            Date(row, "invoice_date_due"),
            row.GetProperty("amount_total").GetDecimal(),
            row.GetProperty("amount_residual").GetDecimal(),
            LinkName(row, "currency_id") ?? "",
            Text(row, "payment_state") ?? ""));
    }

    public async Task<Page<PurchaseOrder>> ListPurchaseOrdersAsync(string? vendorReference, CancellationToken cancellationToken)
    {
        List<object[]> domain = [Where("state", "=", "purchase")];
        if (vendorReference is not null)
        {
            domain.Add(Where("partner_id.ref", "=", vendorReference));
        }

        var rows = await SearchReadAsync(
            "purchase.order",
            domain,
            ["name", "partner_ref", "partner_id", "date_order", "amount_total", "currency_id", "invoice_status"],
            order: "date_order, id",
            limit: PageSize + 1,
            cancellationToken);
        var vendorReferences = await VendorReferencesAsync(rows, cancellationToken);

        return ToPage(rows, row => new PurchaseOrder(
            Text(row, "name") ?? "",
            Text(row, "partner_ref"),
            vendorReferences.GetValueOrDefault(LinkId(row, "partner_id")),
            LinkName(row, "partner_id") ?? "",
            Date(row, "date_order"),
            row.GetProperty("amount_total").GetDecimal(),
            LinkName(row, "currency_id") ?? "",
            Text(row, "invoice_status") ?? ""));
    }

    private async Task<Dictionary<int, string?>> VendorReferencesAsync(
        IReadOnlyList<JsonElement> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Select(row => LinkId(row, "partner_id")).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var partners = await SearchReadAsync(
            "res.partner", [Where("id", "in", ids)], ["ref"], order: "id", limit: ids.Length, cancellationToken);
        return partners.ToDictionary(p => p.GetProperty("id").GetInt32(), p => Text(p, "ref"));
    }

    private async Task<IReadOnlyList<JsonElement>> SearchReadAsync(
        string model, IReadOnlyList<object[]> domain, string[] fields, string order, int limit,
        CancellationToken cancellationToken)
    {
        try
        {
            // Odoo ignores a chunked body and answers with every record, filters dropped.
            // JsonContent would be sent chunked; StringContent carries a Content-Length.
            using var content = new StringContent(
                JsonSerializer.Serialize(new { domain, fields, order, limit }), Encoding.UTF8, "application/json");
            using var response = await http.PostAsync($"{model}/search_read", content, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new ErpException(
                    "The ERP refused the request.",
                    new HttpRequestException($"HTTP {(int)response.StatusCode} from {model}: {body}"));
            }

            var rows = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            return [.. rows.EnumerateArray()];
        }
        catch (Exception error) when (
            error is HttpRequestException or JsonException or InvalidOperationException
            // HttpClient reports its own timeout as a cancellation the caller did not ask for.
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ErpException("The ERP could not be read.", error);
        }
    }

    private static Page<T> ToPage<T>(IReadOnlyList<JsonElement> rows, Func<JsonElement, T> map) =>
        new([.. rows.Take(PageSize).Select(map)], rows.Count > PageSize);

    private static object[] Where(string field, string op, object value) => [field, op, value];

    // Odoo sends false, not null, for an empty field.
    private static string? Text(JsonElement row, string field) =>
        row.GetProperty(field) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    // Dates arrive as "yyyy-MM-dd", date-times as "yyyy-MM-dd HH:mm:ss".
    private static DateOnly? Date(JsonElement row, string field) =>
        Text(row, field) is { } text
            ? DateOnly.ParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

    // A many-to-one field is [id, "display name"].
    private static int LinkId(JsonElement row, string field) => row.GetProperty(field)[0].GetInt32();

    private static string? LinkName(JsonElement row, string field) =>
        row.GetProperty(field) is { ValueKind: JsonValueKind.Array } link ? link[1].GetString() : null;
}
