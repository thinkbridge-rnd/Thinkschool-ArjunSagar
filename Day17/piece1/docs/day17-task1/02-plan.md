# Day 17 plan: Azure Static Web Apps with Managed Identity

Everything here came from read-only checks, and nothing was created or changed. I inspected the deployed image by downloading its files from your registry, without running them, and have deleted those copies.

## My recommendation

**Use SWA Free, a very small gateway in your existing Container Apps environment, and platform authentication switched on for `quotesapi`.** There are no client secrets, no backend rebuild, and about $0 in extra cost.

```
Browser ──► SWA Free (static files)
   └─ HTTPS + CORS ──► quotes-gateway (new, scales to zero)
                          │ token from its own managed identity
                          └─ Bearer token ──► quotesapi: platform auth checks token ──► same Week-1 image
```

Three findings need your attention first:

1. **Your subscription is a free trial.** The oldest resources date from 10 December, so it should be disabled around **9 January or earlier** unless you upgrade. The site and the API would both stop.
2. **Nobody can sign in to the deployed API.** Users are created only in Development mode, and there is no registration endpoint. The live site can show the list, but not quote details or Add quote.
3. **The live list will stay empty.** The database is a temporary file, lost whenever the app scales to zero.

---

## 1. Findings

### Backend

| Finding | Evidence |
|---|---|
| The deployed code is Day 5's (`piece4`/`piece5`), not Day 17's. Quote and login endpoints are identical in source | Image built 11 Dec 09:33 UTC; Day 5 `piece6` and later classes are missing from its DLL |
| It already validates Entra tokens: signature, issuer, audience, expiry | `Extensions/AuthExtensions.cs`, `AddJwtAuth` |
| **Its Entra tenant is not your subscription's tenant**, so it would reject a managed identity from this subscription | `appsettings.json` (same in the image) against `az account` |
| Both quote GETs are public. Writes need the `quotes.write` scope, and deletes also need ownership | `QuoteEndpointExtensions.cs`, `Policies.cs` |
| Managed identity tokens carry no delegated `scp` claim, so they could never write | `Scopes.NormalizeEntraScopes` |
| SQLite at `/tmp/quotes.db`, 0–1 replicas | `infra/main.bicep` and live settings |
| The existing identity only pulls images and reads one Key Vault secret | Role assignments |
| No platform authentication or CORS is configured | Live configuration |

**Live behaviour**

| Request | Result |
|---|---|
| List, first call | 200 `[]` in **27.7 s** (cold start) |
| List, second call | 200 in 0.2 s |
| `size=101` | 400 |
| `/api/quotes/1` | 404 |
| POST with no token or a garbage token | 401 |

### Frontend
- **Build:** Angular 21.2, output in `dist/QuotesWeb/browser`. Initial bundle is 387 kB; budgets are a 500 kB warning and a 1 MB error.
- **API calls:** relative `/api/...` URLs, which work only through the development proxy (`quotes-api.service.ts`, `proxy.conf.json`).
- **Sign-in:** the token is held in memory only, and is attached only to a same-origin `POST /api/quotes` (`auth.interceptor.ts`).
- **States:** loading, empty, error and GET-only retries already exist (`quotes.store.ts`, `retry.interceptor.ts`).
- **Quote details require sign-in** (`app.routes.ts`).

### GitHub
- The repository is public, has no Actions secrets, and requires the checks `test`, `integration-sqlserver` and `coverage`.
- It uses GitHub's new **immutable OIDC subject** with numeric IDs. A trust rule in the older `repo:owner/name` format would fail.

## 2. Requirements and acceptance

| Requirement | Accepted when |
|---|---|
| Angular on SWA | Live URL works, including refresh on `/quotes` |
| Real Week-1 API | Live site gets its data from `quotesapi` |
| Managed Identity, no client secret | Direct call without a token gets 401; the gateway's call gets 200 |
| CI/CD | Merge to `main` builds, tests and deploys |
| Lighthouse ≥ 95 | Median of 5 mobile runs on the live URL; other categories reported separately |
| Custom domain | **Not met.** Documented as your deliberate deviation |

## 3. Alternatives

