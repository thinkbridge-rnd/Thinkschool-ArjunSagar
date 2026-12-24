# Original generated output (before tests, review or corrections)

These 12 files are byte-identical copies of the production code exactly as it was first written for phase 2. They were
copied **before** anything was compiled, any test ran or any review happened. They are named after their source path
(`src/app/http/api-error.ts` → `src_app_http_api-error.ts.txt`). Do not edit them; later corrections go in the source
tree and are listed in `../04-verification-log.md`.

| Snapshot | What it is |
|---|---|
| `src_app_http_api-error.ts.txt` | `ApiError` and `toApiError()`, the typed, defensive mapping of HTTP failures |
| `src_app_http_auth.interceptor.ts.txt` | `authInterceptor` and `AUTH_SESSION`. Attaches the bearer token to POST /api/quotes only (same origin, exact normalized path and method). |
| `src_app_http_retry.interceptor.ts.txt` | `retryInterceptor`, `RETRY_POLICY`, `retryDelay()` and `parseRetryAfter()` |
| `src_app_http_error-mapping.interceptor.ts.txt` | `errorMappingInterceptor` |
| `src_app_http_provide-api-http.ts.txt` | `provideApiHttp()`, the ordering auth → error mapping → retry |
| `src_app_app.config.ts.txt` | Uses `provideApiHttp()` |
| `src_app_auth_auth.service.ts.txt` | A numbered `AuthSession`, `session()` |
| `src_app_auth_sign-in-form.ts.txt` | Login errors read from `ApiError` |
| `src_app_quotes_quotes-api.service.ts.txt` | `createQuote(body)`: no token parameter and no hand-built header |
| `src_app_quotes_quote-explorer.ts.txt` | `describeError` reads `ApiError` |
| `src_app_quotes_quote-detail.ts.txt` | The 404 check uses `ApiError.kind === 'notFound'` |
| `src_app_quotes_quote-create.ts.txt` | `onFailure` reads `ApiError`. The stale-401 check compares session ids. |

SHA-256, recorded when the snapshot was taken (`shasum -a 256 -c` against this list passes):

```
7a4561506b717d0d3685cc3b78f4c485e3f69b793102bf82b5b37cbd031b525d  src_app_app.config.ts.txt
28de832e84ad27b4115147594ee4a1b3311bc0588a3f2c13c6241e3f9f9995ee  src_app_auth_auth.service.ts.txt
3e176590042129d5e4514a5f6d38862c154b49bbf840f3cc005fda9d50ce5c9e  src_app_auth_sign-in-form.ts.txt
7825485f87559e3a77887eb2d04ac69b493e3192a763101fa9b6b78042229a3d  src_app_http_api-error.ts.txt
6bb4b5cc0a58ca4bf93806848bdf4260c223e823c7d038afb6cce776cae8cd78  src_app_http_auth.interceptor.ts.txt
4601753450e692712e7ea0607b67143e7fa1acf4b71ce5473a8ead3b927b6e02  src_app_http_error-mapping.interceptor.ts.txt
81d62c1874fa5920cc91be7457122d8f26bbf83b54878228a3e985dddbb0d64f  src_app_http_provide-api-http.ts.txt
0d7db02c3a7248260f132e879bbb7b2320656248d289044681bbe8a2dc86fa11  src_app_http_retry.interceptor.ts.txt
4161eef37ea097bfdcd9d5f2902fa4db43cb0e7de3c13d92dc4328976fa2f040  src_app_quotes_quote-create.ts.txt
28ae285a6b19fa0de829a4309e9c1740909b285c1fa9be93df0a76da19b61aac  src_app_quotes_quote-detail.ts.txt
6a37bc73655ad67f3ae9cd72a4e9c836501de5df825bfec43e206a63465141a1  src_app_quotes_quote-explorer.ts.txt
006ba06c07d3360d52304f09c0a665feccf2e97e9dc5a1fd373c018fcb2cb5c0  src_app_quotes_quotes-api.service.ts.txt
```
