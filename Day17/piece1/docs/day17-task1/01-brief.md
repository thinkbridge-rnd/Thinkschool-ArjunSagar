# Brief

| | |
|---|---|
| Target | `https://blue-sky-01c2fbf00.5.azurestaticapps.net` (assigned by Azure on creation) |
| Week-1 API | `https://quotesapi.wonderfulplant-3fd38584.centralindia.azurecontainerapps.io` |
| Endpoints | `GET /api/quotes?page&size` → `[{id, author, text}]` · `GET /api/quotes/{id}` · `POST /api/quotes` `{author, text}` · `POST /api/auth/login` `{email, password}` → `{access_token, refresh_token, expires_in}` · `POST /api/auth/logout` `{refresh_token}` |
| Auth | Managed Identity, no client secret |
| Custom domain | Intentionally not used; the assignment asks for one, so this requirement is **not** met |

The direction as given:

---

# Day 17 Task 1 — Final implementation direction

Proceed with the simplest maintainable, fully cloud-hosted implementation that satisfies the original assignment.

## 1. Repository and scope

- Repository: thinkbridge-rnd/Thinkschool-ArjunSagar.
- Branch: day-17-task-1.
- Baseline commit: 3c07966.
- Working directory: Day17/piece1.
- Use the existing QuotesWeb and QuotesApi applications as the complete application snapshot.
- Preserve every earlier task folder.
- The root-level Day 17 deployment workflow is approved.

## 2. Critical clarification: backend version compatibility

Our existing Azure Container App was deployed during Week 1. Since then, we have completed additional backend tasks during Week 2 and developed the Angular frontend against later backend snapshots.

Your earlier inspection also suggested that the deployed image may predate Day 5 Task 6.

Before proceeding:

- Identify the exact deployed backend version as reliably as possible.
- Compare the deployed backend against Day17/piece1/QuotesApi.
- Identify differences in endpoints, request/response contracts, authentication, authorization, database schema, migrations, configuration and dependencies.
- Inspect the actual database provider and persistence configuration.
- Verify which endpoints the latest Angular application actually consumes.
- Distinguish internal performance improvements from breaking API or database changes.
- Do not assume that migrations are necessary or unnecessary without inspecting the actual migration history and schema.

If the existing deployment is fully compatible, explain why redeployment is unnecessary.

If meaningful differences exist, recommend deploying the latest consolidated backend as a new revision of the existing Azure Container App, preserving its URL and infrastructure wherever possible.

Do not deploy experimental performance-task snapshots or blindly overwrite the existing application.

## 3. Required deployment architecture

Deliver a fully cloud-hosted application:

- Angular 21 frontend on Azure Static Web Apps Free.
- Actual Quotes API on Azure Container Apps.
- Genuine Managed Identity authentication for API integration.
- No stored client secret for Managed Identity authentication.
- The smallest supported cloud-hosted gateway if technically required.
- Existing Azure infrastructure reused wherever possible.
- GitHub Actions CI/CD.
- Default azurestaticapps.net URL, with the custom-domain deviation documented.
- No locally running frontend or backend required after deployment.

Do not introduce Azure SQL, API Management or other infrastructure unless an explicit requirement makes it necessary.

## 4. Functional and security requirements

Preserve the latest application's existing functionality, including:

- Quote listing, search and pagination.
- Quote details and routing.
- Sign-in and sign-out.
- Quote creation and validation.
- Loading, empty, error and retry states.
- Existing authorization and ownership checks.
- Signal Forms and state management.

Investigate the existing temporary SQLite database and lack of deployed users. Recommend the simplest secure approach to making the deployed application functional.

Do not weaken authentication, expose credentials, bypass ownership checks or grant anonymous users write permissions.

If backend redeployment is necessary, verify and address the identified dependency vulnerability with the smallest appropriate change.

## 5. Azure costs and deployment restrictions

- Reuse the existing Container Apps environment, registry and API resource wherever practical.
- Prefer free tiers and consumption-based resources.
- Confirm remaining trial credit and expiry.
- Do not upgrade the subscription, purchase a domain or introduce paid services without approval.
- Do not modify or migrate existing cloud data without approval.
- Preserve the previous backend image and provide a rollback procedure.

## 6. Verification and evidence

Complete the assignment's actual deliverables:

- Live frontend URL.
- Real API integration using our actual endpoints and fields.
- Managed Identity token acquisition and genuine API-side validation.
- Failed-token handling.
- No stored client secret.
- Working CI/CD pipeline.
- Lighthouse score of at least 95 on the deployed application.
- Loading, error and empty-state verification.
- Original implementation brief and generated configuration/code.
- Short verification log.
- One genuine independent review finding and its correction.
- Explanation of what breaks if the API authentication or endpoint contract changes.

Use focused, meaningful tests. Do not unnecessarily repeat unrelated historical tests.

## 7. Execution

Proceed with the minimum necessary local implementation and testing of the approved architecture.

First report your backend compatibility findings and whether redeployment is actually required. If a backend upgrade is necessary, explain exactly what would change and recommend the safest, simplest deployment sequence.

Stop before creating Azure resources, changing existing cloud configuration, migrating databases or deploying.

Generate Day17_Task1_Review.txt on my Desktop for independent review.

Do not stage, commit, push or merge. I will perform Git operations myself. Do not add AI attribution or co-author trailers.
