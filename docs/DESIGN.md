# Tradeground design system: "Market Town"

Tradeground is a little illustrated **market town** you walk around. Every game is a building:
Up or Down is the weathervane tower (which way is the wind blowing?), Trade Through History is the clock
tower museum (step back in time), Market Maker is the exchange booth with the striped awning, the
leaderboard is the town noticeboard and your dashboard is your own house. The four computer traders,
Holly Holder, Trend Tom, Panic Pete and Dip Dana, are the townsfolk who live there.

It should feel bright, warm and handmade (cream paper, thick rounded outlines, stitched edges, chunky
buttons you want to press) and still credible to someone from a trading desk: the order book, the
candles and the numbers stay precise, tabular and honest. Not a casino, and not a SaaS template.

Everything below lives in [`src/Tradeground.Web/wwwroot/css/app.css`](../src/Tradeground.Web/wwwroot/css/app.css)
(tokens, components, game screens) and [`css/site.css`](../src/Tradeground.Web/wwwroot/css/site.css)
(the top bar, footer, home page, town, characters and content pages). Pages use these names, never raw
colours or sizes.

## How the direction was chosen

The owner asked for "bright and playful" and later shared a reference they loved: an illustrated
village website where each part of the site is a place you visit, in deep navy, plum, aubergine,
maroon, rust and tan on warm cream, with a characterful serif and tactile, stitched details. The
direction takes that spirit (a place, not a page) and makes it Tradeground's own: a market town, because
markets started as town squares and stalls. It was not copied from any one site; no art, names or copy
come from the reference.

### Plan, reviewed against the brief

| Decision | First idea | Review | Final |
|---|---|---|---|
| Hero | Big headline + a live chart card beside it | That is the default fintech hero; nothing says "playground" | Headline above an illustrated town panorama; each building is a real link into its game |
| Signature element | A ticker tape | Every finance site has one | The town itself, plus a footpath between the three games drawn as a rising price line (the "level path") |
| Colour | Bright primaries on white | The owner rejected generic; the reference is cozy and rich | Cream paper, navy ink, plum/rust/tan for illustration, sun yellow for the main action, green and coral only for market direction |
| Type | Keep the grotesque display face | Doesn't match the handmade warmth the owner pointed to | Fraunces (soft, slightly wonky serif) for display, IBM Plex Sans for UI and every number |
| Cards | Identical rounded cards with soft shadows | The SaaS-card tell | Few cards; the ones that are choices get thick outlines, a solid edge and a sun "halo" when picked; information is flat |
| Labels | Small caps eyebrows above sections | Template chrome | No eyebrows. Level badges only where they carry information (Easy, Medium, Advanced) |
| Numbers | Big stat row "120 / 5 / $0" | The default stats treatment | Facts appear as small painted "town signs" under the hero buttons, in a sentence-like row |

The one known risk: cream paper with a serif display is a common generated look. Here it is the
owner's explicit reference, so it stays, and it is pushed away from the default by the illustration,
navy (not black) ink, chunky outlines and the characters.

## Principles

1. **The site is a place.** Navigation is "walking": the home page is the town, games are buildings,
   characters live there. Copy talks about visiting, not "features".
2. **Colour means something.** Sun yellow = the main thing to press, and "look here". Green (with ▲ and
   the word "up") = up, buy, gain. Coral (with ▼ and "down") = down, sell, loss. They are never the only
   signal: green leans blue and coral leans orange, so they still separate for red-green colour
   blindness, and an arrow or word always goes with them. Plum, rust and tan are for illustration only.
3. **Things you can press are chunky.** Buttons and choice cards have a thick navy outline and a solid
   edge underneath that flattens when pressed. Plain information (panels, tables, prose) is flat with a
   thin tan line. Only overlays (dialogs, toasts, the phone menu) get a soft shadow.
4. **Handmade, not decorated.** Stitched dashed edges, paper grain and hand-drawn squiggles appear where
   they help (a join card, a step, the footer skyline), never everywhere.
5. **Motion explains or delights, never blocks.** The town idles gently (flags, smoke, a blinking window,
   townsfolk blinking), the level path draws once, characters react to the market. Nothing waits for an
   animation to finish and everything stops under reduced motion.