| Option | Extra cost | Real Managed Identity? | Verdict |
|---|---|---|---|
| Browser → API directly | $0 | No | Fails the requirement |
| SWA managed functions | $0 | **No:** documented as unsupported | Ruled out |
| SWA's own identity | $9/month | No: documented for Key Vault auth secrets | Ruled out |
| SWA Standard + linked Container App | $9/month | No: the platform restricts traffic to the SWA; your app gets no identity token | Simplest setup, but misses the point |
| Separate Function app | About $0 plus storage | Yes | Valid, but adds a hosting type and a storage account |
| **Gateway in the existing environment** | **About $0** | **Yes** | **Recommended** |

## 4. Request flow
1. The browser loads the app from SWA and calls the gateway.
2. The gateway accepts only these routes: `GET /api/quotes`, `GET /api/quotes/{id}`, `POST /api/auth/login` and `POST /api/auth/logout`.
3. It removes any incoming `Authorization` header and attaches its own token.
4. `quotesapi`'s platform authentication checks the token before the request reaches your code.
5. The response comes back unchanged.

## 5. Token and authorization design

| Question | Answer |
|---|---|
| Who gets the token? | A new identity, `id-quotes-gateway`. Reusing the API's identity would also hand the gateway Key Vault access |
| For which audience? | A new app registration, `quotesapi-week1`, in your subscription's tenant, set to v2 tokens, with **no secret** |
| Who validates it? | Container Apps authentication: signature, issuer, audience, expiry |
| Who is allowed? | Only the gateway identity's object ID |
| What gets rejected? | Missing or invalid tokens: 401. Valid token from another identity: 403 |
| Caching and renewal | `Azure.Identity` in the gateway; nothing is stored |

**Why platform authentication and not the API's own code?** The API could be pointed at the new tenant with two settings, but its GETs are public, so the token would never be *needed*. That is the weak proof you warned against.

**The trade-off:** the direct Week-1 URL would return 401 to everyone else, except on `/health`. Earlier submissions linking to it would be affected. Turning it off restores today's behaviour.

## 6. Existing user sign-in
- **Unchanged locally:** sign-in, creation, ownership and all tests.
- **Live:** sign-in reaches the API and is correctly refused, because no users exist.
- **Not supported live:** quote creation. A request has one `Authorization` header, and platform authentication needs it for the gateway's token. The gateway doesn't route creation, so visitors can't borrow its identity to write.
- **To support it later:** change the API to accept both identities separately and redeploy it. I'd leave that out of this task.

## 7. Files

**New**

| File in `Day17/piece1` | Purpose |
|---|---|
| `QuotesGateway/` | Small .NET 10 app (one package, `Azure.Identity`) and its tests |
| `infra/` | Bicep for the SWA, gateway, identities and API authentication |
| `QuotesWeb/public/staticwebapp.config.json` | Navigation fallback, caching, security headers |
| `QuotesWeb/public/robots.txt` | Otherwise the fallback returns HTML for it |
| `QuotesWeb/src/environments/*` | Gateway address for production |
| `QuotesWeb/src/app/http/api-base-url.interceptor.ts` and spec | Adds that address last, so existing token rules stay intact |
| `docs/day17-task1/` | Brief, original output, log, evidence |

**Modified:** `angular.json`, `provide-api-http.ts`, `index.html` (description).

**Outside the folder, needs your approval:** `.github/workflows/day17-swa.yml`. GitHub runs workflows only from the root.

**`QuotesApi` is not changed.**

**SWA configuration details**
- App folder `Day17/piece1/QuotesWeb`, built in the workflow with `npm ci` and `ng build` on Node 24. The built folder is uploaded as is.
- Missing `.js` and `.css` files must return 404, not the app page.
- Hashed files are cached for a year; `index.html` is always revalidated.
- The content security policy allows connections only to the site and the gateway. Angular's inlined critical CSS uses an inline `onload` handler that this would block, so I'd turn that inlining off.

## 8. Azure resources and cost

