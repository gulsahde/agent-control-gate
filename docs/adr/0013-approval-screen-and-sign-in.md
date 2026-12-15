# ADR-0013: Approval screen and approver sign-in

- Status: accepted
- Date: 2026-12-15

## Context

People must be able to see approval tasks and approve or reject them. The screen must know who
the person is and which role they have. The agent must never be able to use this screen.
This is a demo: there is no company identity provider.

## Decision

- The screen is a Blazor app in the gate process, under `/approvals`. It uses **static server
  rendering**: the server sends plain HTML, and approve and reject are normal form posts. There
  is no browser script and no open connection.
- Approvers sign in with a user name and password. The demo users are in `appsettings.json`
  (`anna.manager` as manager, `felix.director` as finance director). Their passwords are in
  `deploy/.env`, never in the repository. The gate does not start without them, or with a
  password shorter than 12 characters.
- After sign-in the gate sets an encrypted cookie (`agc_approver`). The cookie is `HttpOnly`,
  `SameSite=Strict`, and valid for 8 hours. It holds only the user name.
- The role is looked up in the settings for every request. A changed role applies at once. A
  removed user is signed out on the next request.
- Every form has an antiforgery token. A post without it is refused (400).
- After sign-in the gate only returns to a page under `/approvals`, so the sign-in page cannot
  send a person to another site.
- The screen only hides forms that the person may not use. The approval service checks role,
  expiry, policy and request hash again on every submit (ADR-0010, ADR-0011).
- The agent uses `/mcp` and has no cookie and no approve tool. The two doors are separate.

## Alternatives

- **Interactive Blazor Server (SignalR):** live updates, but an open connection per user, more
  moving parts, and harder to test with plain HTTP.
- **A separate web app for the screen:** a cleaner split, but a second process and a second
  connection to the database for the demo.
- **ASP.NET Core Identity with a user table:** real password hashing and sign-up, but much more
  code for two demo users.
- **A real identity provider (OpenID Connect):** the right choice for a company. Too heavy for
  a local demo. The cookie code can be replaced by it later.

## Consequences

- Passwords are compared as SHA-256 hashes in fixed time. This is acceptable only because the
  demo passwords are long and random. Real users need a real identity provider.
- There is no limit on sign-in attempts yet. A public demo (week 12) needs rate limiting.
- The screen code lives in `Gate.Api`. The approval rules stay in `Gate.Approvals`, so the screen
  only calls `IApprovalService`.
