"""Check that the ap-agent API key can read vendors but cannot write.

Usage, from the deploy folder: python odoo/check_ap_agent.py
Exits with a non-zero code if either check fails.
"""

import json
import sys
import urllib.error
import urllib.request
from pathlib import Path

ENV_FILE = Path(__file__).resolve().parent.parent / ".env"
BASE_URL = "http://localhost:8069/json/2"
DATABASE = "agc_dev"


def read_api_key():
    for line in ENV_FILE.read_text(encoding="utf-8").splitlines():
        name, _, value = line.partition("=")
        if name == "ODOO_API_KEY" and value:
            return value
    sys.exit("ODOO_API_KEY is missing. Run: python odoo/create_ap_agent_key.py")


def call(api_key, model, method, arguments):
    """Return (HTTP status, decoded JSON body) of one Odoo JSON-2 call."""
    request = urllib.request.Request(
        f"{BASE_URL}/{model}/{method}",
        data=json.dumps(arguments).encode(),
        headers={
            "Authorization": f"bearer {api_key}",
            "Content-Type": "application/json",
            "X-Odoo-Database": DATABASE,
        },
    )
    try:
        with urllib.request.urlopen(request, timeout=10) as response:
            return response.status, json.load(response)
    except urllib.error.HTTPError as error:
        return error.code, json.load(error)


def main():
    api_key = read_api_key()

    status, vendors = call(
        api_key,
        "res.partner",
        "search_read",
        {"domain": [["supplier_rank", ">", 0]], "fields": ["ref", "name"], "order": "ref"},
    )
    if status != 200 or not vendors:
        sys.exit(f"FAIL: could not read vendors (HTTP {status}): {vendors}")
    print(f"OK: read {len(vendors)} vendors")
    for vendor in vendors:
        print(f"  {vendor['ref']}  {vendor['name']}")

    status, body = call(
        api_key, "res.partner", "create", {"vals_list": [{"name": "Must not be created"}]}
    )
    if status != 403:
        sys.exit(f"FAIL: expected the write to be refused with 403, got {status}: {body}")
    print(f"OK: write refused (HTTP {status}): {body.get('message', '').splitlines()[0]}")


if __name__ == "__main__":
    main()
