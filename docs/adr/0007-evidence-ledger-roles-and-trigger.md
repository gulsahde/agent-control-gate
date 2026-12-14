# ADR-0007: Ledger roles and an append-only trigger

- Status: accepted
- Date: 2026-12-14

## Context

"Append-only" must be enforced by the database, not by a promise in the gate's code. A bug or a
stolen gate password must not be able to change past records.

## Decision

- **Owner** (`evidence_owner` in `deploy/.env`): creates and changes the schema. The running gate
  never uses it.
- **`gate_writer`**: `INSERT` and `SELECT` on `evidence_events`, nothing else. `SELECT` is needed
  to read the last hash.
- **`ledger_reader`**: `SELECT` only. `verify-ledger` runs with it.
- The migration creates both roles without login and grants their rights. Passwords are not in
  the repository: `Gate.Evidence.Cli migrate` enables login with passwords from `deploy/.env`.
- A trigger rejects `UPDATE`, `DELETE` and `TRUNCATE` for everyone, the owner included.

## Alternatives

- **Roles only, no trigger:** the owner could still change a row by mistake.
- **No table rights for the gate, only an `append_event()` database function:** tighter, but the
  hash logic would exist twice, in SQL and in C#.

## Consequences

- Rights, trigger and chain each cover a different case:
  - The gate cannot change history.
  - The owner cannot change it by accident.
  - A superuser who removes the trigger is caught by `verify-ledger`.
- A superuser can still rewrite the whole chain. Only an outside anchor of the last hash stops
  that (planned).
- Roles are server-wide in PostgreSQL. The migration creates them only if they are missing.
