# ADR-0001: Store all money and prices as integers in minor units

## Status

Accepted. In place since the first commit (`ff0c5a2`).

## Context

Tradeground is a trading game. Every trade moves cash from a buyer to a seller, and the game's rules
depend on money never being created or destroyed: the Market Maker ledger checks that total cash and
total position stay constant, and settlement profit and loss must sum to zero.

`double` cannot represent most decimal fractions exactly (0.1 + 0.2 is not 0.3), so repeated trades
drift. `decimal` is exact for base-10 values, but it is a 16-byte type, slower than `long`, and still
lets fractional cents appear through division. Prices also have to work as dictionary keys in the order
book (ADR-0002), where exact equality matters.

## Decision

Every price, quantity and amount of cash is a `long` in the smallest unit:

- The engine works in integer "ticks". `OrderRequest`, `Order` and `Trade` in
  `src/Tradeground.Engine/Orders.cs` use `long` for price and quantity, with a comment explaining why.
- Market Maker cash is a `long` in `src/Tradeground.Game/Ledger.cs`, and each trade's value is computed
  with `checked(trade.Price * trade.Quantity)` so an overflow throws instead of wrapping.
- Trade Through History stores real quotes as `quote x 10^decimals` (`HistoryScenario.Decimals`) and
  rebases each game to a price index that starts at exactly 100.00, stored as `10000` cents
  (`src/Tradeground.Game/History/PriceIndex.cs`).
- Saved results in the database (`IGameRecords`, ADR-0007) are in cents.
- The API and the browser exchange cents too (`src/Tradeground.Contracts/HistoryContracts.cs`).
  Conversion to a decimal string happens only for display, in `PriceIndex.Format`.

## Consequences

- Money is exact. Property tests (ADR-0013) can assert conservation laws with plain equality.
- Every boundary needs a size check before any arithmetic. Commit `9a07ef7` fixed bugs where a huge
  quantity or limit price overflowed `price x quantity`: in one case after the book had already matched,
  leaving the book and ledger out of step. Orders are now refused in plain English before any risk sum.
- Code that displays values must remember the scale; a forgotten `/ 100` shows prices 100 times too big.
- Division (average buy price in `CostBasis.cs`) has to choose a rounding rule explicitly.

## Alternatives considered

- **`double`**: fastest and simplest, but rounding errors would break the "money is conserved"
  invariants and make tests flaky. Rejected.
- **`decimal` everywhere**: exact, but larger and slower in the hot matching loop, and it hides the
  question of what the smallest unit is. Used only for formatting output.
- **A `Money` value type wrapping `long`**: safer at boundaries, but extra ceremony for a small codebase
  where the scale is the same everywhere. Could be introduced later without changing storage.
