"""Sends four fixed vendor bills to the gate, the way an agent would.

The demo shows each outcome of the gate once: created as a draft, sent to a manager,
sent to a finance director, and denied. It uses the same MCP endpoint as the agent
and has no ERP credentials either.

    .venv\\Scripts\\python demo_bills.py              send the four bills
    .venv\\Scripts\\python demo_bills.py status ID    show one approval task
"""

import asyncio
import json
import os
import sys
from datetime import date, datetime

from mcp import ClientSession
from mcp.client.streamable_http import streamable_http_client

GATE_URL = os.environ.get("GATE_URL", "http://localhost:5100/mcp")
SCREEN_URL = GATE_URL.removesuffix("/mcp") + "/approvals"


def demo_bills(run: str, today: date) -> list[tuple[str, dict]]:
    """Four bills with invoice numbers that are new for every run."""
    def bill(number: int, description: str, net: float, vat: int) -> dict:
        return {
            "vendorReference": "AGC-V001",
            "vendorInvoiceNumber": f"DEMO-{run}-{number}",
            "invoiceDate": today.isoformat(),
            "description": description,
            "netAmount": net,
            "vatRate": vat,
            "currency": "EUR",
        }

    return [
        ("small bill", bill(1, "Printer toner", 840.00, 19)),
        ("needs a manager", bill(2, "Desk chairs", 4201.68, 19)),
        ("needs a finance director", bill(3, "Server racks", 50000.00, 19)),
        ("VAT rate that does not exist", bill(4, "Coffee", 120.00, 16)),
    ]


async def call(tool: str, arguments: dict) -> dict:
    async with streamable_http_client(GATE_URL) as (read, write, *_):
        async with ClientSession(read, write) as session:
            await session.initialize()
            result = await session.call_tool(tool, arguments)
    if result.is_error:
        return {"status": "error", "reason": result.content[0].text}
    return result.structured_content


async def send_bills() -> None:
    run = datetime.now().strftime("%m%d%H%M")
    for label, bill in demo_bills(run, date.today()):
        result = await call("register_vendor_bill", bill)
        print(f"{bill['vendorInvoiceNumber']}  {label}")
        print(f"  status: {result['status']}")
        print(f"  reason: {result.get('reason')}")
        if result.get("erpBillId"):
            print(f"  Odoo draft bill: {result['erpBillId']}")
        if result.get("approvalTaskId"):
            print(f"  approve here: {SCREEN_URL}/{result['approvalTaskId']}")
        print()


async def show_status(task_id: str) -> None:
    print(json.dumps(await call("get_approval_status", {"approvalTaskId": task_id}), indent=2))


def main() -> int:
    if len(sys.argv) == 3 and sys.argv[1] == "status":
        asyncio.run(show_status(sys.argv[2]))
    elif len(sys.argv) == 1:
        asyncio.run(send_bills())
    else:
        print(__doc__)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
