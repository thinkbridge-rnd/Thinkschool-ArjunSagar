# Corrections

## From the user's review of the plan (before any code)

| | What the agent's plan said | Correction |
|---|---|---|
| P1 | An older response arriving late "can't happen: its request was cancelled" | Wrong as a general statement. `switchMap` drops the subscription, so the old answer cannot reach the store, but the server may still finish processing the request. The store's comment and the tests say exactly that. |
| P2 | Numeric thresholds ("10 state fields or 15 methods", "three or more stores") for SignalStore/NgRx | Arbitrary. Replaced by criteria based on the kind of problem (`../09-architecture-decision.md`). |
| P3 | NgRx Store offered as the answer for "a replayable history … for audit" | Neither library provides an audit trail by itself. Removed. |
| P4 | "Public, read-only" signals, without saying that this is not deep | `asReadonly()` does not protect the contents. Quotes and arrays now have `readonly` types, checked by the compiler in `quotes.store.spec.ts`. |

## From the user's independent review of the implementation

**R1, exposed collection references (raised by the user): no production defect; two gaps in the agent's tests.** Details in
`../08-verification-log.md` §9. Production code did not change.

| | Gap | Fix |
|---|---|---|
| R1a | The compile-time test covered only `text`, only through `quotes()`. Removing `readonly` from `Quote.id` or `Quote.author` went unnoticed. | All three fields through both collections, index writes, and assignment to a mutable array |
| R1b | Asked to confirm coverage of ignored page changes, the agent found only Next covered. Making an ignored **Previous** close the quote went unnoticed. | One test: Previous ignored while a quote is being opened and while it is open, then accepted |

(This R1 is not Task 1's R1, the pending-navigation finding.)

## Found by the agent while verifying: all in its own tests and scripts, none in production code

| | Problem | Fix |
|---|---|---|
| T1 | One test in the new store spec had no TestBed setup. The `afterEach` threw and also broke an unrelated spec (first run: 2 failed, 429 passed; `../07-tests/first-run-output.txt`). | Added the setup |
| T2 | That `afterEach` skipped TestBed's reset when it threw, so one real failure failed about ten later tests. Noticed in the mutation results. | Reset in `finally`; mutations rerun |
| T3 | One check in `state-check.mjs` was hard-coded to pass and relied on the wait before it. | It now compares the ids on screen |
| T4 | The request pattern `*/api/quotes?*` in `state-check.mjs` was meant for the list only. In Chrome's matcher `?` is a wildcard, so it also matched `GET /api/quotes/3`. | Escaped |
| T5 | Routing check, first run: 67 of 68, an axe contrast violation on a card at `/quotes/3` (`../06-browser/routing-first-run-67-of-68.txt`). | See below |

**T5.** The check scanned the page without waiting for the list. Holding the list answer back and releasing it 60, 100 or 150 ms
into the scan gave contrast violations each time (3 of 5 delays; 0 and 30 ms gave none); scanning the same pages at rest gave
none (5 of 5). axe was reading colours in the middle of an animation. The reproduced violation was on a pagination button, not on
the card of the first run, so the same cause is very likely for that one but not proven. The check now waits for the list.

Two verification runs were discarded: a first mutation run in which no mutant started (a copy command had dropped files from
`node_modules`), and a contract comparison that had compared two empty outputs.
