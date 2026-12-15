# ADR-0012: The gate executes the stored request

- Status: accepted
- Date: 2026-12-15

## Context

`register_vendor_bill` used to return `approval_required` and do nothing. Now a person can approve
the bill. After approval, something must create the bill in Odoo. That could be the agent, which
calls the tool again, or the gate itself.

## Decision

- When a bill needs approval, `register_vendor_bill` opens an approval task and returns
  `approval_pending` with an `approvalTaskId` and an expiry time. Nothing is written to Odoo.
- The task stores the full request as JSON (`request_json`) and its SHA-256 hash.
- After approval, the gate executes **the stored request**. It never takes a new request from the
  agent. `VendorBillExecutor` reads the stored request and creates the draft bill.
- Before execution, the executor checks again:
  - the tool is `register_vendor_bill`;
  - the stored request can be read;
  - the stored request gives exactly the approved gross amount.
- Bills that need no approval and approved bills use the same code (`DraftBillCreator`). It writes
  the draft, compares the ERP total with the gate's gross amount and records the result.
- The agent can follow its task with a new read-only tool, `get_approval_status`. It sees only its
  own tasks. Another agent's task looks the same as a missing task.
- A background job (`ApprovalExpiryWorker`) runs every 60 seconds and expires due tasks. If one run
  fails, it logs the error and tries again at the next run.

## Alternatives

- **The agent calls the tool again after approval:** the agent could change the amount or the
  vendor between the approval and the call. The approval would then cover a request that nobody
  saw.
- **Only expire tasks when someone opens them:** a task could stay "pending" in lists and reports
  long after its time. The approve step still checks the time, so the job is not the only guard.
- **A separate worker process:** more moving parts for the demo. The job can move out later.

## Consequences

- The agent gets no write power from an approval. It only learns the result.
- `get_approval_status` is the second tool the agent can call with an approval id. Tests pin the
  tool list, so a new tool is always a visible change.
- The background job runs inside the gate process. If the gate is down, nothing expires, but nothing
  can be approved either: the approve step checks the time itself.
