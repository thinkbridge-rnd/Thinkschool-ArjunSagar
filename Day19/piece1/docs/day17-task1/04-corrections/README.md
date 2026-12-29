# Corrections to the original output

`03-agent-output/` holds the files as first written, before anything was compiled or tested (`SHA256SUMS`).

**C1: a missing managed identity kept the caller waiting for more than a minute.** The original gateway called
`GetTokenAsync` with no time limit, assuming a failure would be quick. Running the real container image without an identity
endpoint showed otherwise: no answer after 60 s, because Azure.Identity keeps retrying. The unit tests could not see it: their
fake credential failed at once. Now limited to 10 s (`GatewayOptions.TokenTimeout`), then 503; measured 10.3 s on the image.
Test: `ManagedIdentityThatNeverAnswers_Is503_WithinTheLimit`. Before: `C1-before_QuotesApiProxy.cs.txt`.

Found by the agent's own testing.

**C2: the timeout stopped at the response headers (independent review finding).** The owner's review pointed out that
`HttpClient.Timeout` does not cover reading the body when `ResponseHeadersRead` is used. The original code assumed it did.

| | |
|---|---|
| Reproduced first, on unchanged code | `C2-failing-output.txt`: 4 of 5 new tests failed. A stalled body hung past the 0.5 s test timeout until the test gave up after 5 s. A body that broke off left `Retry-After: 77` of the abandoned answer in the 502, or dropped the connection |
| Correction | one argument: `ResponseContentRead`. The timeout (100 s) now covers the complete answer, and nothing is copied before it is complete. Answers are small (at most 100 quotes) |
| Result | `C2-passing-output.txt`: 24 of 24. Stalled body 504, broken body 502, both with clean headers and a complete problem body |
| Cancellation | worked before and still does: a browser that leaves cancels the API call, also during the body |
| Before | `C2-before_QuotesApiProxy.cs.txt` |

**C3: runbook and workflow (same review).** The runbook had placeholders that zsh cannot run (`Demo__Email=<demo e-mail>`), replaced
the running revision before Managed Identity was proven, and the workflow was only held back by missing variables. Now every
block runs as pasted, the new revision is proven with the real token while the old one keeps all traffic, and the deploy job is skipped
until the last step enables it; it then also checks the gateway first. Before: `C3-before_DEPLOY.md.txt`; the original workflow is in `03-agent-output/`.

**C4: "the live database is empty" was not proven (same review).** `GET /api/quotes` returning `[]` shows only that no visible quote exists.
Users, collections, refresh tokens and deleted quotes were never inspected. What is established: the file is on the container's own disk, no
volume is mounted, and on 25 December no container was running, so no database file existed at that moment.

**C5: direct API clients were locked out (owner's review).** The first version refused every `/api` call that did not come from the gateway,
including signed-in curl and Postman users of the Week 1 and 2 endpoints. The assignment requires the site's call to carry a managed
identity token, not that nothing else may call. Now a request needs the gateway's token **or** a valid user token; login, refresh and logout
stay open. A bad gateway token is always refused, also next to a valid user token. Scopes and ownership are unchanged. Remaining difference:
direct anonymous reads now get 401. Before: `C5-before_GatewayAuthExtensions.cs.txt`. Tests: `GatewayAuthTests` (16); live: `07-live/`.

**C6: the gateway check ran too early (caught by the runbook during deployment).** Right after the gateway was pointed at the new API, its old
revision still answered, with the old API's `[]`, and a bare "200" looked like success. The check of issuer, audience and caller printed
`STOP`. Repeated once the new revision was active: 12 seeded quotes and all three values correct. The runbook now waits.
