# ADR-0004: The agent reaches the ERP only through the gate

## Status

Accepted

## Context

The gate treats the model as untrusted. That only holds if the agent process has no second
way into the ERP, and if the path from agent to gate can be tested without a paid model.

## Decision

- The agent's only tools come from the gate's MCP endpoint. It is given no ERP address and
  no ERP credentials.
- Instructions in the agent's prompt are for answer quality. No check relies on them.
- The default model is scripted (Pydantic AI `FunctionModel`). A real model is chosen with
  the `AGENT_MODEL` environment variable.

## Consequences

- Tests are repeatable and free, but say nothing about how a real model behaves. That is
  measured later by the evaluation suite.
- On a developer machine this separation is by configuration only: the agent runs as the
  same OS user and could read `deploy/.env`. A deployment must keep the gate's secrets out
  of the agent's reach.
- The gate does not authenticate agents yet.
