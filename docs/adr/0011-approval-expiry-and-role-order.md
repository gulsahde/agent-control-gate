# ADR-0011: Approval expiry and role order in the policy file

- Status: accepted
- Date: 2026-12-15

## Context

An approval task that nobody decides must not wait forever, and it must not be approved later
by accident. When the right approver is away, work should not stop.

## Decision

`policies/approval-matrix.yaml` gets an `approval` section:

```yaml
approval:
  expires_after_hours: 48
  roles: [manager, finance_director]
```

- A task expires 48 hours after it was opened. An expired task is never executed:
  - The approve step checks the time itself.
  - The conditional `UPDATE` also requires `expires_at > now`.
  - A background job marks due tasks as expired and records `approval_expired`.
- Roles are listed from lowest to highest. A role may decide tasks for itself and for every role
  below it. A finance director may approve a manager task; a manager may not approve a finance
  director task.
- Both values are part of the policy file, so they are part of the policy version in the ledger.
- The loader fails if the section is missing, the hours are outside 1–720, a role is listed twice,
  or a band names an approver that is not in the list.

## Alternatives

- **24 hours:** stricter, but bills that arrive on a Friday expire over the weekend.
- **7 days:** fewer expired tasks, but a longer window for a stale or fraudulent request.
- **Exact role only:** stricter, but one absent person blocks all approvals for that band.

## Consequences

- After expiry the agent must send the request again, which creates a new decision.
- The role order is simple and linear. Rules like "two approvers above 100,000 EUR" need a later
  change.
