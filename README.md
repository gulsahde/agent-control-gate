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
| `register_vendor_bill` | Checks a bill against the [approval matrix](policies/approval-matrix.yaml), records the decision, and creates the bill as a draft only if no approval is needed. |

How a write request is handled:

```
agent ── register_vendor_bill ──► gate
                                   1. check the input, compute the gross amount
                                   2. approval matrix → allow / approval required / deny
                                   3. record the decision in the ledger (if this fails: stop)
                                   4. allow only: create a draft bill in Odoo
                                   5. record the result
```

- The agent has no ERP credentials. The gate reads with a read-only Odoo account and writes
  with a second account that can create bills but not change bank accounts.
- The [evidence ledger](docs/adr/0006-evidence-ledger-table-and-hash-chain.md) is a
  hash-chained PostgreSQL table. The gate's database role can only insert and read, a trigger
  blocks updates and deletes for every role, and `verify-ledger` recomputes the chain.
- A [Python agent skeleton](agent/README.md) uses the tools with a scripted model.

Not implemented yet: approval tasks, payments and bank detail changes, fact gathering, further
rules (segregation of duties, duplicates, split payments) and agent authentication.
Design decisions are in [docs/adr](docs/adr).

## Run it

Set up Odoo and the ledger as described in [deploy/README.md](deploy/README.md), then from the
repository root (needs the .NET 10 SDK and Docker):

```powershell
dotnet run --project src/Gate.Api                            # MCP endpoint: http://localhost:5100/mcp
dotnet run --project src/Gate.Evidence.Cli -- verify-ledger  # check the hash chain
dotnet test                                                  # ledger tests start PostgreSQL in Docker
```

With the gate running, an MCP client can connect. This repository ships the settings for
Claude Code ([.mcp.json](.mcp.json)) and for GitHub Copilot in VS Code
([.vscode/mcp.json](.vscode/mcp.json)). Then ask, for example, *"Which bills are due this
week?"*. To call the tools by hand, use the
[MCP Inspector](https://github.com/modelcontextprotocol/inspector):

```powershell
npx @modelcontextprotocol/inspector --cli http://localhost:5100/mcp --transport http --method tools/call --tool-name list_open_bills --tool-arg dueWithinDays=7
```
