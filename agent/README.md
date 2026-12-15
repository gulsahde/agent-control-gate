# AP agent

A Python agent ([Pydantic AI](https://ai.pydantic.dev)) that answers accounts payable
questions. It has no ERP credentials: its only tools are the ones the gate offers over MCP.

This is a skeleton. By default it runs with a **scripted model** that does not read the
question: it always lists the bills due within 7 days. That exercises the whole path from
agent to ERP without an API key.

## Run

Start the gate first (see [deploy/README.md](../deploy/README.md)). Then, from this folder,
with Python 3.12+ in PowerShell:

```powershell
python -m venv .venv
.venv\Scripts\python -m pip install -r requirements.txt
.venv\Scripts\python ap_agent.py
.venv\Scripts\python -m pytest
```

The tests replace the gate with local stand-in tools, so they need neither Odoo nor the gate.

`demo_bills.py` sends four fixed bills to the gate, one for each outcome: a draft, a manager
approval, a finance director approval and a denial. `demo_bills.py status <id>` shows an
approval task as the agent sees it. Both need a running gate.

| Variable | Meaning | Default |
|---|---|---|
| `GATE_URL` | MCP endpoint of the gate | `http://localhost:5100/mcp` |
| `AGENT_MODEL` | A Pydantic AI model name, to use a real model | scripted model |

A real model also needs that provider's Pydantic AI extra installed and its API key in the
environment. This has not been tried yet.
