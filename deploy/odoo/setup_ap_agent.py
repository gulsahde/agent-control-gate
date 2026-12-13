"""Create the read-only Odoo service account and print a new API key for it.

Runs inside `odoo shell`, which provides `env`. Use create_ap_agent_key.py, which
stores the key without showing it.
"""

from datetime import timedelta

from odoo import Command, fields

LOGIN = "ap-agent"
KEY_NAME = "agent-control-gate"

# One standard group: it can read accounting and purchase data but change neither.
GROUP = env.ref("account.group_account_readonly")

user = env["res.users"].search([("login", "=", LOGIN)])
if not user:
    # No password is set, so the account cannot sign in through the web page.
    user = env["res.users"].with_context(no_reset_password=True).create(
        {"name": "AP Agent (service account)", "login": LOGIN, "group_ids": [Command.set(GROUP.ids)]}
    )

# Stop if someone has given the account write access since it was created.
for model in ("res.partner", "res.partner.bank", "account.move", "account.payment", "purchase.order"):
    records = env[model].with_context(active_test=False).search([])
    # Odoo lets every user edit their own contact card; that one record is expected.
    if model == "res.partner":
        records -= user.partner_id
    for operation in ("create", "write", "unlink"):
        allowed = records.with_user(user)._filtered_access(operation)
        # An empty recordset answers for the model as a whole.
        model_wide = env[model].with_user(user).has_access(operation)
        if allowed or (model_wide and not (model == "res.partner" and operation == "write")):
            raise SystemExit(f"{LOGIN} can {operation} {model}; no key was created.")

# Only one valid key at a time: running this again rotates the key.
env["res.users.apikeys"].search([("user_id", "=", user.id), ("name", "=", KEY_NAME)])._remove()
key = env["res.users.apikeys"].with_user(user).sudo()._generate(
    "rpc", KEY_NAME, fields.Datetime.now() + timedelta(days=90), readonly=True
)
env.cr.commit()
print(f"ODOO_API_KEY={key}")
