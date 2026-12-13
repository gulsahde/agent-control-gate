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

## Load fictional vendors and bills

```powershell
Get-Content -Raw odoo/seed_demo_data.py | docker compose exec -T odoo /entrypoint.sh odoo shell -d agc_dev --no-http --log-level=warn
```

The script is safe to run again: it only creates records that are missing. All
companies and bank accounts in it are made up.
