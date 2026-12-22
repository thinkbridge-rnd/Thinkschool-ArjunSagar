# Day 14 Task 2 — Signal Forms preview: verification log

Scope: the create-quote form (`src/app/quotes/quote-create.*`) moves from Reactive Forms to the experimental Signal
Forms API in `@angular/forms/signals`. The sign-in form stays on Reactive Forms. The backend is unchanged.
Labels: **[agent]** = performed and observed by the coding agent; **[pending — user]** = not yet performed by a human.

## 1. Baseline — [agent]
- `git archive 20879d4:Day14/piece1` extracted to `Day14/piece2`. All 256 tracked entries match `Day14/piece1` in path,
  mode and blob hash; the committed tree is identical (`b310cc4091f8` for both). Ignored build output, `node_modules`,
  databases and secrets are not in a `git archive`, so none were copied.
- Baseline committed as `0f274e8` (only `Day14/piece2`); working tree clean afterwards.
- `npm ci` from the existing lockfile; `@angular/forms` 21.2.28. `package.json`, `package-lock.json` and
  `angular.json` are unchanged by the migration. No new dependencies.

## 2. API verified in the installed 21.2.28 declarations and implementation — [agent]
Read from `node_modules/@angular/forms/types/signals.d.ts`, `_structure-chunk.d.ts` and `fesm2022/*.mjs`; every symbol
is marked `@experimental 21.0.0`.

| Used | Verified behaviour that the design depends on |
|---|---|
| `form(model, schema, { name })` | The `WritableSignal` model is the source of truth; returns a `FieldTree` (`form.author`, `form.text`). |
| `schema()`, `validate()`, `metadata(path, REQUIRED, …)`, `requiredError()`, `maxLengthError()` | Custom rule per field; `REQUIRED` metadata makes `[formField]` write the native `required` attribute without adding a validator. |
| `FieldState`: `value`, `errors`, `invalid`, `touched`, `dirty`, `submitting`, `reset(value?)`, `focusBoundControl()` | All signals. `reset()` marks untouched and pristine recursively and optionally sets the value. |
| `[formField]` (`FormField` directive) | Writes `name`, `required`, `readonly`, `disabled`, `min/max(length)` only when they change. Does **not** write `aria-invalid` or `aria-describedby`. |
| `submit(form, { action, onInvalid })` | Returns `false` immediately while already submitting; marks all fields touched; runs `action` only if not invalid, else `onInvalid`; `submitting()` is true while the action runs; the action's returned errors are attached to their fields **before** `submit()` resolves. |
| Submission errors | Held in a `linkedSignal` keyed to the field's value: editing that field drops them, other fields keep theirs; they are listed after the field's own validation errors. |

Not used, with the reason found in the source:
- built-in `required()`: empty means only `''`, `false`, `null`, so `"   "` would pass (the API rejects it).
- built-in `maxLength()`: counts the untrimmed value and makes `[formField]` write `maxlength`, which stops typing at the
  limit and counts surrounding whitespace (Task 1 deliberately avoided `maxlength`).
- schema `readonly()`: `shouldSkipValidation = hidden || disabled || readonly`, and a read-only field reports
  `touched()`/`dirty()` false (`isNonInteractive`). See section 4.
- `form[formRoot]`: calls `submit()` itself with no hook after it resolves, so the component could not clear stale
  feedback first or focus the first invalid field after server errors are attached. A `(submit)` handler is used.

## 3. Implementation — [agent]
- `quote-validation.ts`: `quoteSchema` — per field, `REQUIRED` metadata plus one `validate()` rule on the
  .NET-trimmed value (`dotnetTrim`, unchanged) producing `required` or `maxLength` with the existing messages. One rule
  → at most one error per field, so no duplicate message. `maxTrimmedLength` removed (no remaining user);
  `requiredTrimmed` kept for the sign-in form.
- `quote-create.ts`: `form(signal<QuoteDraft>(…), quoteSchema, { name: 'quote' })`. Removed: `NonNullableFormBuilder`,
  `watchForm` + version signal, `valueChanges` server-error clearing, `serverErrors` signal, `applyServerErrors`
  (`setErrors` merge), `#authorInput`/`#textInput` view children.
