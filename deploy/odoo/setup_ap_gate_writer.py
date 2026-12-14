"""Create the Odoo account the gate uses to write draft bills, and print a new API key for it.

Runs inside `odoo shell`, which provides `env`. Use create_ap_gate_writer_key.py, which
stores the key without showing it.
"""

from datetime import timedelta

from odoo import Command, fields

LOGIN = "ap-gate-writer"
KEY_NAME = "agent-control-gate-writer"

# The standard Billing group: it can create bills. It can also create payments, which the
# gate never does (see docs/adr/0008). It cannot change vendor bank accounts.
GROUP = env.ref("account.group_account_invoice")

user = env["res.users"].search([("login", "=", LOGIN)])
if not user:
    # No password is set, so the account cannot sign in through the web page.
    user = env["res.users"].with_context(no_reset_password=True).create(
        {"name": "AP Gate writer (service account)", "login": LOGIN, "group_ids": [Command.set(GROUP.ids)]}
    )

# Stop if the account has more rights than expected. A bank account change is the classic
# payment fraud, so that right in particular must stay with people.
bank = env["res.partner.bank"].with_user(user)
for operation in ("create", "write", "unlink"):
    if bank.has_access(operation):
        raise SystemExit(f"{LOGIN} can {operation} bank accounts; no key was created.")
if user.has_group("account.group_account_manager") or user.has_group("base.group_system"):
    raise SystemExit(f"{LOGIN} is an accounting or system administrator; no key was created.")

# Only one valid key at a time: running this again rotates the key.
env["res.users.apikeys"].search([("user_id", "=", user.id), ("name", "=", KEY_NAME)])._remove()
key = env["res.users.apikeys"].with_user(user).sudo()._generate(
    "rpc", KEY_NAME, fields.Datetime.now() + timedelta(days=90), readonly=False
)
env.cr.commit()
print(f"ODOO_WRITE_API_KEY={key}")
