# ADR-0003: Narrow read tools behind an ERP interface

- Status: accepted
- Date: 2026-12-13

## Context

The first MCP tools let an agent read vendors, open bills and purchase orders. The agent is
untrusted, and Business Central has to be able to replace Odoo later.

## Decision

- Each tool answers one business question. There is no generic "search records" tool.
- Tools depend on `IErpReader` in `Gate.Erp`. Only `Gate.Erp.Odoo` knows about Odoo.
- The adapter returns full data; the MCP layer decides what the agent sees. Bank account
  numbers are reduced to their last four characters.
- Date arithmetic (`today`, `daysUntilDue`) is done by the gate, not by the model.
- Lists are capped at 100 records and say when they were cut off.
- An ERP error or timeout becomes a tool error with a generic message.
- The server listens on localhost and accepts only local host names, against DNS rebinding.

## Consequences

- A new question from the agent needs a new, reviewed tool.
- Odoo's JSON-2 API ignores a chunked request body and returns every record with HTTP 200.
  The adapter must send a `Content-Length`; a test guards this. Filters that silently drop
  would be a serious failure once rules depend on them.
- The MCP endpoint does not authenticate agents yet. It must not be exposed beyond
  localhost until it does.
