# Day 4 Task 2: coverage of the authentication code

Merged unit + SQLite + SQL Server 2022 runs, `QuotesApi` assembly only (EF migrations excluded, see `CI.md`).

| | Before (Task 1) | After |
|---|---|---|
| Whole application, lines | 671/703 = 95.45% | **700/701 = 99.86%** |
| Whole application, branches | 154/172 = 89.53% | **172/172 = 100%** |
| Auth + authorization, lines | 320/337 = 94.96% | **337/338 = 99.70%** |
| Auth + authorization, branches | 69/80 = 86.25% | **80/80 = 100%** |
| Tests (unit / SQLite / SQL Server) | 134 / 174 / 174 | 140 / 210 / 210 |

Auth scope: `Policies`, `QuoteOwnerAuthorization`, `CollectionOwnerAuthorization`, `AuthExtensions`, `AuthEndpointExtensions`,
`TokenService`, `RefreshTokenService`, `JwtOptions`, `EntraOptions`, `User`, `RefreshToken`, `QuoteOwner`.

## What happened to every previously uncovered branch
| Branch | Resolution | Bug the test protects against |
|---|---|---|
| `AuthExtensions` signing-key validation (`catch`) | `StartupConfigurationTests` (weak, short and non-base64 keys fail startup) | a weak or malformed JWT key accepted at startup |
| `AuthExtensions` Entra GUID validation | `StartupConfigurationTests` (tenant and client id checked independently; `common`, braces, no-hyphen forms) | wrong or multi-tenant authority accepted; only one of the two ids validated |
| `AuthExtensions` `OnTokenValidated` non-`ClaimsIdentity` / null principal | `EntraTokenValidatedTests` | an unconditional cast turning a validated token into a 500 |
| `SeedDevUserAsync` (all branches) | `DevUserSeedTests`; logic split into an overload taking environment/config explicitly (no behaviour change) | seeding outside Development, empty password, write permission granted by default, existing user modified or duplicated, plain-text password |
| `Program` `BadHttpRequestException` handler | `BadRequestHandlingTests` (framework throwing, as in Development) | bad input answered with 500, or the framework message leaked |
| `CollectionEndpointExtensions` remove-item `catch` | `CollectionApiTests.RemoveItem_QuoteNotInCollection...` | domain error escaping as 500 |
| `InfrastructureExtensions` provider/connection-string branches | unit `InfrastructureExtensionsTests` | silent fallback to the wrong database, SQL Server context not wired |
| `QuoteEndpointExtensions` / `QuoteRepository` delete not found | `QuoteRepositoryDeleteTests` (repository outcomes and a deterministic concurrent-delete race) | 204 and a false "Deleted" log for a delete this request did not perform |
| `CollectionRepository.DeleteAsync` | **removed**: no callers, no route, not part of any contract | dead code |
| `RefreshToken.Id` accessor (1 line) | left uncovered: an EF-managed key written through the backing field; no logic to test | n/a |

Each test was checked by temporarily injecting the bug above and confirming it failed (then restoring the code).
