# When to move from signals + a service to SignalStore or NgRx Store

> The analysis below was drafted by the agent and reviewed by the user. The decision in the author's own words is at the end.

## Decision for this application

Signals plus one injectable service, `QuotesStore`, provided by the `/quotes` page.

| Option | Assessment for this application |
|---|---|
| Signals inside the component | It worked, but list rules were mixed with focus, routing and the tab title, any code holding the component could overwrite `quotes` or `status`, and the rules could only be tested through the page |
| **Signals + a service** | One feature, one owner, one stream of requests. Rules are testable without a page, and writes go through methods |
| NgRx SignalStore | Would organise the same state in the same way. Nothing here is repeated yet, so it adds a dependency and its conventions without removing anything |
| NgRx Store | Would add actions, reducers and effects between one screen and its one service. No other feature reacts to what happens here |

## What would change the decision

**SignalStore: when the problem is repeated or entity-shaped state inside features.**
- A second and third feature need the same loading/error/paging/cancellation code and we start copying it. SignalStore's reusable features (`signalStoreFeature`) exist for that.
- We must hold quotes by id and update or delete them in place, with several views reading the same records. That is normalised entity state, which `withEntities` provides.
- Hand-written stores begin to differ in how they expose and change state, so each needs to be learned separately.

**NgRx Store: when the problem is coordination between features.**
- One event must change several separately owned features, for example a deleted quote that must also leave collections, search results and counters, and direct calls between services become hard to follow.
- Bugs are of the kind "which event, from where, in what order produced this state", so a central log of actions in development tools would save real time.
- Several people change the same shared state and need explicit events as the contract.

They solve different problems: SignalStore is a structured version of what we have; NgRx Store is a different, event-driven
architecture. Needing the first is not a step towards the second.

**Not reasons to move:** the number of signals, the size of the app, or an audit requirement. Neither library gives an audit
trail by itself: NgRx's action log is a development aid in the browser's memory. An audit belongs on the server.

## What would move first here

Collections in the UI. A quote would then appear in two features, and deleting it would have to update both.

## In my own words

_Arjun Sagar:_

I chose signals with a service because the application currently has a small amount of shared state and a straightforward request
flow. Adding NgRx now would introduce more complexity than necessary. I would consider NgRx SignalStore when multiple features need
reusable state-management patterns and more complex shared entity updates. I would consider NgRx Store when many independent
features need to react to the same actions and coordinating those updates becomes difficult to manage through services alone.
