using System.Text.Json;
using Gate.Erp;
using Gate.Erp.Odoo;

namespace Gate.Api.Tests;

public class OdooErpWriterTests
{
    private static readonly DraftBill Bill = new(
        "AGC-V001", "NB-2026-118", new DateOnly(2026, 12, 10), new DateOnly(2027, 1, 9),
        "Office paper", 1000.00m, 19, "EUR");

    private static readonly OdooWriterOptions Options = new(new Dictionary<int, string> { [19] = "19% I" });

    [Fact]
    public async Task Creates_a_draft_vendor_bill_with_the_configured_tax()
    {
        var (handler, requests) = StubHandler.Answering(
            """[{"id":6}]""", """[{"id":1}]""", """[{"id":25}]""", "[8]",
            """[{"id":8,"amount_total":1190.0,"state":"draft"}]""");

        var created = await new OdooErpWriter(handler.Client(), Options).CreateDraftBillAsync(Bill, default);

        Assert.Equal(new CreatedBill(8, 1190.00m, "draft"), created);
        using var create = JsonDocument.Parse(requests[3]);
        var values = create.RootElement.GetProperty("vals_list")[0];
        Assert.Equal("in_invoice", values.GetProperty("move_type").GetString());
        Assert.Equal(6, values.GetProperty("partner_id").GetInt32());
        Assert.Equal("NB-2026-118", values.GetProperty("ref").GetString());
        Assert.Equal("2027-01-09", values.GetProperty("invoice_date_due").GetString());
        var line = values.GetProperty("invoice_line_ids")[0][2];
        Assert.Equal(1000.00m, line.GetProperty("price_unit").GetDecimal());
        Assert.Equal("[[6,0,[25]]]", line.GetProperty("tax_ids").GetRawText());
        // The draft is never posted: no request asks Odoo to post anything.
        Assert.DoesNotContain(requests, r => r.Contains("action_post"));
    }

    [Fact]
    public async Task Sets_no_tax_for_zero_VAT()
    {
        var (handler, requests) = StubHandler.Answering(
            """[{"id":6}]""", """[{"id":1}]""", "[8]", """[{"id":8,"amount_total":1000.0,"state":"draft"}]""");

        await new OdooErpWriter(handler.Client(), Options).CreateDraftBillAsync(Bill with { VatRate = 0 }, default);

        using var create = JsonDocument.Parse(requests[2]);
        var line = create.RootElement.GetProperty("vals_list")[0].GetProperty("invoice_line_ids")[0][2];
        Assert.Equal("[[6,0,[]]]", line.GetProperty("tax_ids").GetRawText());
    }

    [Theory]
    [InlineData("vendor", "[]")]
    [InlineData("vendor", """[{"id":6},{"id":7}]""")]
    public async Task Refuses_to_guess_the_vendor(string what, string partners)
    {
        var (handler, _) = StubHandler.Answering(partners);

        var error = await Assert.ThrowsAsync<ErpException>(
            () => new OdooErpWriter(handler.Client(), Options).CreateDraftBillAsync(Bill, default));

        Assert.Contains(what, error.Message);
    }

    [Fact]
    public async Task Refuses_to_guess_between_two_taxes()
    {
        var (handler, _) = StubHandler.Answering("""[{"id":6}]""", """[{"id":1}]""", """[{"id":25},{"id":5}]""");

        await Assert.ThrowsAsync<ErpException>(
            () => new OdooErpWriter(handler.Client(), Options).CreateDraftBillAsync(Bill, default));
    }

    [Fact]
    public async Task Refuses_a_rate_without_a_configured_tax()
    {
        var (handler, _) = StubHandler.Answering("""[{"id":6}]""", """[{"id":1}]""");

        var error = await Assert.ThrowsAsync<ErpException>(
            () => new OdooErpWriter(handler.Client(), Options).CreateDraftBillAsync(Bill with { VatRate = 7 }, default));

        Assert.Contains("7%", error.Message);
    }
}
