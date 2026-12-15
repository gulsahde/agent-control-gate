from datetime import date

from demo_bills import demo_bills


def test_each_run_gets_new_invoice_numbers():
    first = [bill["vendorInvoiceNumber"] for _, bill in demo_bills("12151351", date(2026, 12, 15))]
    second = [bill["vendorInvoiceNumber"] for _, bill in demo_bills("12151352", date(2026, 12, 15))]

    assert len(set(first)) == 4
    assert not set(first) & set(second)


def test_bills_are_dated_today_so_the_gate_accepts_them():
    bills = demo_bills("run", date(2026, 12, 15))

    assert {bill["invoiceDate"] for _, bill in bills} == {"2026-12-15"}
