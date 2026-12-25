# Architecture Decision Records

Each file here records one significant decision about how Tradeground is built: the problem, what was
chosen, what it cost, and what else was considered. They follow Michael Nygard's format (Title, Status,
Context, Decision, Consequences), with an extra "Alternatives considered" section.

An ADR is never edited to change its meaning. If a decision is reversed, a new ADR is added and the old
one's status becomes "Superseded by ADR-NNNN".

| #    | Decision | Status |
|------|----------|--------|
| [0001](0001-integer-money.md) | Store all money and prices as integers in minor units | Accepted |
| [0002](0002-order-book-data-structures.md) | Price-time order book: SortedDictionary of FIFO LinkedLists, plus an id map | Accepted |
| [0003](0003-actor-per-room.md) | One actor per room with a bounded mailbox, and 503 when it is full | Accepted |
| [0004](0004-signalr-real-time.md) | SignalR for real-time updates, REST for commands | Accepted |

Still to be written: Blazor WebAssembly with shared contracts and source-generated JSON; Identity cookie
auth instead of JWT; PostgreSQL and EF Core behind `IGameRecords`; Container Apps scale to zero; GitHub
OIDC with a managed identity; Entra-only PostgreSQL login; the chiseled ReadyToRun image; the strict CSP;
the testing strategy; per-client token bucket rate limits.

Commit hashes quoted in the ADRs can be read with `git show <hash>`.