- Submission (`onSubmit`): `preventDefault` → return if submitting → clear `submitError` and success (every attempt,
  valid or not) → `await submit(form, { action, onInvalid })` → if the action returned field errors or the form was
  invalid, focus the first invalid field after the next render (`focusBoundControl`).
- Action: signed out → existing notice + focus email, no request. Otherwise the payload snapshot (trimmed) is POSTed with
  the existing `takeUntilDestroyed(destroyRef)` pipe inside a Promise: `next`/`error` resolve with the outcome,
  `complete` (also caused by destruction, which unsubscribes and so cancels the HTTP request) resolves with no errors.
  400 → server messages returned as `{ kind: 'server', message, fieldTree }`; 401/403/5xx/network unchanged.
- Template: `novalidate (submit)="onSubmit($event)"`; `[formField]` replaces `formControlName`; the existing
  `[readOnly]`, `aria-readonly`, `aria-invalid`, `aria-describedby`, error lists and counters are kept; no visual change.

## 4. Corrections and findings
**Before any test** the component, template and schema were snapshotted to `02-agent-output/`.

| # | Finding (how found) | Correction |
|---|---|---|
| C1 | Schema `readonly()` skips validation and reports `touched`/`dirty` false while read-only (source, section 2). This is the case the user's correction anticipated. | Kept the explicit `[readOnly]="submitting()"` binding (it compiles next to `[formField]`; NG8022 rejects only `[readonly]`/`[attr.readonly]`/the static attribute). Because the schema has no `readonly()` rule, the directive writes `readonly` once (off) and never again, so the binding is the only writer. Assertions added to the submitting-state test. **Measured**: with schema `readonly()` instead (mutation M4), the existing 38 tests all passed — the difference is not visible through the UI, because a form is only pending when valid — and the new assertion failed (`touched` false while pending). |
| C2 | Own test: `submit()` releases `submitting` a few microtasks after cancellation; the test asserted synchronously. | Test waits one macrotask. Component unchanged. |
| C3 | **Real-browser check** (section 6): after a success submitted with Enter from a field, the reset form showed "Author is required.". Focus moving to the success message blurred the reset field, which marks it touched. **Also present in the Day 14 Task 1 Reactive Forms version**: the same script against `Day14/piece1` (served temporarily on :4300, since stopped; piece1 not modified) failed the same check. Not caught by unit tests because none submitted from a focused field. | `reset()` again after focus has moved to the success message (`quote-create.ts`, `onCreated`). Regression test added; it failed before the fix (`touched` true) and passes after. |

| C4 | **Independent review finding**: the 401 handler signed out the *current* session even when the rejected request had been sent with an earlier access token. **Reproduced** by a regression test before any fix: submit with token A (`tok-abc`), Sign out and sign in again with token B (`tok-new`) while the POST is pending, then answer the original POST with 401 → the test failed (the panel showed the sign-in form and "Your session has ended"; session B had been signed out). The same unconditional `signOut()` is in the Day 14 Task 1 code (`Day14/piece1/.../quote-create.ts:204–205`, by inspection; not changed). | `send()` passes the token the request was sent with to `onFailure`; on 401 the session is ended only if that token is still `auth.accessToken()`. Otherwise the current session is kept, the draft is kept and the alert reads "Your quote was not added because you signed out while it was being sent. Your quote is kept; try again." The existing 401 behaviour (same token → sign out, notice, focus email, draft kept) is unchanged and its test passes unchanged. **Regression result**: the new test passes — session B stays signed in, no session-ended notice, values kept, and a retry is sent with `Bearer tok-new`. |

Snapshot vs final source: C3 and C4 only (`diff` of `02-agent-output/*.txt` against `src/app/quotes/*`); the template and
schema are identical to the original output. No review defect was invented; C1 is a design decision, not a defect.

Mutation checks of the new tests (each source change reverted, hashes verified identical afterwards):
M1 focus decided inside the action (before errors are attached) → 2 tests fail; M2 no `takeUntilDestroyed` → the
cancellation test fails; M3 no clearing of the previous outcome → the lifecycle test fails; M4 see C1.

## 5. Automated tests and build — [agent]
- `ng test`: **9 files, 168 tests, all passing** (Task 1: 159), run once after C4. Create-form spec: 33 → 39 test definitions; the existing 33 were
  kept, 5 lines changed from the Reactive API (`controls.x.setValue` → `form.x().value.set`, `.errors` → `errors()` kinds).
  New: pristine → dirty → touched and reset; stale-feedback clearing on an invalid attempt; real cancellation on
  destroy; focus on a field invalid only through a server error; C3; C4. Added assertions: native `required`,
  `novalidate`, required message shown exactly once, field state live while pending (C1).
