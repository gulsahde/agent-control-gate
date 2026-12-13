using System.Net;
using System.Text;
using System.Text.Json;
using Gate.Erp;
using Gate.Erp.Odoo;

namespace Gate.Api.Tests;

public class OdooErpReaderTests
{
    [Fact]
    public async Task Maps_bills_and_treats_false_as_empty()
    {
        var (reader, requests) = Create(
            """
            [{"id":1,"name":"BILL/1","ref":false,"partner_id":[7,"Acme"],"invoice_date":"2026-12-01",
              "invoice_date_due":false,"amount_total":1190.0,"amount_residual":190.5,
              "currency_id":[1,"EUR"],"payment_state":"partial"}]
            """,
            """[{"id":7,"ref":"AGC-V001"}]""");

        var page = await reader.ListOpenBillsAsync(new DateOnly(2026, 12, 20), CancellationToken.None);

        var bill = Assert.Single(page.Items);
        Assert.Null(bill.VendorInvoiceNumber);
        Assert.Null(bill.DueDate);
        Assert.Equal("AGC-V001", bill.VendorReference);
        Assert.Equal(190.5m, bill.AmountDue);
        Assert.False(page.Truncated);
        using var request = JsonDocument.Parse(requests[0]);
        var domain = request.RootElement.GetProperty("domain").EnumerateArray()
            .Select(term => $"{term[0]} {term[1]} {term[2]}")
            .ToList();
        Assert.Contains("state = posted", domain);
        Assert.Contains("invoice_date_due <= 2026-12-20", domain);
    }

    // Odoo silently drops the filters of a request body sent without a length.
    [Fact]
    public async Task Sends_the_request_body_with_a_length()
    {
        long? length = null;
        var reader = Create(new StubHandler(
            _ => Respond(HttpStatusCode.OK, "[]"),
            request => length = request.Content!.Headers.ContentLength));

        await reader.ListOpenBillsAsync(null, CancellationToken.None);

        Assert.True(length > 0);
    }

    [Fact]
    public async Task Says_when_the_list_is_cut_off()
    {
        var row = """
            {"id":1,"name":"P1","partner_ref":false,"partner_id":[7,"Acme"],"date_order":"2026-12-01 10:00:00",
             "amount_total":1.0,"currency_id":[1,"EUR"],"invoice_status":"no"}
            """;
        var rows = "[" + string.Join(",", Enumerable.Repeat(row, OdooErpReader.PageSize + 1)) + "]";
        var (reader, _) = Create(rows, """[{"id":7,"ref":false}]""");

        var page = await reader.ListPurchaseOrdersAsync(null, CancellationToken.None);

        Assert.Equal(OdooErpReader.PageSize, page.Items.Count);
        Assert.True(page.Truncated);
    }

    [Fact]
    public async Task Refuses_to_guess_between_two_vendors_with_one_reference()
    {
        var (reader, _) = Create("""[{"id":1},{"id":2}]""");

        await Assert.ThrowsAsync<ErpException>(() => reader.FindVendorAsync("AGC-V001", CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, """{"message":"secret detail"}""")]
    [InlineData(HttpStatusCode.OK, "<html>not json</html>")]
    [InlineData(HttpStatusCode.OK, """{"unexpected":"object"}""")]
    public async Task Turns_a_bad_answer_into_an_ErpException(HttpStatusCode status, string body)
    {
        var reader = Create(new StubHandler(_ => Respond(status, body)));

        var error = await Assert.ThrowsAsync<ErpException>(
            () => reader.ListOpenBillsAsync(null, CancellationToken.None));

        Assert.DoesNotContain("secret detail", error.Message);
    }

    [Fact]
    public async Task Turns_a_timeout_into_an_ErpException()
    {
        var reader = Create(new StubHandler(_ => throw new TaskCanceledException()));

        await Assert.ThrowsAsync<ErpException>(() => reader.ListOpenBillsAsync(null, CancellationToken.None));
    }

    private static (OdooErpReader Reader, List<string> Requests) Create(params string[] responses)
    {
        var queue = new Queue<string>(responses);
        var requests = new List<string>();
        var handler = new StubHandler(body =>
        {
            requests.Add(body);
            return Respond(HttpStatusCode.OK, queue.Dequeue());
        });
        return (Create(handler), requests);
    }

    private static OdooErpReader Create(HttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://odoo.test/json/2/") });

    private static HttpResponseMessage Respond(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(
        Func<string, HttpResponseMessage> respond,
        Action<HttpRequestMessage>? inspect = null) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Before the body is read: reading it would buffer it and set the length.
            inspect?.Invoke(request);
            return respond(await request.Content!.ReadAsStringAsync(cancellationToken));
        }
    }
}
