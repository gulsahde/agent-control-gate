# Local development environment

All commands run from this folder, in PowerShell.

## Start

1. Copy `.env.example` to `.env` and replace every `change-me` value.
2. `docker compose up -d`
3. Open http://localhost:8069 and create a database named `agc_dev` with country
   **Germany** and without demo data.
4. In **Apps**, install **Invoicing** and **Purchase**.
5. In the Invoicing settings, check that the chart of accounts is German (SKR03)
   and the currency is EUR.

## Load fictional vendors, purchase orders and bills

```powershell
Get-Content -Raw odoo/seed_demo_data.py | docker compose exec -T odoo /entrypoint.sh odoo shell -d agc_dev --no-http --log-level=warn
```

The script is safe to run again: it only creates records that are missing. All
companies and bank accounts in it are made up.

## Create the service account

The gate will read Odoo through a dedicated `ap-agent` user that cannot change
business records. Run after the database exists (needs Python 3.12+):

```powershell
python odoo/create_ap_agent_key.py
python odoo/check_ap_agent.py
```

The first command stores a read-only API key in `.env`; running it again replaces
the key. The second reads the vendors and confirms that a write is refused.

The gate writes draft bills through a second account, `ap-gate-writer`, with its own key:

```powershell
python odoo/create_ap_gate_writer_key.py
```

It stores `ODOO_WRITE_API_KEY` in `.env` and refuses to create a key if the account could
change bank accounts. See `docs/adr/0008-draft-bills-through-a-separate-odoo-writer.md`.

## Set up the evidence ledger

From the repository root (needs the .NET 10 SDK), after `docker compose up -d`:

```powershell
dotnet tool restore
dotnet run --project src/Gate.Evidence.Cli -- migrate
dotnet run --project src/Gate.Evidence.Cli -- verify-ledger
```

`migrate` runs as the database owner. It creates the `evidence_events` table, the
`gate_writer` and `ledger_reader` roles, the append-only trigger and the `approval_tasks`
table, and then sets the role passwords from `.env`. `verify-ledger` runs as `ledger_reader` and recomputes the hash chain:
exit code 0 means intact, 1 means broken.

## Run the gate

From the repository root (needs the .NET 10 SDK):

```powershell
dotnet run --project src/Gate.Api
```

It listens on http://localhost:5100/mcp and, in development, reads `ODOO_API_KEY`,
`ODOO_WRITE_API_KEY`, `GATE_WRITER_PASSWORD`, `APPROVER_ANNA_PASSWORD` and
`APPROVER_FELIX_PASSWORD` from `deploy/.env`. It refuses to start without any of them, with an
approver password shorter than 12 characters, or with a broken `policies/approval-matrix.yaml`.

The approval screen is at http://localhost:5100/approvals. Sign in as `anna.manager` (manager)
or `felix.director` (finance director) with the password from `.env`.