6. **One loud moment per screen.** Home: the town. Up or Down: the future printing. Trade Through History:
   the race. Market Maker: the room code board and the settlement stamp.

## Colour

These names are a **shared contract**: every page and stylesheet (including the game and account pages)
uses exactly these names, so values can be tuned in one place. Light value first, dark second. All text
is AA (4.5:1) or better on its intended surface; large display text and UI strokes are at least 3:1.

### Paper, ink and lines

| Token | Light | Dark | Role |
|---|---|---|---|
| `--paper` | `#fbf4e6` | `#1e1620` | Page background (cream paper / aubergine night). Has a faint paper grain |
| `--paper-2` | `#f3e7d0` | `#271d2b` | Sunken wells and alternate bands: inputs, notes, the hatched future |
| `--surface` | `#fffdf8` | `#2c2233` | Cards, panels, dialogs |
| `--ink` | `#1e1620` | `#f7efe0` | Text (16:1 on paper) |
| `--muted` | `#554c69` | `#c4b6c6` | Secondary text (6.6:1 on paper-2 / 8:1 on surface) |
| `--line` | `#2c3256` | `#0e0a10` | **Thick** outlines and the solid edge under things you press (navy; in dark, darker than everything so it reads as a shadowed edge) |
| `--line-soft` | `#d9c9ae` | `#4d4056` | Hairlines: thin borders round panels, tables, fields |
| `--line-faint` | `#e9dcc6` | `#392d41` | The faintest dividers and the chart grid |
| `--screen` / `--screen-2` | `#2c3256` / `#232847` | same | Navy "trading screens": hero chart, streak, toasts, ticker |
| `--on-screen` / `--on-screen-muted` | `#fbf4e6` / `#b9bcd6` | same | Text on screens |

### Accents and market colours

| Token | Light | Dark | Role |
|---|---|---|---|
| `--sun` / `--sun-soft` / `--sun-edge` | `#ffc93c` / `#ffe9a8` / `#c98f12` | `--sun-soft` `#4a3a14` | Primary action fill, highlights, the halo, your own row. `--on-sun` (`#1e1620`) text only |
| `--up` / `--up-soft` / `--up-edge` | `#13806a` / `#d6f0e2` / `#0b5e4d` | `--up-soft` `#183a33` | Right, rise, buy fills. White text (`--on-up`, 4.8:1) |
| `--up-text` | `#106b59` | `#5ed3b2` | Up/buy/gain text on paper or surface |
| `--down` / `--down-soft` / `--down-edge` | `#c4492d` / `#f9dcd2` / `#8e2f1b` | `--down-soft` `#4a2320` | Wrong, fall, sell fills. White text (`--on-down`, 4.9:1) |
| `--down-text` | `#a93d24` | `#ff9277` | Down/sell/loss text on paper or surface |
| `--mint` / `--mint-edge` / `--mint-ink` | `#5cc98a` / `#2e8f58` / `#0e3b22` | same | A right call, a win. Mint-ink text only |
| `--lilac` / `--lilac-edge` / `--lilac-ink` | `#e9e0f2` / `#8e7bb0` / `#4a3d66` | `#2e2540` / `#7a68a0` / `#d7cbeb` | Market Maker's colour |
| `--bad` | `#b3261e` | `#ff8a75` | Errors and rejections (not losses) |
| `--focus` | `#2f6fe4` | `#8db4ff` | Keyboard focus ring. Tuned from the contract's navy so a ring never blends into a navy outline |
| `--candle-up` / `--candle-down` | `#13806a` / `#d2553a` | `#3cc9a4` / `#ff7f61` | Candles (3:1+ on their surface) |

`--up` and `--down` were tuned from the first draft of the contract (`#1f8a5b`, `#d9532f`): those
two fail 4.5:1 with white text and sit too close together for red-green colour blindness. The tuned
pair keeps white text readable and leans blue-green versus orange.

### Illustration

`--navy #2c3256`, `--navy-2 #3a4572`, `--plum #554c69`, `--aubergine #1e1620`, `--maroon #572e2e`,
`--rust #9b5945`, `--tan #b99681`, plus the town's own tokens (`--town-sky-top`, `--town-sky-bottom`,
`--town-sun`, `--town-hill`, `--town-hill-2`, `--town-wall`, `--town-wall-2`, `--town-roof`,
`--town-window`, `--town-street`, `--town-cloud`). In dark mode the town turns to night: the sky goes
navy, the sun becomes a moon and the windows glow sun yellow.

