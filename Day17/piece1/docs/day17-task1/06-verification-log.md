# Verification log

**Status: API and gateway are live and verified; the site is published by the workflow after the merge.**

## Local results (25 December 2026)

| Check | Result |
|---|---|
| Angular tests / production build | 440 of 440 / 387.68 kB initial (103.44 kB transfer) |
| QuotesApi unit / integration tests | 149 of 149 / 271 passed, 6 SQL Server tests skipped (need a container) |
| Gateway tests, including the real gateway in front of the real API | 24 of 24 (19 before the independent review, see `04-corrections`) |
| Four deliberate security breakages (Authorization accepted instead of the gateway header, any caller, not required in Production, audience ignored) | each caught by a test |
| Known vulnerable packages | none in either project (`Microsoft.Bcl.Cryptography` pinned to 10.0.16) |
| Workflow and Bicep | `actionlint` and `bicep build` clean; neither has run against Azure |
| Production build in Chrome with the deployed security headers | 10 of 10 (`05-tests/browser-check-local.txt`) |
| Container images | both start as a non-root user on .NET 10.0.16 |
| Gateway image → **live** Week-1 API, simulated identity endpoint, reads only | `GET /api/quotes` 200 `[]` (24.9 s cold, 0.13 s warm), `size=101` 400, `/api/quotes/1` 404 |
| New API image without a gateway token / without gateway settings | 401 / does not start |
| Lighthouse preview, 3 mobile runs on this machine | performance 100, 100, 98; other categories 100. **Not the live score** |

In these runs Entra ID was simulated with a local signing key. Real token issue and validation can only be shown after deployment.

## Live results: API and gateway (25 December 2026)

| Check | Result |
|---|---|
| Real Managed Identity token, validated by QuotesApi (its own log) | issuer `https://login.microsoftonline.com/21ed6700-2365-485e-a3a7-db8145b9aee3/v2.0`, audience `8f1b2fe3-6d48-4f18-b031-c00c73ef894b` (app `quotesapi-week1`), caller `d561303f-52d4-44bb-967e-1c42c8fcd6f0` (`id-quotes-gateway`), expiry 26 December 11:05 UTC |
| Credentials on the app registration | 0 |
| New revision `quotesapi--day17`, before it got traffic | 28 of 28 (`07-live/before-switch.txt`) |
| Public URLs after the switch at 11:15 UTC | 28 of 28 (`07-live/after-switch.txt`) |
| Direct access | no token 401; user token 200/201/204 on quotes and collections; forged gateway token 401 even with a valid user token |

## To complete after the site is published

- [ ] Workflow run on `main`, browser checks, states, Lighthouse, screenshots

## Stored credentials, stated openly

- Managed Identity: none. GitHub: none; the site's deployment token is read during each run and masked.
- Already there: the API's own token-signing key. New: a BCrypt hash of the demo password. Both are Container Apps secrets.

## What breaks if the API changes

| Change | Effect |
|---|---|
| Audience, tenant or token version of the managed identity | API 401 → gateway 502 → error state with Retry; the user stays signed in |
| Gateway identity recreated (new object ID) | API 403 → the same, until `Gateway__PrincipalId` is updated |
| Header name changed on one side | the same; `EndToEndTests` fails first |
| Endpoint renamed | gateway 404; nothing else is forwarded |
| List becomes `{items, total}` | the app cannot show it (`contract-change.spec.ts`, Day 16) |