- Schema spec: the 6 `maxTrimmedLength` cases ported to `quoteSchema` (same boundaries: 200/201, 1000/1001, padding,
  U+FEFF, emoji = 2 units, inner whitespace), plus required cases, `required()` metadata with no `maxLength`, and one
  error per field (19 test definitions in the file; `it.each` expands them).
- Zoneless: no test calls `detectChanges()`; all drive DOM events and await `whenStable()`.
- `ng build` (production, after C4): success, **no budget warnings**, budgets unchanged. main 283.82 kB raw / 74.46 kB transfer,
  styles 6.67 kB (Task 1: main 246.78 kB). The +37 kB is the Signal Forms runtime shipped alongside Reactive Forms,
  which the sign-in form still uses.

## 6. Real API and browser verification — [agent]
Environment: `Day14/piece2/QuotesApi` (Development) on :5193 with a scratchpad SQLite database, a generated JWT
signing key and two throwaway users seeded by the existing Development mechanism (two starts:
`1|reader@example.test|0`, `2|writer@example.test|1`); `ng serve` on :4200 proxied to it. Credentials exist only in a
mode-600 scratchpad file and are not in this repository.

curl: no token → 401; reader → 403; `"   "` / `"\u0085\u3000"` → 400 `Author is required.` / `Text is required.`;
201-char author → 400 `Author must be at most 200 characters.`; 200 chars padded with spaces and U+0085 → 201 stored
with length 200; `Location: /api/quotes/2`. The server's messages are word-for-word the client's, so the form
de-duplicates them per field.

Headless Chrome 159 driving the real form (a scratchpad CDP script; network observed with `Network.*`): **22/22 checks**
- empty submit: 0 POSTs, focus on Author, "Author is required." / "Text is required." once each, `aria-invalid` and
  `aria-describedby` set, native `required` + `novalidate`;
- whitespace-only (U+3000, U+0085) submitted with **Enter**: 0 POSTs, required errors, counter `0 / 200`;
- **reader account**: exactly one POST → **403**, alert "Your account does not have permission to add quotes.", draft
  kept, fields editable again, still signed in;
- sign out, sign in as writer (draft kept); with 1.5 s added latency: stale 403 message cleared on the new attempt,
  fields `readOnly` + `aria-readonly`, button `aria-disabled` and "Adding…"; a second click and Enter while pending →
  still **exactly one POST → 201**; payload trimmed; "Quote #13 by Signal Forms was added." focused; form reset with no
  error (after C3); View created quote closes the dialog and the detail panel shows Quote #13.

The browser checks above were run before C4 and were not repeated after it (C4 only changes the 401 branch, which
the browser run does not reach); C4 is verified by the unit tests.

Existing `npm run check:layout` (live data incl. a 200/1000-character unbroken quote) and `check:layout:fixtures`:
**PASSED** — 360/768/1280 px scrollWidth = viewport, overlap 0, bounded detail panel, `:modal` dialogs, Tab containment,
Escape focus restore; axe-core in the browser incl. contrast: **0 violations** (12 + 15 scans).
Backend tests were not rerun: no backend file changed.