| Resource | New? | Tier | Monthly cost | Why; free alternative | Removal |
|---|---|---|---|---|---|
| Static Web App `swa-quotesweb` | New | Free | $0 | Required | Delete |
| Container App `quotes-gateway` | New | Consumption, 0–1 replicas | About $0 within the free grant | Gets the token; no simpler free option | Delete |
| `id-quotes-gateway` | New | – | $0 | Runtime identity | Delete |
| `id-github-quotesweb` | New | – | $0 | CI sign-in | Delete |
| App registration `quotesapi-week1` | New | – | $0 | Token audience | Delete |
| Authentication on `quotesapi` | Setting | – | No separate charge found | Enforcement | Disable |
| Registry, environment, `quotesapi` | Existing | Basic / Consumption | Registry is about $5 already | Reused | Untouched |

- **Free grant:** 180,000 vCPU-seconds, 360,000 GiB-seconds and 2 million requests a month, shared with `quotesapi`. The gateway image adds a little registry storage.
- **Provider registration:** `Microsoft.Web` must be registered on the subscription (free).
- **Current spend:** ₹273.67 this month, mostly the registry (₹212) and the alert rule (₹65).
- **Your "$5" budget is really ₹5**, because billing is in rupees. It is far over its limit, so it can't warn you usefully.

## 9. CI/CD
- **Pull requests:** build and test only. **Merge to `main`** with changes in the web folder: build, test, deploy.
- **Azure sign-in:** GitHub OIDC, trusted only for this repository's `main` branch, with rights only on the Static Web App.
- **Deployment token:** the official deploy action still requires one. The workflow would read it from Azure at run time and mask it. **Nothing is stored in GitHub**, though a short-lived copy does exist during the run.
- **Gateway and infrastructure:** you deploy these by script, so CI needs no wider rights.
- The three required checks stay as they are.

## 10. Security

**Dependencies**

| Item | Status |
|---|---|
| Deployed .NET runtime | **10.0.16, the latest release**, which fixes CVE-2026-128145 (high, denial of service) |
| `Microsoft.Bcl.Cryptography` 10.0.2 | **Still flagged** for that CVE, in the image and the source; fixed in 10.0.16. It comes in through `Microsoft.IdentityModel.Tokens` |

I haven't determined whether your API can be attacked through that package. This plan doesn't redeploy the backend, so the fix isn't a blocker here, but it should come before any future redeploy.

**Other risks**
- **The gateway is public by design.** Anyone can read quotes through it, as they can today. CORS is not access control.
- **An existing stored secret remains:** the API's own token-signing key. It isn't a client secret, but I'd disclose it.
- **Not proven yet:** platform authentication with a managed identity caller and no secret is supported by the documented settings, but I found no exact Container Apps example. It gets tested first.

**Azure SQL is not needed.** The assignment, as you describe it, asks for Managed Identity to the API, not to a database.

## 11. Implementation sequence
1. Save the brief; write the gateway, Angular changes, Bicep and workflow; snapshot them with hashes.
2. Add tests and run everything locally.
3. **You approve the Azure changes.** Create the identities, app registration and gateway.
4. Get a gateway token and check its audience, issuer and version **before** enabling enforcement.
5. Enable API authentication and test it immediately; turn it off if the gateway fails.
6. Create the SWA. You commit and merge; the workflow deploys.
7. Verify, run Lighthouse, collect evidence.

## 12. Verification

| Area | Check |
|---|---|
| Regression | Full Angular suite, production build, existing browser checks |
| Gateway | Route allowlist, header removal, token failure, API failure |
| No token, garbage token | 401 directly from `quotesapi` |
| Valid token, wrong caller | 403, using a token you get through the Azure CLI, if the app registration permits it |
| Gateway | 200, with a matching API log entry |
| Expired token | Tested locally; a live test means waiting for one to expire |
| Live states | Loading (cold start), empty, error with Retry |
| Live populated list | **Not possible** without data; shown locally instead |
| Secrets | Scan of repository, built files, settings and workflow logs; app registration shows zero credentials |
| Lighthouse | Five warm mobile runs, plus one cold run reported separately |

**Safe token evidence:** only audience, issuer, version, expiry and a shortened object ID, never the token itself.

