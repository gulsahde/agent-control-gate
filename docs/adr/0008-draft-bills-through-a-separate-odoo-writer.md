# ADR-0008: Draft bills only, through a separate Odoo writer account

- Status: accepted
- Date: 2026-12-14

## Context

`register_vendor_bill` must write to Odoo. The read-only `ap-agent` key (ADR-0002) cannot.
Any write right we add is also what an attacker gets if the key is stolen.

## Decision

- A second service account, `ap-gate-writer`, with the standard Billing group
  (`account.group_account_invoice`) and its own API key (`ODOO_WRITE_API_KEY`, 90 days).
- The read tools keep the read-only key. Read and write use two different `HttpClient`s.
- The gate only creates bills in **draft** state. `OdooErpWriter` has no method to post, pay or
  change other records. Posting stays with people in Odoo for now.
- The setup script stops if the account can change bank accounts, or if it is an accounting or
  system administrator.
- The VAT rate maps to a purchase tax by name in configuration (`19` → `19% I`, `7` → `7% I`),
  because tax names depend on the chart of accounts.
- After creating the draft, the gate reads back Odoo's total and compares it with the amount it
  judged. A difference is recorded and reported.

## Alternatives

- **Posting the bill (state `posted`):** closer to the real process, but it needs more rights,
  and a posted bill can only be reversed with a credit note.
- **Giving `ap-agent` write rights:** one key, but every read tool would then run with a key
  that can write.
- **A custom Odoo group with only "create draft bill":** the narrowest rights, but more access
  rules to maintain across Odoo versions. Revisit with the threat model (weeks 9–10).

## Consequences

- Residual risk: the Billing group can also create payments and edit contacts. The gate never
  does this, but a stolen write key could. The key never leaves the gate.
- The bill gets its number only when a person posts it. The gate reports Odoo's record id.
- Two keys to rotate (`create_ap_agent_key.py`, `create_ap_gate_writer_key.py`).
