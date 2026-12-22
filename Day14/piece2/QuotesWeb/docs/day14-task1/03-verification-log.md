# 03 — Verification log (Day 14 Task 1: reactive forms + accessibility)

`Day14/piece1/QuotesWeb` (Angular 21.2.28, `@angular/forms` 21.2.28, `axe-core` 4.14.1) against the unchanged `Day14/piece1/QuotesApi`.
Baseline commit `41af1af` (verified unchanged copy of Day13/piece2). Each item says who observed it: **[agent]** = run by the agent and its output read;
**[PENDING — user]** = not performed by the agent (no browser tool exists in the agent's session) and NOT claimed.

## 1. Baseline — [agent]
- Branch `day-14-task-1`, clean tree, HEAD `41af1af`. After `npm ci` the 46 inherited tests passed before any change (4 files).

## 2. POST /api/quotes contract (read from source, then confirmed against the running API) — [agent]
Through the Angular dev proxy (`:4200` → API `:5193`), temporary SQLite database, throwaway users:
| Case | Result |
|---|---|
| No token / garbage token | 401 |
| User without `quotes.write` | 403 |
| Wrong password at `/api/auth/login` | 401 "Invalid email or password." |
| `{}` | 400 `errors: {author:["Author is required."], text:["Text is required."]}` |
| author `"   \u0085"`, text `"\u3000\t"` | 400, both "required" (U+0085 and U+3000 are whitespace to .NET) |
| 201-char author, 1001-char text | 400 "must be at most 200 / 1000 characters." |
| 200 chars padded with spaces + U+0085, 1000 chars padded with U+3000 + newline | **201**, stored lengths 200 and 1000 (trimmed) |
| 200 chars + U+FEFF | **400** — .NET does not trim U+FEFF (JavaScript's `trim()` does), so the form must not either |
| `"  Ada Lovelace  "` / `"  Hello, world.  "` | 201, `Location: /api/quotes/2`, body `{"id":2,"author":"Ada Lovelace","text":"Hello, world."}` |

The .NET whitespace set in `quote-validation.ts` was enumerated from the runtime (`char.IsWhiteSpace` over all 65,536 UTF-16 units, .NET 10.0.404):
U+0009–000D, 0020, 0085, 00A0, 1680, 2000–200A, 2028, 2029, 202F, 205F, 3000. A test asserts the TypeScript predicate equals this list exactly.

## 3. Development seeding and users with different permissions — [agent]
`SeedDevUserAsync` (Development only) creates ONE user per start from `Seed:Email` / `Seed:Password` / `Seed:CanEditQuotes`, and only if that email does not exist.
So two users with different permissions need two starts against the same database with different `Seed__*` environment variables. Done that way, with no backend change and
no direct insert: run 1 seeded `reader@example.test` (`CanEditQuotes=false`), the API was stopped, run 2 seeded `writer@example.test` (`CanEditQuotes=true`).
A read-only `select` afterwards showed `1|reader|0` and `2|writer|1`. Environment variables override the project's user secrets, so no developer secret was used or read.
Credentials are random throwaway values kept in a mode-600 file in the session scratchpad; the database lives in the same scratchpad (outside the repository).

## 4. Automated tests — [agent]
`ng test --watch=false`: **7 files, 135 tests, all passing** (46 inherited + 89 new). `ng build` succeeds.
New: `quote-validation.spec.ts` (whitespace/boundary), `auth.service.spec.ts`, `quote-create.spec.ts` (33 tests), POST tests in `quotes-api.service.spec.ts`,
explorer-after-create tests in `quote-explorer.spec.ts`, and an App-level flow in `app.spec.ts` (sign in → create → list reload → View created quote → detail by id).
Coverage by requirement: validation (required, whitespace-only, 200/201, 1000/1001, trimmed counting, UTF-16 counting, U+0085, U+FEFF, U+3000); payload (trimmed body,
`Authorization: Bearer`, POST `/api/quotes`); states (empty, invalid, submitting, success, 400/401/403/500/503/network); duplicate prevention (click + second submit → exactly one
request); focus (first invalid field; stays on the button while submitting; email on 401/sign-out; password after a failed login; success message); read-only-not-disabled while
pending; merge of client and server errors; server error cleared by editing that field only; sign-out; password cleared; token never in localStorage/sessionStorage;
axe-core on the signed-out, invalid, submitting and success renderings (colour contrast disabled: jsdom has no layout, so it is a manual browser check).
Zoneless rendering: the component specs never call `fixture.detectChanges()`; they dispatch DOM events and `await fixture.whenStable()`.

## 5. Defect found by the agent's own tests (before any review) — [agent: tests]
**Second field's error was not rendered.** The component bumped a version signal from `FormGroup.events`. Angular re-emits a child's *touched* change on the group only when the
group's own flag flips, so after the first field was touched, blurring the second produced no group event; the zoneless OnPush template stayed stale (no error, no `aria-invalid`).
Reproduction: test "enforces 200 / 201 …" failed on first run (`expected '' to contain 'Text must be at most 1000 characters.'`; 1 failed, 129 passed). Fix: `watch()` also
subscribes to every control's own `events`. Regression test: "shows the error of a second field touched after the first one". This is the agent's own finding, not independent review.

## 6. Prettier
New files were formatted with the repository's `.prettierrc`. Baseline files that were not prettier-clean before (`quote-explorer.ts`, `quote-detail.ts`, `app.css`) were left alone.
The snapshot in `02-agent-output/` predates formatting.

## 7. Servers left running for manual checks — [agent] (stopped after the manual checks; see section 14)
API `http://localhost:5193` (reader + writer users, 10 quotes so page 1 is full and a new quote lands on page 2); web `http://localhost:4200` (`ng serve`, proxy `/api` → 5193).
Sign-in: writer → can add quotes; reader → signs in but POST gives 403. Credentials: see the scratchpad `env.sh` named in the final message.

## 8. (superseded by section 12 after the UI review)

---

# Review round 1 — layout defects and UI redesign

## 9. Genuine review findings (identified independently by Arjun in a manual browser review) — root cause [agent: measured]

**Finding R1: horizontal overflow.** Long unbroken author names and quote text made the quote cards wider than the viewport, so the whole page scrolled sideways.
**Finding R2: list overlaps the detail panel.** At wide widths the overflowing cards painted across the adjacent sticky detail panel.

Both reproduced in real headless Chrome 159 (DevTools protocol) on the running app, using quote #1 (200 × `a` author and 1000 × `b` text, no spaces). That quote was created during the
section-2 API verification and is kept deliberately:
| Viewport | page scrollWidth | cards wider than the list column |
|---|---|---|
| 360 | 1705 | 10 / 10 |
| 768 | 1807 | 10 / 10 |
| 1280 | 2063 (panel open: author row inside the panel extended to x = 2495) | 10 / 10 |

Root cause, isolated by injecting one CSS rule at a time and re-measuring:
1. **Primary: the author row.** `.card-foot` and `p.author` were flex containers. Their items keep the default `min-width: auto`, and the author name had no `overflow-wrap`, so the
   min-content width of the row was the whole 200-character name (about 1,650 px). The detail panel's author row had the same problem, so the panel scrolled sideways internally.
   The quote text already had `overflow-wrap: anywhere` and was not the cause.
2. **Amplifier: the list grid.** `ul.list` was `display: grid` with no explicit columns, so its implicit `auto` track was at least the cards' min-content width. The track grew past the
   `minmax(0, 1fr)` list column, the cards overflowed the column (R2: painted over the panel) and the viewport (R1).
   - Experiment A (only `.list { grid-template-columns: minmax(0,1fr) }`): cards stay in the column, but the author row still overflows inside card #1 and the page still scrolls (scrollWidth 1688 at 360 px).
   - Experiment B (only `overflow-wrap: anywhere; min-width: 0` on the author row items): scrollWidth equals the viewport at 360 and 1280 px, so this alone removes the overflow.
   - Both rules are applied (defence in depth). The defect existed from Day 13: the explorer markup and CSS were inherited unchanged; the Day 13 data never contained an unbroken long author.

Correction (no `overflow-x: hidden` on html/body; the layout check asserts that):
- Every grid track holding user text is `minmax(0, …)`: `.layout`, `.list`, `.card-foot` (`auto minmax(0,1fr) auto`). `min-width: 0` on `.list-col`, `.detail-col`, `.card`, `.author`, `.author-name`.
- `overflow-wrap: anywhere` on author names (card and panel), quote text and the success message. It lowers the min-content width, unlike `break-word`.
- Card previews: quote clamped to 3 lines, author to 2 lines. The full strings stay in the DOM and in `aria-label`s.
- Detail panel: a flex column bounded to the viewport. The header with Close stays fixed and only `.detail-body` scrolls vertically (`overflow-x: hidden` on that region only, after the wrapping fix).
- Wide layout: a fixed two-column grid `minmax(0,1fr) minmax(0,380px)` from 1024 px. This replaces the old `margin-inline: -160px` expansion. Below 1024 px the panel stacks above the list.

## 10. UI redesign (review request) — summary
- Off-white page (`#f8fafc`), white surfaces, slate text, blue accent. One container width (1120 px) for the header and the main content.
- Header: brand mark and "Quotes Explorer" (still the `h1`), plus authentication controls. Signed out: **Sign in** opens a native modal `<dialog>` (showModal: top layer, inert background, Escape).
  Signed in: avatar, truncated email (a 253-character email was tested) and **Sign out**. The brand is not a link, because a reload would drop the in-memory token.
- Page heading "Explore quotes" and a prominent **Add quote** button that opens the creation form in a modal `<dialog>`. The form is no longer permanently above the list.
  The QuoteCreate component stays mounted, so a draft survives closing and reopening the dialog and any authentication failure.
- Cards: quote mark, 3-line preview, initials avatar, author, `#id`, "View details" with a chevron. The selected card has an accent border and ring. Pagination: chevron buttons and a page pill (no invented totals).
- Detail panel: sticky beside the list (≥ 1024 px). A dashed placeholder is shown when nothing is selected, hidden on small screens.
- Loading skeletons in the card shape; empty, no-matches and error states with icons; a success state with an icon and "View created quote".
- Inline SVG only and no new UI dependency. Shared styles moved to `styles.css`, so component styles stay under the unchanged 4 kB `anyComponentStyle` budget. `angular.json` is unchanged.
- Motion: 150–200 ms fades and transitions, all reduced to about 0 under `prefers-reduced-motion`.

Behaviour kept: validation, server-error mapping, duplicate prevention, read-only while pending, payload trimming, 401/403 handling, request cancellation, search, pagination, detail selection,
focus return. The sign-in form was **extracted** (`SignInForm`, same markup and ids) so the header dialog and the Add-quote panel share it. An `idPrefix` input keeps the two instances' ids distinct.

Focus management (all verified, see sections 11–12): Add quote → sign-in email when signed out, otherwise Author; Close or Escape → back to Add quote; View created quote → dialog closes and
focus goes to the detail heading. Header Sign in → email; close → Sign in; successful sign-in → account status; Sign out → Sign in.

## 11. Defects found by the agent's own real-browser axe scan during the redesign (not review findings) — [agent]
Both were introduced by the redesign and fixed before this report:
- `scrollable-region-focusable` (serious): the new `.detail-body` scroll region had no focusable content, so a keyboard user could not scroll a 1000-character quote.
  Fix: `tabindex="0"`, `role="region"`, `aria-label="Quote content"`, plus a focus ring. Unit test added.
- `landmark-banner-is-top-level` (moderate): the sign-in dialog's `<header>` was outside any sectioning element and became a second banner landmark. Fix: `<div>`. Unit test added.

## 12. Verification after the corrections
**Automated, jsdom (Vitest): [agent]** 9 files, **159 tests, all passing** (the 135 from before plus 24 new). `ng build` succeeds with no budget warning.
- New: `auth-control.spec.ts` (8), `initials.spec.ts` (6), and new tests in `app.spec.ts`, `quote-explorer.spec.ts` (complete long values stay in the DOM, initials, placeholder) and `quote-detail.spec.ts`
  (complete 200/1000 values in the scrolling body; Close outside it; focusable named region).
- Changed: `app.spec.ts`. The inherited assertions (`h1` = "Quotes Explorer", explorer rendered) are kept; the create-flow test now goes through the dialog. All QuoteCreate tests pass **unchanged** after the sign-in extraction.
- jsdom has no `HTMLDialogElement.showModal`, so the App and AuthControl specs use a test-only shim (`shared/dialog-shim.ts`) that toggles `open` and fires `close`.
  The shim does not model the top layer or inertness. That is verified in Chrome below. **Unit tests and jsdom axe do not prove layout.**

**Rendered layout, real browser: [agent]** `scripts/layout-check.mjs` (`npm run check:layout`, `npm run check:layout:fixtures`) drives headless Chrome 159 through the DevTools protocol.
It uses Node's built-in WebSocket and no npm dependency. It measures, and exits 1 on any violation. At 360, 768 and 1280 px it checks:
- the list with the panel closed; the extreme quote opened by keyboard (Enter); Escape; a normal long quote; the Add quote dialog; the header sign-in dialog; with fixtures, also a 253-character signed-in email.

Assertions: page `scrollWidth` ≤ viewport; html/body `overflow-x` is not hidden or clip (overflow is not concealed); no element outside the viewport; every card inside the list column with no internal overflow;
previews ≤ 3 lines (the extreme card exactly 3); list and panel overlap area = 0 (side by side ≥ 1024 px, stacked above < 1024 px); the panel contains the complete 1000/200 characters, is no taller than the viewport,
has a vertically scrollable body with no horizontal scroll, and keeps Close in view; dialogs are `:modal`, inside the viewport, with focus inside and 14 Tab presses never reaching inert content;
Escape restores focus (to the card's View details button, or to Add quote); axe-core 4.14.1 injected into the real page, **including colour contrast**.
- Shown to catch the defect: against a pristine copy of the pre-fix code (`git archive` of 41af1af served temporarily on :4300, since stopped) it exits 1.
  It reports scrollWidth 1705/360 and 2063/1280, all 10 cards wider than the list column, and the detail body scrolling sideways (1654 > 318).
- Final results on the corrected code (the live API with the retained extreme quote, and the deterministic fixtures):
| Viewport | page scrollWidth | panel height (viewport 900) | extreme quote body visible/total | list–panel overlap | preview lines (cards 1–10) |
|---|---|---|---|---|---|
| 360 | 360 | 630 | 567 / 1635 px | 0 | 3 1 2 2 1 1 1 2 2 1 |
| 768 | 768 | 630 | 567 / 778 px | 0 | 3 1 1 1 1 1 1 1 1 1 |
| 1280 | 1280 | 860 | 797 / 1404 px | 0 | 3 1 1 1 1 1 1 1 1 1 |
  - Live: **PASSED**, 12 axe scans, 0 violations. Fixtures: **PASSED**, 15 axe scans, 0 violations (includes the 253-character email header at each width: page width = viewport).
- The agent also looked at screenshots at 360, 768 and 1280 px (list, panel with the extreme and a normal quote, both dialogs, header with a long email). That is a visual judgement, not a measurement.

## 13. Manual UI and accessibility evidence — **[user-confirmed]**
Performed by Arjun in a real browser (Chrome, macOS) against the running API and dev server, with the throwaway writer account. The screenshots are his, copied unchanged.
The agent viewed each one; the observations below are limited to what the screenshots show.

| # | Screenshot | What it shows |
|---|---|---|
| 1 | [UI_1](screenshots/UI_1.png) | Redesigned dashboard, signed out: header with brand and **Sign in**, "Explore quotes" heading with **Add quote**, search, summary "10 quotes on this page · Page 1", Refresh, cards, and the detail placeholder in the right column. |
| 2 | [UI_2](screenshots/UI_2.png) | Review findings R1/R2 corrected in a real browser: the extreme quote #1 (200-char author, 1000-char text, no spaces) wraps inside its card (3-line quote, 2-line author, ellipsis), is selected (accent border), and the detail panel beside it shows the full text wrapped within the panel. No horizontal scrollbar and no overlap is visible. |
| 3 | [UI_3](screenshots/UI_3.png) | Add-quote modal dialog (background dimmed), signed out, after submitting empty forms: "Email is required.", "Password is required.", "Author is required.", "Text is required.", with red invalid borders; counters 0 / 200 and 0 / 1000. (A Grammarly browser-extension icon appears inside the textarea; it is not part of the app.) |
| 4 | [UI_4](screenshots/UI_4.png) | Authenticated creation against the real API: header and panel show "Signed in as writer@example.test" with Sign out; the success message "Quote **#11** by Arjun was added." with **View created quote**; the form was reset afterwards. |
| 5 | [UI_5](screenshots/UI_5.png) | Narrow browser window (below the 640 px header breakpoint: the signed-in email collapses to the avatar; captured at Retina scale), signed in. Header, page heading, Add quote, search and the extreme quote card all fit the width; the card wraps with no visible horizontal overflow. |
| 6 | [UI_6](screenshots/UI_6.png) | macOS VoiceOver caption panel reading **"heading level 2, Quote details"** while quote #2 is open in the detail panel, i.e. VoiceOver announced the panel heading that receives focus when a quote is opened. |

What this evidence does **not** cover (not claimed):
- **VoiceOver:** one announcement only (the detail heading). Dialog names, field-error and success announcements, and the sign-in status were not checked with VoiceOver. This is not a comprehensive screen-reader audit.
- **Keyboard:** the screenshots do not show whether actions were performed by keyboard. A human keyboard-only pass is **not evidenced**. Keyboard focus behaviour was checked only by the agent's automated real-key-event checks in headless Chrome (section 12) and by unit tests.
- **Not manually exercised in the UI:** the 403 path (reader account; verified with curl in section 2 and by unit tests), session expiry or 401 during submit (unit tests), and 200–400 % zoom.
- **360 px:** the user's narrow-screen check was not at exactly 360 px. 360 / 768 / 1280 px were measured by the agent's layout check (section 12).

## 14. Environment clean-up — [agent]
After the manual checks, the agent stopped only the processes it had started for this task (API pid 30939 on :5193, `ng serve` pid 30985 on :4200). It then deleted the temporary SQLite database
and the scratchpad file holding the throwaway credentials and JWT signing key. The section-2/3 credentials therefore no longer exist anywhere, and quote #11 and the extreme quote #1 were deleted with the database.
Unrelated processes (e.g. another `QuotesApi` on :5199) were not touched.
