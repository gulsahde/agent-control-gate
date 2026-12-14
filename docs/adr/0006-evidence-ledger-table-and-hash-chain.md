# ADR-0006: Evidence ledger table and hash chain

- Status: accepted
- Date: 2026-12-14

## Context

Every decision of the gate must be recorded so that it can be checked later, and a later change
to a record must be visible. The table must also take new kinds of events without a schema change.

## Decision

- One table, `evidence_events`, with a few typed columns: `id`, `occurred_at`, `event_type`,
  `agent_id`, `tool`, `policy_version`, `prev_hash`, `hash`.
- The details of an event are in `payload`, a **text** column holding JSON exactly as it was hashed.
- `hash = SHA-256(prev_hash || UTF-8 JSON of occurred_at, event_type, agent_id, tool,
  policy_version, payload)`. The first event's `prev_hash` is 32 zero bytes.
- One global chain, ordered by `id`. Writers take a PostgreSQL advisory lock
  (`pg_advisory_xact_lock`) so that two writers never read the same last hash.
- `occurred_at` is cut to whole microseconds before hashing, because PostgreSQL stores
  microseconds and .NET keeps 100-nanosecond ticks.
- `verify-ledger` (`src/Gate.Evidence.Cli`) recomputes the chain from the first event and
  names the first event that does not fit.

## Alternatives

- **`payload jsonb`:** easier to query, but PostgreSQL rewrites jsonb (key order, spaces), so the
  stored text would no longer match the hashed text.
- **A typed column for every field:** clear, but each new tool would need a migration.
- **One chain per agent or per tool:** less waiting under load, but more chains to verify and
  to anchor. Not needed at this volume.
- **`LOCK TABLE` instead of an advisory lock:** the writer role would need more than INSERT.

## Consequences

- A changed, removed or inserted event is found by `verify-ledger`.
- Removing the **last** events cannot be seen from the chain alone. This needs an outside anchor,
  for example publishing the last hash. Planned later.
- The hash format is pinned by a test with a value computed separately in Python. Changing it
  breaks the verification of existing ledgers.
- The JSON uses .NET's default escaping (a quote inside a string becomes `"`). Another
  verifier must follow the same format.