### Older names (aliases)

`--surface-2` = `--paper-2`, `--outline` = `--line`, `--stroke` = `--edge`. They still resolve, so
nothing breaks; new code uses the contract names.

### The townsfolk

| Character | Colour token | Look | Strategy (from the game) |
|---|---|---|---|
| Holly Holder | `--holly #5fb36b` | Round, calm, a holly sprig on top, content closed eyes | Buys with all her money at the start and never sells |
| Trend Tom | `--tom #4f86d9` | Tall, a cap with an up-arrow, eyes looking right (following the line) | Owns the market while the price is above its 10-candle average |
| Panic Pete | `--pete #f2973a` | Spiky tufts, big round eyes, a sweat drop when worried | Buys after three rises, panics out after an 8% drop |
| Dip Dana | `--dana #a07ccb` | Swimming goggles on her forehead (she "dips") | Buys after a 5% fall, sells once 5% up |

Characters are inline SVG (`Components/BotAvatar.razor`), drawn from circles, rounded rectangles and a
few paths with the shared `--line` stroke. Moods: `Idle`, `Happy`, `Worried`, `Celebrating`.

## Typography

| Family | Role |
|---|---|
| **Fraunces** (variable: weight 100 to 900, optical size, SOFT, WONK) | Display: page titles, section titles, card titles, big numbers. Set with `SOFT 100` (rounded, friendly terminals) and `WONK 1` (its leaning, hand-lettered n/m/h) at weight 650 to 700. Numbers use lining tabular figures |
| **IBM Plex Sans** (variable, 100 to 700) | Everything else: body, labels, buttons, tables, prices. A typeface made for financial and engineering software, so the trading screens read as serious |

Both are vendored in `wwwroot/fonts` (SIL OFL 1.1). Bricolage Grotesque was retired. Headings use
`text-wrap: balance`, paragraphs `pretty`, body lines stay under about 70 characters. No all-caps labels.

| Token | Size | Line height | Use |
|---|---|---|---|
| `--step--2` | 12px | 1.4 | Chart axis, captions, badges |
| `--step--1` | 14px | 1.5 | Labels, meta, hints, table headers |
| `--step-0` | 16px | 1.6 | Body |
| `--step-1` | 20px | 1.35 | Lede, panel titles |
| `--step-2` | 26px | 1.15 | Card titles, stat values |
| `--step-3` | 36px | 1.08 | Section titles |
| `--step-4` | 30 to 52px (fluid) | 1.04 | Page titles |
| `--step-5` | 44 to 84px (fluid) | 0.98 | The home headline only |

## Space, shape and depth

- **Space** (4px base): `--s-1` 4, `--s-2` 8, `--s-3` 12, `--s-4` 16, `--s-5` 24, `--s-6` 32, `--s-7` 48,
  `--s-8` 64, `--s-9` 96 (between home sections). Content width `--content` 1180px, prose `--measure`
  68ch. Page padding 24px (16px under 760px).
- **Radius**: `--r-xs` 6 (tiny tags), `--r-sm` 10 (items inside a 4px-padded control), `--r` 14
  (buttons, inputs), `--r-lg` 22 (cards, panels, dialogs), `--r-xl` 32 (the town postcard, the house
  panel), `--r-pill`. Nested corners are concentric.
- **Depth**: `--edge` (2.5px) is the width of the thick `--line` outline on things you press.
  `--lift` (`0 4px 0 var(--line)`) is the solid edge underneath them and `--lift-pressed`
  (`0 1px 0 var(--line)`) is the same edge pressed flat; `--press` (4px) is how far it drops, for
  components that build their own shadow. `--halo` is the sun ring around a picked choice card.
  `--float` is the one soft shadow, for overlays only (dialog, toast, phone menu).
- **Layers**: `--z-nav` 50, `--z-menu` 60, `--z-toast` 80, `--z-dialog` 90.

## Motion