**Lighthouse risks:** the 28-second cold start, JavaScript size, and the missing description and `robots.txt`.

**If the contract changes**

| Change | Result |
|---|---|
| Audience or tenant | 401 from the API, error state in the UI |
| Gateway identity recreated | 403 until the allowlist is updated |
| Endpoint moved | 404 and an error state |
| Array becomes `{items, total}` | Blank list, no error message (seen on Day 16) |

I'd record a genuine bug or wrong assumption only if one turns up. One already has: the premise that the existing Entra setup could be reused.

## 13. Rollback
1. Disable authentication on `quotesapi`; this restores the public API without a new image.
2. Delete the gateway, SWA, two identities, their role assignments and the app registration.
3. Revert the workflow file.

## 14. Independent assessment

- **From scratch, what would I do?** For a public read-only list, I'd call the API directly with CORS. The gateway exists because the assignment requires Managed Identity, not because this data needs it.
- **Simplest correct solution?** The recommended one. Anything smaller drops real Managed Identity.
- **Without another paid service?** Yes, within the free grant.
- **What can be reused?** The environment, registry and running API. Not the existing identity (too much access) or the Entra setup (wrong tenant).
- **Is a server-side layer necessary?** Yes. A browser can't hold a managed identity.
- **Can Week-1 stay as deployed?** The image, yes. Its public access, no, if the proof is to be genuine.
- **What would be overengineering?** Azure SQL, SWA Standard, API Management, a new user sign-in system, or automated gateway deployment.
- **What is ambiguous?** "Connected through Managed Identity" doesn't say whether the API must *require* the token. I read it as yes. "No secrets" also conflicts slightly with SWA's deployment token.

## 15. Documentation
- [SWA plans](https://learn.microsoft.com/en-us/azure/static-web-apps/plans) · [Managed functions: identity unsupported](https://learn.microsoft.com/en-us/azure/static-web-apps/apis-functions) · [SWA identity for Key Vault](https://learn.microsoft.com/en-us/azure/static-web-apps/key-vault-secrets) · [Linked Container Apps need Standard](https://learn.microsoft.com/en-us/azure/static-web-apps/apis-container-apps)
- [Container Apps managed identity](https://learn.microsoft.com/en-us/azure/container-apps/managed-identity) · [Authentication](https://learn.microsoft.com/en-us/azure/container-apps/authentication) · [Entra setup, secret optional](https://learn.microsoft.com/en-us/azure/container-apps/authentication-entra) · [Auth settings reference](https://learn.microsoft.com/en-us/azure/templates/microsoft.app/containerapps/authconfigs)
- [Caller allowlist (App Service docs)](https://learn.microsoft.com/en-us/azure/app-service/configure-authentication-provider-aad) · [Container Apps billing](https://learn.microsoft.com/en-us/azure/container-apps/billing) · [CORS](https://learn.microsoft.com/en-us/azure/container-apps/cors)
- [SWA configuration](https://learn.microsoft.com/en-us/azure/static-web-apps/configuration) · [Deploy action inputs](https://github.com/Azure/static-web-apps-deploy/blob/v1/action.yml) · [GitHub OIDC](https://docs.github.com/en/actions/reference/security/oidc) · [Free account limits](https://learn.microsoft.com/en-us/azure/cost-management-billing/manage/avoid-charges-free-account) · [Security advisory](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)

## Decisions for you

1. **Close direct public access to the Week-1 API?** I recommend yes; it's what makes the proof genuine. If old links must keep working, the fallback is weaker evidence.
2. **Accept that the live site shows an empty list and no working sign-in?** I recommend yes, documented openly. Fixing it means a durable database and a backend redeploy.
3. **When does your trial end, and will you upgrade?** Please check in the Azure portal. If you won't upgrade, we should collect all evidence before that date.
4. **Allow the one workflow file at the repository root?** It's needed for CI/CD.
5. **Do you agree to the resources in section 8?** They'd be created only after you've reviewed the code.

Do you approve step 1 and step 2 of the sequence, meaning I write the code, configuration and tests inside `Day17/piece1` plus `.github/workflows/day17-swa.yml` and run them locally, with no Azure changes and no Git operations?
