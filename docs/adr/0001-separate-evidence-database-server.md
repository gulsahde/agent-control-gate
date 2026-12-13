# ADR-0001: Run the evidence ledger on its own PostgreSQL server

Status: accepted (2026-12-13)

## Context
The ledger records what the gate decided about ERP write requests. The system being
controlled must not be able to change that record. Odoo's database user needs the right
to create databases, so it is a powerful account on its server.

## Decision
Docker Compose runs two PostgreSQL containers, `odoo-db` and `evidence-db`, with separate
credentials, volumes and networks. Odoo is not connected to the evidence network.

## Alternatives
- One server with two databases: lighter, but isolation then depends only on role
  configuration, and both share the same superuser.

## Consequences
- One more container and volume to run and back up.
- This does not protect the ledger from the host administrator. Insert-only permissions
  and the hash chain are separate, later work.
