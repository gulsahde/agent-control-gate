using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Gate.Erp.Odoo;

/// <summary>
/// One call to Odoo's JSON-2 API, plus helpers for its field formats. The <see cref="HttpClient"/>
/// must already carry the base address (ending in /json/2/), the API key and the database header.
/// </summary>
internal sealed class OdooApi(HttpClient http)
{
    public async Task<IReadOnlyList<JsonElement>> SearchReadAsync(
        string model, IReadOnlyList<object[]> domain, string[] fields, string order, int limit,
        CancellationToken cancellationToken)
    {
        var rows = await CallAsync(model, "search_read", new { domain, fields, order, limit }, cancellationToken);
        return rows.ValueKind == JsonValueKind.Array
            ? [.. rows.EnumerateArray()]
            : throw new ErpException("The ERP gave an unexpected answer.");
    }

    public async Task<JsonElement> CallAsync(string model, string method, object body, CancellationToken cancellationToken)
    {
        try
        {
            // Odoo ignores a chunked body and answers with every record, filters dropped.
            // JsonContent would be sent chunked; StringContent carries a Content-Length.
            using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var response = await http.PostAsync($"{model}/{method}", content, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var text = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new ErpException(
                    "The ERP refused the request.",
                    new HttpRequestException($"HTTP {(int)response.StatusCode} from {model}/{method}: {text}"));
            }

            return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        }
        catch (Exception error) when (
            error is HttpRequestException or JsonException or InvalidOperationException
            // HttpClient reports its own timeout as a cancellation the caller did not ask for.
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ErpException("The ERP could not be reached or gave an unexpected answer.", error);
        }
    }

    public static object[] Where(string field, string op, object value) => [field, op, value];

    public static string DateText(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // Odoo sends false, not null, for an empty field.
    public static string? Text(JsonElement row, string field) =>
        row.GetProperty(field) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    // Dates arrive as "yyyy-MM-dd", date-times as "yyyy-MM-dd HH:mm:ss".
    public static DateOnly? Date(JsonElement row, string field) =>
        Text(row, field) is { } text
            ? DateOnly.ParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

    // A many-to-one field is [id, "display name"].
    public static int LinkId(JsonElement row, string field) => row.GetProperty(field)[0].GetInt32();

    public static string? LinkName(JsonElement row, string field) =>
        row.GetProperty(field) is { ValueKind: JsonValueKind.Array } link ? link[1].GetString() : null;
}