Enter with **ease-out**, move things already on screen with **ease-in-out**, land results and playful
reactions with a small **ease-back** overshoot, constant loops (ticker, clouds) are **linear**. Only
`transform` and `opacity` animate (plus a few colour fades and one stroke draw).

| Token | Value | Use |
|---|---|---|
| `--ease-out` | `cubic-bezier(0.23, 1, 0.32, 1)` | Anything arriving: rows, toasts, dialogs, candles, the menu |
| `--ease-in-out` | `cubic-bezier(0.65, 0, 0.35, 1)` | Sliding indicators, the weathervane swing, idling |
| `--ease-back` | `cubic-bezier(0.34, 1.56, 0.64, 1)` | Stamps, verdicts, dice, character bounces |
| `--dur-fast` / `--dur` / `--dur-slow` | 120ms / 220ms / 480ms | The contract's three speeds: presses, most arrivals, results landing |
| `--dur-press` | 100ms | Button press |
| `--dur-hover` | 160ms | Hover and colour |
| `--dur-exit` | 180ms | Toast, dialog and menu leaving |
| `--dur-enter` | 260ms | Rows, toasts, dialogs, menu (page change 320ms) |
| `--dur-reveal` | 420ms | Verdict, stamp, die flip |
| `--dur-flash` | 900ms | A highlight fading out of a changed level or row |

What moves, and why:

| Moment | Motion | Where |
|---|---|---|
| Cold start | A tiny stall's awning drops, candles print in its window | `index.html`, `.boot` |
| Home hero (the one orchestrated moment) | The headline rises, then the town "builds": buildings rise from the street left to right, the townsfolk pop up, the signs swing in | `.home-hero`, `.town`, `tradeground.buildTown` |
| Town idle | Bunting sways, chimney smoke rises, the weathervane swings, the clock's hands run backwards, one window blinks, clouds drift, townsfolk blink | `.town *` keyframes |
| Visiting a building | Hover or focus lifts the building and lights its sign | `.town:has(...)` |
| Townsfolk reacting | In the "have a go" chart, Pete winces when a candle falls, everyone cheers a right call and looks worried at a wrong one | `HeroChart` mood, `.bot.mood-*` |
| Level path | The footpath between the three games draws itself once when scrolled into view, then the stops pop in | `.trail`, `tradeground.revealOnScroll` |
| Phone menu | The menu drops in under the bar; Escape or a link closes it | `.nav.open` |
| Buttons | Press flattens the edge (100ms) | `.btn:active` |
| Choice cards | Picking one draws the sun halo | `.choice-card` |
| Game screens | Unchanged: candles print, order book levels flash, verdicts stamp, dice flip (see the game sections of app.css) | |

**Reduced motion.** Under `prefers-reduced-motion: reduce` every animation and transition collapses to
1ms (so things that fade in still end up visible), loops stop, confetti is hidden, the level path is
simply drawn, and the C# side skips the hero ticker, the candle replay and the Web Animations calls.

**To replay an animation when a value changes** (Blazor reuses elements), give the element a `@key`
that changes with the value: `<span class="anim-pop" @key="cash">@cash</span>`.

## Components and classes

### System (app.css)

