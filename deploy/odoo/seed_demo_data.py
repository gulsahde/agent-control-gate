"""Create fictional vendors, purchase orders and posted vendor bills in Odoo.

Runs inside `odoo shell`, which provides `env`. Safe to run again: existing
records are matched by reference and left unchanged. See deploy/README.md.
"""

from datetime import timedelta

from odoo import Command, fields

# Bank code 00000000 is not assigned to any bank, so these IBANs pass the
# checksum but can never point to a real account.
UNASSIGNED_BANK_CODE = "00000000"

VENDORS = [
    ("AGC-V001", "Nordlicht Buerobedarf GmbH", "Hamburg", 1),
    ("AGC-V002", "Isarwerk IT Services GmbH", "Muenchen", 2),
    ("AGC-V003", "Elbtal Logistik GmbH", "Dresden", 3),
    ("AGC-V004", "Rheingold Maschinenbau GmbH", "Koeln", 4),
    ("AGC-V005", "Spreeblick Marketing GmbH", "Berlin", 5),
]

# (vendor ref, bill ref, description, net amount, days until due)
# Gross totals cover all three planned approval bands: below 5,000 EUR,
# 5,000 to 50,000 EUR and above 50,000 EUR.
BILLS = [
    ("AGC-V001", "NB-2026-0101", "Office supplies", 1000, 3),
    ("AGC-V001", "NB-2026-0102", "Desks and chairs", 4000, 12),
    ("AGC-V002", "IW-7781", "IT support, quarterly", 10000, 5),
    ("AGC-V003", "EL-55020", "Freight services", 3500, 1),
    ("AGC-V003", "EL-55031", "Warehousing", 16000, 20),
    ("AGC-V004", "RM-900417", "Packaging machine", 55000, 30),
    ("AGC-V005", "SM-318", "Campaign design", 2500, -4),
]

# (vendor ref, vendor's quote reference, description, net amount)
# Most match a bill above; AGC-Q-005 has not been invoiced yet.
PURCHASE_ORDERS = [
    ("AGC-V001", "AGC-Q-001", "Desks and chairs", 4000),
    ("AGC-V002", "AGC-Q-002", "IT support, quarterly", 10000),
    ("AGC-V003", "AGC-Q-003", "Warehousing", 16000),
    ("AGC-V004", "AGC-Q-004", "Packaging machine", 55000),
    ("AGC-V005", "AGC-Q-005", "Trade fair stand", 8000),
]


def fictional_iban(account_number):
    bban = f"{UNASSIGNED_BANK_CODE}{account_number:010d}"
    # ISO 13616: "DE00" is moved to the end and written as digits (D=13, E=14).
    check = 98 - int(bban + "131400") % 97
    return f"DE{check:02d}{bban}"


company = env.company
if company.currency_id.name != "EUR" or company.country_id.code != "DE":
    raise SystemExit("Expected a German company in EUR, nothing was created.")

today = fields.Date.context_today(env.user)
purchase_tax = company.account_purchase_tax_id
vendors = {}
created_vendors = created_bills = created_orders = 0

for ref, name, city, account_number in VENDORS:
    vendor = env["res.partner"].search([("ref", "=", ref)])
    if not vendor:
        vendor = env["res.partner"].create(
            {
                "ref": ref,
                "name": name,
                "city": city,
                "country_id": env.ref("base.de").id,
                "email": f"billing@{ref.lower()}.example.com",
                "is_company": True,
                "supplier_rank": 1,
            }
        )
        env["res.partner.bank"].create(
            {"partner_id": vendor.id, "account_number": fictional_iban(account_number)}
        )
        created_vendors += 1
    vendors[ref] = vendor

for vendor_ref, bill_ref, description, net_amount, due_in_days in BILLS:
    vendor = vendors[vendor_ref]
    exists = env["account.move"].search_count(
        [("move_type", "=", "in_invoice"), ("partner_id", "=", vendor.id), ("ref", "=", bill_ref)]
    )
    if exists:
        continue
    bill = env["account.move"].create(
        {
            "move_type": "in_invoice",
            "partner_id": vendor.id,
            "ref": bill_ref,
            "invoice_date": today - timedelta(days=7),
            "invoice_date_due": today + timedelta(days=due_in_days),
            "invoice_line_ids": [
                Command.create(
                    {
                        "name": description,
                        "quantity": 1,
                        "price_unit": net_amount,
                        "tax_ids": [Command.set(purchase_tax.ids)],
                    }
                )
            ],
        }
    )
    bill.action_post()
    created_bills += 1

# Odoo only confirms an order whose lines name a product.
product = env["product.product"].search([("default_code", "=", "AGC-SERVICE")])
if not product:
    product = env["product.product"].create(
        {"name": "Demo purchase item", "default_code": "AGC-SERVICE", "type": "service"}
    )

for vendor_ref, quote_ref, description, net_amount in PURCHASE_ORDERS:
    vendor = vendors[vendor_ref]
    exists = env["purchase.order"].search_count(
        [("partner_id", "=", vendor.id), ("partner_ref", "=", quote_ref)]
    )
    if exists:
        continue
    order = env["purchase.order"].create(
        {
            "partner_id": vendor.id,
            "partner_ref": quote_ref,
            "order_line": [
                Command.create(
                    {
                        "product_id": product.id,
                        "name": description,
                        "product_qty": 1,
                        "price_unit": net_amount,
                        "tax_ids": [Command.set(purchase_tax.ids)],
                        "date_planned": fields.Datetime.now(),
                    }
                )
            ],
        }
    )
    order.button_confirm()
    # With two-step approval enabled the order would stop before "purchase".
    if order.state != "purchase":
        raise SystemExit(f"{quote_ref} was not confirmed (state {order.state}); nothing was saved.")
    created_orders += 1

# One commit at the end: a failed run leaves no partial data behind.
env.cr.commit()
print(f"created: {created_vendors} vendors, {created_orders} purchase orders, {created_bills} bills")

for bill in env["account.move"].search(
    [("move_type", "=", "in_invoice")], order="invoice_date_due"
):
    print(
        f"{bill.ref:13} {bill.partner_id.name:28} {bill.amount_total:>10.2f} "
        f"{bill.currency_id.name} due {bill.invoice_date_due} {bill.state}/{bill.payment_state}"
    )

for order in env["purchase.order"].search([], order="name"):
    print(
        f"{order.name:13} {order.partner_id.name:28} {order.amount_total:>10.2f} "
        f"{order.currency_id.name} ref {order.partner_ref} {order.state}"
    )
