# Agent Control Gate

AI agents can read invoices and prepare payments, but giving an agent direct write access to an ERP means that one hallucinated amount, one prompt injection hidden in a supplier's PDF, or one fake "our bank account has changed" email can turn into real money leaving the company, and a system prompt cannot reliably prevent it. Agent Control Gate is an open-source control layer for accounts payable agents that treats the model as untrusted: the agent never touches the ERP directly, every write request passes through deterministic checks outside the model (authentication, fact collection, YAML policy rules, and an allow, approval or deny decision), approved actions are executed by the gate rather than by the agent, and each decision is recorded in an append-only, hash-chained evidence ledger.

## Status

Early development. Working today: an MCP server with three read-only tools over a local Odoo,
and a [Python agent skeleton](agent/README.md) that uses them with a scripted model.

| Tool | Answers |
|---|---|
| `get_vendor` | Who is this vendor? (bank account numbers are masked) |
| `list_open_bills` | What is unpaid, and when is it due? |
| `list_purchase_orders` | What was ordered? |

Not implemented yet: write tools, policy rules, approvals, the evidence ledger and agent
authentication.

## Run it

Set up Odoo as described in [deploy/README.md](deploy/README.md), then from the repository
root (needs the .NET 10 SDK):

```powershell
dotnet run --project src/Gate.Api    # MCP endpoint: http://localhost:5100/mcp
dotnet test
```

With the gate running, an MCP client can connect. This repository ships the settings for
Claude Code ([.mcp.json](.mcp.json)) and for GitHub Copilot in VS Code
([.vscode/mcp.json](.vscode/mcp.json)). Then ask, for example, *"Which bills are due this
week?"*. To call the tools by hand, use the
[MCP Inspector](https://github.com/modelcontextprotocol/inspector):

```powershell
npx @modelcontextprotocol/inspector --cli http://localhost:5100/mcp --transport http --method tools/call --tool-name list_open_bills --tool-arg dueWithinDays=7
```
