# The Tradeground course

Thirteen lessons that take you from "I have no idea what's going on" to explaining every part of
Tradeground in an interview: the matching engine, the game rules, the API, real-time updates, the
database, the browser app, testing, security, deployment and the interview itself.

## How to use this course

- **One lesson per sitting.** Each takes 20 to 30 minutes to read. Do the exercises afterwards, in the
  real repo.
- **Every lesson has the same shape:**
  1. **In one sentence**: the whole lesson, compressed.
  2. **Plain English first**: the idea with an everyday analogy, before any code.
  3. **Walk the real code**: short excerpts with links to the exact lines, explained a few lines at a time.
  4. **Your turn**: 2 or 3 hands-on exercises (write a test, break a rule and watch a test fail, trace a
     request with a breakpoint), with hints.
  5. **Check yourself**: a 5-question quiz. Answers are hidden; try first.
  6. **Interview questions**: likely questions with model answers in your own voice.
  7. **Words to know**: a short glossary.
- **Links point at real lines.** Excerpts link to the file and line numbers they come from, for example
  [`OrderBook.cs`](../../src/Tradeground.Engine/OrderBook.cs). If the code changes later, the idea
  stays the same; search the file for the method name.
- **Say the interview answers out loud.** Reading them isn't the same as being able to say them.

Before you start: install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then
from the repo root run `dotnet test` once to check everything builds. (Account tests skip if Docker
isn't running; that's fine.)

## The lessons

### Part 1: How it works

| # | Lesson | You'll be able to explain |
|---|---|---|
| 01 | [The big picture](01-big-picture.md) | The five projects and the database, the journey of one click through every layer, and why the browser never references `Tradeground.Game`. |
| 02 | [C# essentials](02-csharp-essentials.md) | Only the C# this repo uses, each with a real snippet and the JavaScript equivalent. |
| 03 | [The matching engine](03-matching-engine.md) | Order books from zero: bids, asks, price-time priority, partial fills, the data structures with Big-O, and the benchmark. |
| 04 | [Market Maker and the game rules](04-market-maker-and-game-rules.md) | What market makers do, fair value from dice, the double-entry ledger, pre-trade risk, zero-sum settlement and seeded randomness. |
| 05 | [Trade Through History](05-trade-through-history.md) | Price indexes, the house ladder and slippage, limit orders and stop-losses, long-only risk, the computer traders, and the clock. |
| 06 | [The API](06-the-api.md) | HTTP, minimal APIs and DI, seat keys and constant-time comparison, and the actor model with backpressure. |
| 07 | [SignalR and real time](07-signalr-realtime.md) | Polling vs WebSockets, hubs and groups, "subscribe before fetching", duplicates and reconnects. |

### Part 2: Data, front end, quality and shipping

| # | Lesson | You'll be able to explain |
|---|---|---|
| 08 | [SQL, EF Core and Identity](08-sql-ef-core-identity.md) | The optional database, EF Core, migrations, and accounts with ASP.NET Core Identity. |
| 09 | [Blazor and design](09-blazor-and-design.md) | The browser app in C#, components, the design system and motion. |
| 10 | [Testing](10-testing.md) | Unit, property-based, integration, database and end-to-end tests, and benchmarks. |
| 11 | [Security](11-security.md) | Cookies, passwords, rate limits, the content security policy and keeping secrets on the server. |
| 12 | [Git, CI, Docker and Azure](12-git-ci-docker-azure.md) | The pipeline from a push to the live site, containers and infrastructure as code. |
| 13 | [Interview prep](13-interview-prep.md) | Your project story, the questions you'll get, and how to answer them. |

## A suggested two-week plan

| Day | Do |
|---|---|
| 1 | Lesson 01, then run the app and play all three games. |
| 2-3 | Lesson 02, a section or two at a time, with the files open. |
| 4-5 | Lesson 03. Draw an order book on paper. Do all three exercises. |
| 6 | Lesson 04. Play Market Maker with a friend (open two browser tabs if you're alone). |
| 7 | Lesson 05. Play a Trade Through History game against the computer traders. |
| 8 | Lesson 06. Do the curl exercise. |
| 9 | Lesson 07. Watch the WebSocket messages in your browser. |
| 10-14 | Lessons 08 to 13. |

Each day, explain yesterday's lesson out loud in two minutes without notes. If you can't, reread the
"In one sentence" and the interview answers.
