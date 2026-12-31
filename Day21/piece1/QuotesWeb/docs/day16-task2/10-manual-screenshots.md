# Manual screenshots

Run from `Day16/piece2/QuotesWeb`. Both commands use a new temporary database and print a temporary login; Ctrl+C removes everything.
Run `npx ng build` first. Keep the password out of the screenshots. They are in `screenshots/`, in the formats in which they were captured (PNG and WebP). The results are in
`08-verification-log.md` §10.
Keep DevTools → **Network** open, filter **Fetch/XHR**, "Disable cache" ticked.

**A. Empty library:** `CHECK=state KEEP=1 scripts/routing/run-routing-check.sh`

| File | Steps | Must be visible |
|---|---|---|
| [`UI_1.png`](screenshots/UI_1.png) | Open `http://localhost:4300/quotes`. Select the `quotes?page=1&size=10` request → Response | "No quotes yet"; the response `[]` |

Press Ctrl+C, then start the seeded library.

**B. 24 quotes (#4 is deleted):** `KEEP=1 scripts/routing/run-routing-check.sh`

| File | Steps | Must be visible |
|---|---|---|
| [`UI_2.webp`](screenshots/UI_2.webp) | Open `http://localhost:4300/quotes` and wait for the list. Set throttling to **3G**, then click **Refresh** three times quickly and capture at once | Skeleton and "Loading quotes…"; two `quotes?page=1` rows "(canceled)", the last one pending |
| [`UI_3.webp`](screenshots/UI_3.webp) | **No throttling**, Refresh, search `zzz` | "No matches on this page" and "0 of 10 on this page match" (compare with UI_1) |
| [`UI_4.webp`](screenshots/UI_4.webp) | Clear search. Throttling **Offline**, click **Next**, wait about 2 s | "Couldn't load quotes", "Page 2", three failed `page=2` attempts |
| [`UI_5.png`](screenshots/UI_5.png) | **No throttling**, click **Retry** | Page 2 loaded; the new request is `page=2`, not `page=1` |
| [`UI_6.webp`](screenshots/UI_6.webp) | Previous. Sign in, **Add quote**, author `AAA`, submit | Success message; `POST /api/quotes` 201, followed by a new `GET …page=1` |
| [`UI_7.png`](screenshots/UI_7.png) | Close the dialog, click **Next** twice | Quote **#26** by `AAA` last on page 3: the API orders by id |

Optional: on page 3 type `AAA` in the search, sign out, click **View details** (you are sent to `/sign-in`), then **Back to quotes**. Page 3 and the
search are kept, and one new `page=3` request is sent.
