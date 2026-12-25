# ADR-0002: Price-time order book with SortedDictionary, FIFO LinkedLists and an id map

## Status

Accepted. In place since the first commit (`ff0c5a2`).

## Context

Both multiplayer games (Market Maker and Trade Through History) need a limit order book that matches
buy and sell orders by price-time priority: the best price trades first, and at the same price the
earliest order trades first. The book must support four operations well:

1. Find the best bid and best ask.
2. Insert a new resting order at its price level, behind the orders already there.
3. Cancel any resting order by id (players cancel often).
4. List the top N levels for the depth display (`GetSnapshot`).

## Decision

`src/Tradeground.Engine/OrderBook.cs` uses three structures:

- **`SortedDictionary<long, PriceLevel>`** for each side. It is a red-black tree: O(log P) insert and
  remove, where P is the number of price levels, and enumeration in price order. Bids use a descending
  comparer, so `First()` is the best price on both sides.
- **A `LinkedList<Order>` inside each `PriceLevel`**: the FIFO queue that gives time priority. Matching
  takes from the front; new orders go on the back.
- **`Dictionary<long, LinkedListNode<Order>>`** from order id to its list node, so a cancel finds the
  order in O(1) and unlinks it in O(1) without scanning the level.

Trades execute at the resting (maker) order's price. A trader's incoming order cancels their own resting
orders instead of trading with them (self-trade prevention). Market orders never rest.

The book is deliberately **not thread-safe**: each book is owned by one room's actor (ADR-0003), which
keeps it lock-free and deterministic.

## Consequences

- All four operations are fast. The nightly BenchmarkDotNet run
  (`benchmarks/Tradeground.Benchmarks/MatchingBenchmarks.cs`) measured 100,000 realistic orders in about
  24 ms (roughly 4 million orders a second) on one laptop core, about 540 bytes allocated per order.
- Each resting order allocates a `LinkedListNode`, and tree nodes are allocated per level. That is fine
  at game scale; a production exchange would pool nodes or use arrays to avoid garbage collection.
- The same sequence of orders always produces the same trades, which makes property tests and replays
  reliable (ADR-0013).

## Alternatives considered

- **Sorted `List<T>` with binary search**: cheap lookups, but inserting or removing a price level shifts
  the array, O(P).
- **`PriorityQueue<T>` (heap)**: gives the best price quickly, but cannot remove an arbitrary order and
  cannot list levels in order for the depth view.
- **`Queue<Order>` per level**: FIFO, but cancelling from the middle means rebuilding the queue, O(n).
- **An array indexed by price tick**: the fastest option in real exchanges, but needs a known, bounded
  price range. Trade Through History prices come from real data across very different scales, so a tree
  was simpler and safe.
