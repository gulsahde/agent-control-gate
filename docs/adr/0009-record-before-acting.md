# ADR-0009: Record the decision before acting

- Status: accepted
- Date: 2026-12-14

## Context

The gate decides on a request and may then write to the ERP. If the ledger and the ERP
disagree, the ledger loses its value as evidence.

## Decision

The flow of `register_vendor_bill`:

1. Check the input and compute the gross amount in the gate. A bad request becomes a
   `deny` decision, so it is recorded too.
2. Apply the approval matrix.
3. Append a `decision` event. **If this fails, stop: nothing is written to the ERP.**
4. Only for `allow`: create the draft bill.
5. Append the result: `erp_write_succeeded`, `erp_write_failed` or `erp_amount_mismatch`.

`approval_required` creates nothing yet. Approval tasks come in week 3.
(Update: the status is now `approval_pending` and opens an approval task. See ADR-0012.)

Every event carries the agent id, the tool name and the policy version.

## Alternatives

- **Write to the ERP first, then record:** a ledger outage would leave actions without evidence.
- **One transaction across ERP and ledger:** not possible; Odoo is a separate system with its own
  database.

## Consequences

- An action never happens without a recorded decision before it.
- If step 5 fails, the ledger shows a decision without a result. The agent gets an error that
  names the draft bill, so a person can check it.
- Agent identity is a configured value (`Gate:AgentId`) until agents authenticate.
- Facts such as "does the vendor exist?" are not gathered before the decision yet (planned for
  weeks 4–5). An unknown vendor shows up as `allow` followed by `erp_write_failed`.
