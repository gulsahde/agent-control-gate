# ADR-0005: Approval matrix on the gross amount, in one YAML file

- Status: accepted
- Date: 2026-12-14

## Context

The first write tool, `register_vendor_bill`, needs a rule that says who must approve a bill.
The rule must be readable by finance people, testable, and outside the model.

## Decision

- The rule lives in `policies/approval-matrix.yaml` and is read by typed C# code in
  `Gate.Policies`.
- Limits apply to the **gross** amount (VAT included), because that is what leaves the bank.
- Bands start at an inclusive `from` amount and end where the next band starts:
  - below 5,000.00 EUR: allow
  - 5,000.00 to 50,000.00 EUR (both included): manager approval
  - above 50,000.00 EUR: finance director approval
- Deny when the currency is not the matrix currency, when the amount is zero or less, or when
  it has more than two decimals.
- The loader fails on any doubt: unknown or duplicate keys, gaps, bands out of order, a missing
  approver. The gate does not start with a broken policy.
- Each decision records the policy version: a SHA-256 hash of the file, with line endings
  normalised so that Windows and Linux give the same hash.

## Alternatives

- **Net amount (without VAT):** closer to the cost, but not what is paid. Two bills with the
  same payment could land in different bands because of different VAT rates.
- **Limits in C# code or in `appsettings.json`:** simpler, but a change to a limit would look
  like a code change and would not carry its own version.
- **A general rule language (for example Open Policy Agent):** powerful, but one more language
  to learn and test for a handful of rules.

## Consequences

- A limit change is a reviewed change to one file, and its new hash shows in the ledger.
- Only one currency is supported. A foreign-currency bill is denied, not converted.
- The policy is read once at start. A change needs a restart.
