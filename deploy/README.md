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

## Set up the evidence ledger

From the repository root (needs the .NET 10 SDK), after `docker compose up -d`:

```powershell
dotnet tool restore
dotnet run --project src/Gate.Evidence.Cli -- migrate
dotnet run --project src/Gate.Evidence.Cli -- verify-ledger
```

`migrate` runs as the database owner. It creates the `evidence_events` table, the
`gate_writer` and `ledger_reader` roles and the append-only trigger, and then sets the role
passwords from `.env`. `verify-ledger` runs as `ledger_reader` and recomputes the hash chain:
exit code 0 means intact, 1 means broken.

## Run the gate

From the repository root (needs the .NET 10 SDK):

```powershell
dotnet run --project src/Gate.Api
```

It listens on http://localhost:5100/mcp and, in development, reads `ODOO_API_KEY` from
`deploy/.env`. It refuses to start without a key.
