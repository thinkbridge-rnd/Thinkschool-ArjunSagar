# API contract changes — Day 3 Task 3

## Collection endpoints now require authentication

| Endpoint | Auth | Success |
|---|---|---|
| `GET /api/collections/{id}` | none (public, unchanged) | 200 |
| `POST /api/collections` | policy `can-edit-quotes` | 201 |
| `POST /api/collections/{id}/items` | `can-edit-quotes` + `can-modify-own-collection` | 200 |
| `DELETE /api/collections/{id}/items/{quoteId}` | `can-edit-quotes` + `can-modify-own-collection` | 204 |

Failures: `401` missing/invalid/expired token, `403` missing `quotes.write` or not the collection's owner
(also for legacy collections, see below), `404` unknown collection, `400` domain rule violations.
Login, refresh and logout are unchanged (anonymous; they use their own credentials).

## Request: `POST /api/collections`

Before: `{ "name": "...", "ownerId": 1 }`
After:  `{ "name": "..." }`

`ownerId` is no longer part of the contract. A client that still sends it (or `owner`, `createdBy*`) is not
rejected, but the value is ignored: the owner is always the caller's validated token identity
(issuer + `sub` for internal tokens, issuer + `oid` for Entra tokens).

## Response: collection JSON

`ownerId` is no longer returned. Ownership fields (`createdByIssuer`, `createdBySubject`) are never serialized.
Response shape is otherwise `{ id, name, items: [{ quoteId, addedAt }] }`.

## Data / migration (`AddCollectionOwnerIdentity`)

* Adds nullable `CreatedByIssuer` / `CreatedBySubject` to `Collections`. No rows are rewritten.
* The legacy `OwnerId` column is kept untouched (new collections store 0).
* Collections created before this change have no verified owner: they stay readable (`GET`) but add/remove
  item is denied (403) for every caller until an explicit data decision assigns an owner.

# Database providers and test commands — Day 3 Task 7

The API runs on SQLite by default (local development, `quotes.db`) and can run on SQL Server (`Database:Provider`
= `SqlServer`). EF migrations are provider-specific, so each provider has its own context and migration set:

| Provider | Context | Migrations |
|---|---|---|
| `Sqlite` (default) | `QuotesDbContext` | `Migrations/` |
| `SqlServer` | `SqlServerQuotesDbContext` (inherits the whole model) | `Migrations/SqlServer/` |

Existing SQLite migrations and databases are untouched. Because there are now two contexts, `dotnet ef` needs `--context`:

```
# SQLite (unchanged behaviour)
dotnet ef migrations add <Name> --context QuotesDbContext

# SQL Server (tooling runs through the app host; the connection string is never opened to generate migrations)
Database__Provider=SqlServer ConnectionStrings__DefaultConnection="Server=(local);Database=x;TrustServerCertificate=True" \
  dotnet ef migrations add <Name> --context SqlServerQuotesDbContext --output-dir Migrations/SqlServer
```

Integration tests choose the provider with `TEST_DB_PROVIDER` (unset or `Sqlite` = in-memory SQLite, no Docker;
`SqlServer` = one SQL Server 2022 Testcontainers container per run, one fresh database per test).
