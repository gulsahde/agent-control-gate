# Agent Control Gate

[![CI](https://github.com/gulsahde/agent-control-gate/actions/workflows/ci.yml/badge.svg)](https://github.com/gulsahde/agent-control-gate/actions/workflows/ci.yml)

AI agents can read invoices and prepare payments, but giving an agent direct write access to an ERP means that one hallucinated amount, one prompt injection hidden in a supplier's PDF, or one fake "our bank account has changed" email can turn into real money leaving the company, and a system prompt cannot reliably prevent it. Agent Control Gate is an open-source control layer for accounts payable agents that treats the model as untrusted: the agent never touches the ERP directly, every write request passes through deterministic checks outside the model (authentication, fact collection, YAML policy rules, and an allow, approval or deny decision), approved actions are executed by the gate rather than by the agent, and each decision is recorded in an append-only, hash-chained evidence ledger.

## Status

Early development. Working today, over a local Odoo:

| Tool | What it does |
|---|---|
| `get_vendor` | Reads one vendor. Bank account numbers are masked. |
| `list_open_bills` | Lists unpaid bills and the days until they are due. |
| `list_purchase_orders` | Lists confirmed purchase orders. |
| `register_vendor_bill` | Checks a bill against the [approval matrix](policies/approval-matrix.yaml) and records the decision. Below the limit it creates a draft bill. Above it, it opens an approval task. |
| `get_approval_status` | Shows the state of the agent's own approval task. The agent cannot approve. |

How a write request is handled:

```
agent ── register_vendor_bill ──► gate
                                   1. check the input, compute the gross amount
                                   2. approval matrix → allow / approval required / deny
                                   3. record the decision in the ledger (if this fails: stop)
                                   4. allow: create a draft bill in Odoo and record the result
                                      approval required: open an approval task (48 hours)

person ── approval screen (/approvals) ──► gate
                                   5. check role, expiry, policy and request hash again
                                   6. approve: the gate creates the stored bill in Odoo
                                      reject or no decision in time: nothing is created
```

- Approvers sign in on the [approval screen](docs/adr/0013-approval-screen-and-sign-in.md).
  A finance director may decide a manager's task, but not the other way round.
- After approval the gate executes the request it stored, not a new one from the agent
  ([ADR-0012](docs/adr/0012-gate-executes-the-stored-request.md)).

- The agent has no ERP credentials. The gate reads with a read-only Odoo account and writes
  with a second account that can create bills but not change bank accounts.
- The [evidence ledger](docs/adr/0006-evidence-ledger-table-and-hash-chain.md) is a
  hash-chained PostgreSQL table. The gate's database role can only insert and read, a trigger
  blocks updates and deletes for every role, and `verify-ledger` recomputes the chain.
- A [Python agent skeleton](agent/README.md) uses the tools with a scripted model.

Not implemented yet: payments and bank detail changes, fact gathering, further rules
(segregation of duties, duplicates, split payments), agent authentication and e-mail
notifications for approvers.
Design decisions are in [docs/adr](docs/adr).

## Run it

Set up Odoo and the ledger as described in [deploy/README.md](deploy/README.md), then from the
repository root (needs the .NET 10 SDK and Docker):

```powershell
dotnet run --project src/Gate.Api                            # MCP endpoint: http://localhost:5100/mcp
dotnet run --project src/Gate.Evidence.Cli -- verify-ledger  # check the hash chain
dotnet test                                                  # ledger tests start PostgreSQL in Docker
```

### Demo: one bill for each outcome

With the gate running, send four fixed bills the way an agent would (from the `agent` folder,
after the setup in [agent/README.md](agent/README.md)):

```powershell
.venv\Scripts\python demo_bills.py
```

```
DEMO-12151351-1  small bill
  status: created_as_draft
  reason: 999.60 EUR is in the band from 0.01 EUR: no approval needed. Draft bill 13 was created.
DEMO-12151351-2  needs a manager
  status: approval_pending
  approve here: http://localhost:5100/approvals/839f920c-...
DEMO-12151351-3  needs a finance director
  status: approval_pending
DEMO-12151351-4  VAT rate that does not exist
  status: denied
  reason: vatRate must be 0, 7 or 19, not 16.
```

Open the link, sign in as `anna.manager` or `felix.director` (passwords in `deploy/.env`) and
approve or reject. A manager cannot decide the finance director's task. After approval the gate
creates the draft bill in Odoo. `demo_bills.py status <id>` shows what the agent sees, and
`verify-ledger` shows that every step is in the hash chain.

### Connect an MCP client

With the gate running, an MCP client can connect. This repository ships the settings for
Claude Code ([.mcp.json](.mcp.json)) and for GitHub Copilot in VS Code
([.vscode/mcp.json](.vscode/mcp.json)). Then ask, for example, *"Which bills are due this
week?"*. To call the tools by hand, use the
[MCP Inspector](https://github.com/modelcontextprotocol/inspector):

```powershell
npx @modelcontextprotocol/inspector --cli http://localhost:5100/mcp --transport http --method tools/call --tool-name list_open_bills --tool-arg dueWithinDays=7
```