## 7. Signal Forms vs Reactive Forms in this component
Where Signal Forms simplified **our** code:
1. **Zoneless rendering without a bridge.** Task 1 needed `watchForm()` (merging the group's and every control's
   `events`, because `FormGroup.events` misses a second control's touched change — a defect found in Task 1) plus a
   version signal read by every `computed`. Field state is now signals; that bridge is gone from this component.
2. **Server errors.** `setErrors({...errors, server: true})`, a `serverErrors` signal and per-control `valueChanges`
   subscriptions to clear them are replaced by returning errors from the submit action: Signal Forms attaches them per
   field, keeps the field's own errors, and drops them when that field's value changes.
3. **Submission lifecycle.** `submit()` gives the touched-marking, the validity gate, the in-flight flag and the
   duplicate-submit guard; `status` no longer has a `'submitting'` state to keep in sync.
4. **Focus.** `focusBoundControl()` replaces two `viewChild` element references.
5. **Typed model.** The draft is a plain `QuoteDraft` signal; reading the payload is `form().value()`.

Where it was limited or less convenient (verified, 21.2.28):
1. **Experimental.** Every API is `@experimental 21.0.0`; `"@angular/forms": "^21.2.28"` allows a later 21.x with
   changes. The lockfile pins 21.2.28 today.
2. **Built-in validators do not fit a trimmed contract** (section 2): custom `validate()` rules were needed, and the
   `REQUIRED` metadata had to be set separately to keep native `required` semantics without a duplicate error.
3. **`readonly()` changes validation and interaction state**, so the read-only-while-pending behaviour stays an
   explicit binding, and NG8022 forbids the lowercase forms of that binding on `[formField]` elements.
4. **ARIA is still manual.** `[formField]` writes no `aria-invalid`/`aria-describedby`; the `computed` field views and
   bindings are the same as before.
5. **Submit is Promise-based.** Keeping real RxJS cancellation needs a Promise wrapper around the Observable, and focus
   after server errors needs code after `await submit()` (so `form[formRoot]` could not be used).
6. **`submit()` releases asynchronously** (C2) — tests must wait for it.
7. **Two form engines in one app**: +37 kB main bundle while the sign-in form stays on Reactive Forms.
8. **Neither API prevented C3 or C4** — both defects are in component logic and existed in the Reactive Forms version.

Line counts (component + schema): 286 + 47 (Reactive) → 274 + 81 (Signal Forms). The component lost its bridging code;
the schema gained the Signal Forms rules and their explanation. This is not claimed as a size win.

Parity: claimed only for what section 5 and 6 tests and checks exercise. Not verified: screen reader output, a human
keyboard-only pass, zoom, a real expired-token 401 in the browser (unit-tested), a real 400 with server field errors in
the browser (client validation prevents it; unit-tested).

## 8. Manual verification evidence — **[user-confirmed]**
Screenshots taken by Arjun in VS Code and Chrome against the running Task 2 servers; copied unchanged.
Observations recorded as confirmed by the user; the agent viewed each screenshot.

| # | Screenshot | User-confirmed observation |
|---|---|---|
| 1 | [UI_1](screenshots/UI_1.png) | The Signal Forms implementation in `quote-create.ts`: `signal<QuoteDraft>`, `form(this.draft, quoteSchema, …)` and the `computed` field state (`submitting`, `authorView`, `textView`, length counters). |
| 2 | [UI_2](screenshots/UI_2.png) | Empty submission: "Author is required." and "Text is required." shown, focus in Author; Chrome DevTools shows `required`, `aria-invalid="true"` and `aria-describedby="quote-author-hint quote-author-error"` on `#quote-author` (and `novalidate` on the form). |
| 3 | [UI_3](screenshots/UI_3.png) | Successful creation of quote **#16** as the writer: `quotes` request **201** in the Network tab, the confirmation "Quote #16 by Arjun Sagar was added." with View created quote, and the form reset (empty, 0 / 200, 0 / 1000) without validation errors. |

No other manual checks are claimed (no screen reader, keyboard-only pass, zoom, or manual 403/401 check).

After merging to `main`:
- https://github.com/thinkbridge-rnd/Thinkschool-ArjunSagar/blob/main/Day14/piece2/QuotesWeb/docs/day14-task2/screenshots/UI_1.png
- https://github.com/thinkbridge-rnd/Thinkschool-ArjunSagar/blob/main/Day14/piece2/QuotesWeb/docs/day14-task2/screenshots/UI_2.png
- https://github.com/thinkbridge-rnd/Thinkschool-ArjunSagar/blob/main/Day14/piece2/QuotesWeb/docs/day14-task2/screenshots/UI_3.png

## 9. Environment clean-up — [agent]
After the manual checks the agent verified and stopped only its own Task 2 processes (API pid 36976 on :5193 from
`Day14/piece2/QuotesApi`, `ng serve` pid 37074 on :4200 from `Day14/piece2/QuotesWeb`) and deleted the scratchpad
directories holding the temporary SQLite database, the throwaway credentials and JWT signing key, the logs and the
browser-check script and output. The temporary accounts no longer exist. Unrelated processes (e.g. another
`QuotesApi` on :5199), databases, Docker containers, Azure resources and earlier task folders were not touched.
