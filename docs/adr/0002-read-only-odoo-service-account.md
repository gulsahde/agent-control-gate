# ADR-0002: Read Odoo through a read-only service account

Status: accepted (2026-12-13)

## Context
The gate needs vendor, bill and purchase order data. Its first tools only read.
Using the Odoo administrator would turn any bug in the gate into full ERP access.

## Decision
The gate uses a dedicated `ap-agent` user with no password and one standard group,
`account.group_account_readonly`. Its API key is created as read-only and expires
after 90 days. The key belongs to the gate; the AI agent never receives it.

## Alternatives
- A custom group with hand-written access rules: narrower reads, but more rules to
  maintain across Odoo versions.
- The administrator account: no setup, but no limit on damage.

## Consequences
- The account can read more accounting data than the current tools need.
- Odoo still lets the user edit its own contact card; the read-only key blocks that.
- Writing bills later needs a new decision about write rights and a new key.
- The key must be rotated before it expires.
