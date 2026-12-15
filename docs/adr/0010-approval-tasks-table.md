# ADR-0010: Approval tasks in their own table, with every change in the ledger

- Status: accepted
- Date: 2026-12-15

## Context

A bill that needs approval must wait for a person. The waiting request has a state that changes
(pending, approved, executed). The evidence ledger is append-only, so it cannot hold that state.

## Decision

- A table `approval_tasks` in the ledger's database, with its own EF Core migrations.
- The task stores the request as JSON text and its SHA-256 hash. After approval, the gate executes
  **this stored request**, not anything the agent sends later. The hash is checked again first.
- The gate's role (`gate_writer`) may `SELECT` and `INSERT`. It may `UPDATE` only the decision
  columns (status, decided by, decided at, comment, ERP id, failure, completed at), through
  PostgreSQL column privileges. It cannot change the request, the amount, the required role or
  the expiry time, and it cannot `DELETE`.
- Every change of state is also an event in the ledger: `approval_requested`, `approval_granted`,
  `approval_rejected`, `approval_expired`.
- Order of steps:
  - Open: record `approval_requested`, then insert the task. No record means no task.
  - Approve: claim the task with one conditional `UPDATE ... WHERE status = 'pending' AND
    expires_at > now`, record `approval_granted`, then execute. If the record fails, nothing
    is executed.
  - Reject and expire: change the state, then record. Nothing is executed either way.
- Before execution, the gate applies the current approval matrix again. If it no longer asks for
  the same approver, the gate rejects the task.

## Alternatives

- **No table, state derived from ledger events (event sourcing):** one source of truth, but the
  list of pending tasks and the "only one approver wins" check become much harder.
- **A separate database:** a cleaner split, but one more database and one more set of migrations.

## Consequences

- Two people approving at the same moment cause one execution. A test runs this in parallel.
- A rejection or expiry whose ledger write fails stays rejected (the safe side) and is logged as
  critical. It leaves a gap in the evidence.
- A superuser can still edit a stored request. The hash check catches it before execution. Tying
  the check to the hash in the ledger event is planned for weeks 4–5.