| Class | What it is |
|---|---|
| `.page`, `.page-head`, `.title-row`, `.section-head`, `.stack`, `.cta`, `.lede` | Page frame, title rows (title left, actions right), vertical stacks, button rows, the intro paragraph |
| `.btn` + `.btn-primary` (sun) / `.btn-secondary` (cream; `.btn-light` is the older name) / `.btn-dark` (navy) / `.btn-ghost` / `.btn-buy` / `.btn-sell` | Chunky buttons: `--edge` outline and `--lift` edge, flattening on press. Sizes `.btn-sm` (44px hit area kept), `.btn-lg`, `.btn-block`. `disabled` dims |
| `.card`, `.panel`, `.panel-head`, `.card-raised`, `.panel-raised` | Surfaces. `.panel` is a grid with an `h2`; `-raised` adds the chunky outline and edge |
| `.choice-card` | A selectable card (`button` with `aria-pressed`, or a card containing the chosen radio): thick outline, halo when picked, edge on hover |
| `.stitched` | Adds a dashed "stitched" line inside a surface's edge |
| `.badge` + `-up` / `-down` / `-sun` / `-ink` / `-mint` / `-quiet`; `.level-badge.easy/.medium/.advanced` | Small status labels; the level badge draws one to three candles |
| `.field`, `.input`, `.code-input`, `.field-hint`, `.form-error` | Form fields; `aria-invalid="true"` turns the border red |
| `.tabs`, `.segmented` | Switchers with a sliding indicator, up to 6 options; `.buy`/`.sell` colour it |
| `.stat-tiles` (`dl` of `div > dt + dd`) | Stat tiles; value above label |
| `.table` (+ `tr.me`), `.table-wrap` | Number tables, right-aligned; wrap to scroll sideways on phones |
| `.waiting` + `.loader`, `.skeleton` | Loading states |
| `.empty`, `.empty-state`, `.notice` | Empty and error states. `.empty-state` holds a character, a line and an action |
| `.prose` | Long-form text (about, legal): measure, rhythm, links, lists |
| `.toast`, `dialog.howto` | Overlays |
| `.up`, `.down`, `.side-buy`, `.side-sell`, `.muted`, `.num`, `.visually-hidden` | Text utilities |
| `.anim-enter`, `.anim-pop`, `.anim-stamp`, `.anim-shake`, `.anim-flash`, `.pulse` | One-shot motion on insert; a live dot |

### Shell, home and content pages (site.css)

| Class | What it is |
|---|---|
| `.topbar`, `.logo`, `.nav`, `.nav-link`, `.menu-btn` | The sticky top bar (`Layout/NavBar.razor`). Under 1080px the nav becomes a disclosure menu; `AccountMenu` (`.account-link`) sits at the right |
| `.site-foot` and children | The footer: skyline edge, four link columns, disclaimer, credits |
| `.ticker` | The tape of real moves (`TickerTape`) |
| `.home-hero`, `.town`, `.town-sign` | The hero and the town panorama (`Components/Town.razor`) |
| `.tryit` | The "have a go" strip: `HeroChart` plus reacting townsfolk |
| `.trail`, `.trail-stop`, `.trail-marker`, `.trail-card` | The level path ("trail") and its three stops. Not `.level`: that name is the order book's price level |
| `.steps` | A numbered sequence of stitched steps (only for real sequences) |
| `.folk`, `.folk-card` | Meet the townsfolk |
| `.page-hero` | Header for content pages: title, lede, illustration (`Components/PageHero.razor`) |
| `.doc`, `.doc-nav`, `.callout` | Legal and info pages: side nav, prose, highlighted notes |
| `.bot`, `.bot-*` | Character SVG parts and moods (`Components/BotAvatar.razor`) |
| `.bld`, `.bld-*` | Building SVGs (`Components/Building.razor`) |

### Using the characters and buildings

```razor
<BotAvatar Kind="BotKind.PanicPete" Mood="BotMood.Worried" Size="64" />
<BotAvatar Kind="@Townsfolk.FromName(standing.Name)" Size="32" Still="true" />   @* a person's name = renders nothing *@
<Building Kind="BuildingKind.Booth" Size="160" />
```

Avatars are decorative (`aria-hidden`) unless `Label` is set; always print the name as text nearby.

## Light and dark

Dark mode follows the system (`prefers-color-scheme`). Tokens swap; components don't need their own
dark rules, except the town (night sky, moon, lit windows), navy screens getting a hairline outline so
they don't melt into a dark page, and brighter candles.

## Constraints that shaped this

- **Content Security Policy** `default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; img-src 'self' data:`:
  no inline styles or scripts, no CDNs or hosted fonts. Varying positions use fixed classes or SVG
  attributes; the paper grain is an SVG data URI (allowed by `img-src data:`). Timed motion that CSS
  can't express uses the Web Animations API from `wwwroot/js/tradeground.js`.
- **Accessibility**: visible focus for keyboard users everywhere (3px blue ring); the heading that
  Blazor focuses after navigation gets no ring because nobody tabbed to it; AA contrast in both
  schemes; 44px touch targets; the phone menu is a real disclosure (`aria-expanded`, Escape closes and
  returns focus); live regions for results and news; no horizontal page scroll at 360px (the town
  panorama scrolls inside its own frame on phones).
