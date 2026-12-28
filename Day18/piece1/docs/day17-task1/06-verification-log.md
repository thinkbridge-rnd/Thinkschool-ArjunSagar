# Verification log

**Status: deployed and verified on the public URL, 25 December 2026.** https://blue-sky-01c2fbf00.5.azurestaticapps.net

## Local results (25 December 2026)

| Check | Result |
|---|---|
| Angular tests / production build | 440 of 440 / 387.68 kB initial (103.44 kB transfer) |
| QuotesApi unit / integration tests | first local run 149 / 271 passed; the final code ran in CI (see the workflow run below) |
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

## Live results: website

| Check | Result |
|---|---|
| Workflow on `main` ([run 51778295455](https://github.com/thinkbridge-rnd/Thinkschool-ArjunSagar/actions/runs/51778295455), commit `4256eaf`) | `day17-web` (440 tests), `day17-services` (gateway 24, API unit 149, API integration 273 with 6 SQL Server tests skipped) and `day17-deploy` succeeded |
| Chrome on the public URL | 18 of 18 (`07-live/browser-live.txt`): list, search, no matches, page 2, deep link, wrong password 401, sign-in, detail, validation, create 201, sign-out, loading, empty, error, Retry |
| Forced in the browser | loading, empty (`[]`) and error (502) used replaced responses; the live API cannot be made to fail on request. A refused gateway token was tested against the live API directly (401) and in `EndToEndTests` (502 from the gateway) |
| Lighthouse 13.9.1, mobile, five runs | performance 100, 99, 99, 100, 99 (median 99); accessibility, best practices, SEO 100 in every run (`07-live/lighthouse.txt`) |
| The site's calls carry the managed identity token | `07-live/managed-identity-log.txt` |
| Rollback | `quotesapi--0000002` is inactive but stored; image tag `azd-deploy-1796981623` is still in the registry |

These Lighthouse runs were made while the services were awake. After about five idle minutes they stop, and the next first request takes
roughly 25 to 30 seconds (measured 24.9 s and 27.7 s for the API alone); the page shows its loading state meanwhile.
A Lighthouse run from a cold start was planned but not made: the services did not become idle in time. No cold score is claimed.

## Confirmed by the owner (separate from the automated checks above)

| Screenshot | Observation |
|---|---|
| `screenshots/UI_1.png` | The live site with its address visible, page 2 of the quotes. Quote #14 "Live check" is the automated check's test quote, deleted afterwards |
| `screenshots/UI_2.png` | Own mobile Lighthouse run in Chrome DevTools (Incognito): performance 98, accessibility 100, best practices 100, SEO 100 |
| `screenshots/UI_3.png` | Workflow run on `main`: `day17-web`, `day17-services` and `day17-deploy` passed |
| `screenshots/UI_4.png` | Live QuotesApi log: two managed identity tokens accepted, with issuer, audience, caller and expiry; the token itself is not shown |

## Limits

- The data is temporary: SQLite on the container's own disk. Every restart brings back the demo user and the 12 demo quotes, and removes everything else.
- Custom domain: not done, by decision. The assignment asks for one.
- The subscription is a free trial that ends on 9 January 2027, 11:24 UTC; the site stops then unless it is upgraded.
- Not tested live: an expired managed identity token and a valid token of another identity. Both are covered by automated tests with simulated tokens.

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
