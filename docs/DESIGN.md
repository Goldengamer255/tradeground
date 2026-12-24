# Tradeground design system: "Open Outcry"

The colour and noise of an old trading pit (bright jackets, badges, shouted prices, paper tickets),
organised with the calm of a modern exchange screen. Lively enough that a beginner wants to press the
buttons, precise enough that someone from a trading desk recognises the order book, the ladder and the
tape. Not a SaaS template, and not a casino: nothing flashes unless the market changed.

Everything below lives in [`src/Tradeground.Web/wwwroot/css/app.css`](../src/Tradeground.Web/wwwroot/css/app.css)
as CSS custom properties and classes. New pages (and their own stylesheets, such as `css/history.css`
or `css/account.css`) should use these names, never raw colours or sizes.

## Principles

1. **Colour means market direction.** Cobalt is up, buy and gain; tangerine is down, sell and loss. Never
   green and red: blue/orange stays readable for red-green colour blindness. Sun yellow is for "look here"
   (news, your own die, the room code, the result stamp). Mint appears only on a right call.
2. **Things you can press have an edge.** Buttons, game cards and result cards sit on a solid,
   unblurred "edge" shadow, which flattens when pressed. Plain information (panels, tables) is flat with
   a 2px border. Only overlays (dialog, toast) get a soft lift.
3. **Screens are dark, paper is light.** The top bar, ticker, hero chart, streak and toasts are dark
   "trading screens" in both colour schemes; everything else sits on paper. That contrast is the brand.
4. **Motion explains a change.** A new candle grows out of its slot, a changed order book level flashes
   once, a new trade drops in at the top of the tape, a die turns over. Nothing loops except the live
   things (ticker, the "?" over the future, live dots), and everything stops under reduced motion.
5. **One loud moment per screen.** Home: the headline and the playable chart. Up or Down: the future
   printing and the verdict. Market Maker: the room code board and the settlement stamp.

The direction was chosen from the project, the audience and the existing brand (cobalt, tangerine, sun,
Bricolage Grotesque, IBM Plex Sans), not from a library of reference sites.

## Colour

Light values first, dark values second. Text contrast is AA (4.5:1) or better on its intended surface.

| Token | Light | Dark | Role |
|---|---|---|---|
| `--paper` | `#f1f3f9` | `#0c1226` | Page background |
| `--surface` | `#ffffff` | `#151c35` | Cards, panels, dialogs |
| `--surface-2` | `#f6f7fb` | `#1b2440` | Wells inside a surface: inputs, notes, hatched future |
| `--ink` | `#18203a` | `#eef1fa` | Text, dark buttons, strong borders |
| `--muted` | `#59627f` | `#a1aac6` | Secondary text (5.6:1 / 7:1) |
| `--line` | `#d5dae8` | `#2b3557` | Borders, light-button edges |
| `--line-soft` | `#e6e9f2` | `#212a48` | Dividers, chart grid |
| `--screen` / `--screen-2` | `#141b33` / `#0d1328` | `#0a0f22` / `#070b1a` | Dark "screen" surfaces |
| `--on-screen` / `--on-screen-muted` | `#eef1fa` / `#a7b0cf` | same | Text on screens |
| `--up` | `#2f5bff` | `#2f5bff` | Up, buy, primary action fill. White text on it: 5.2:1 |
| `--up-edge` / `--up-soft` | `#1d3fd1` / `#e3e9ff` | `#1a37b8` / `#1c2a5e` | Pressable edge; bid depth bars |
| `--up-text` | `#2f5bff` | `#8aa2ff` | Up/buy/gain text on a surface |
| `--down` | `#f2581a` | `#ff7a3d` | Down, sell fill. **Ink text on it** (4.8:1), never white |
| `--down-edge` / `--down-soft` | `#c2410c` / `#ffe4d6` | `#c4521f` / `#4a2617` | Pressable edge; ask depth bars |
| `--down-text` | `#c2410c` | `#ff9466` | Down/sell/loss text on a surface |
| `--sun` / `--sun-edge` / `--sun-soft` | `#ffd23f` / `#c9a21f` / `#fff3c4` | `--sun-soft` `#3d3413` | Highlights, badges, news. Ink text only |
| `--mint` / `--mint-edge` / `--mint-ink` | `#12b981` / `#0c8a60` / `#053b29` | `--mint-ink` `#04271b` | A right call. Mint-ink text only |
| `--lilac` / `--lilac-edge` / `--lilac-ink` | `#ece7ff` / `#9b8de0` / `#4b3ca8` | `#2a2550` / `#6a5bc6` / `#cfc6ff` | Market Maker's game colour |
| `--bad` | `#c42b1c` | `#ff8a6b` | Errors and rejections (not losses) |
| `--focus` | `#2f5bff` | `#8ba2ff` | Focus ring |
| `--candle-up` / `--candle-down` | `--up` / `--down` | `#5b7cff` / `--down` | Candles (3:1+ on their surface) |

Tokens can be re-pointed inside a component: `.live-card` sets `--ink`, `--muted`, `--grid` and the candle
colours so a `CandleChart` inside a dark screen just works.

## Typography

| Family | Role |
|---|---|
| **Bricolage Grotesque** (variable, 200 to 800) | Display: headings, big numbers, the call buttons, the room code. Always 800, tight tracking. Its quirky, inky shapes carry the "playground". |
| **IBM Plex Sans** (variable, 100 to 700) | Everything else: body, labels, tables, buttons. A typeface built for IBM's financial and engineering software, so prices and tables read as serious. |

Both are vendored in `wwwroot/fonts` (SIL OFL 1.1). Numbers are always `tabular-nums` so changing prices
never shift sideways. Headings use `text-wrap: balance`, paragraphs `pretty`. No all-caps labels.

| Token | Size | Line height | Use |
|---|---|---|---|
| `--step--2` | 12px | 1.4 | Chart axis, captions, badges |
| `--step--1` | 13px | 1.5 | Labels, meta, hints, table headers |
| `--step-0` | 16px | 1.5 | Body |
| `--step-1` | 20px | 1.2 to 1.35 | Panel titles, the lede, questions |
| `--step-2` | 26px | 1.1 | Card titles, stat values |
| `--step-3` | 34px | 1.05 | Section titles, big numbers, call buttons |
| `--step-4` | 48px | 1.05 | Page titles |
| `--step-5` | 72px | 0.95 | The home headline only |

## Space, shape and depth

- **Space** (4px base): `--s-1` 4, `--s-2` 8, `--s-3` 12, `--s-4` 16, `--s-5` 24, `--s-6` 32, `--s-7` 48,
  `--s-8` 64. Content width `--content` 1180px; page padding 24px (16px under 720px).
- **Radius**: `--r-xs` 6 (tiny tags), `--r-sm` 10 (items inside a 4px-padded control), `--r` 14 (buttons,
  inputs, controls), `--r-lg` 22 (cards, panels, dialogs), `--r-pill`. Nested corners are concentric:
  a 14px control with 4px padding holds 10px items.
- **Depth**: `--edge` (5px; 3px on small buttons) is a solid offset shadow in the element's `-edge`
  colour. `--lift` is the one soft shadow, for overlays only.

## Motion

Enter with **ease-out**, move things already on screen with **ease-in-out**, land results with a small
**ease-back** overshoot. Only `transform` and `opacity` animate (plus a few colour fades), so nothing
causes layout shift.

| Token | Value | Use |
|---|---|---|
| `--ease-out` | `cubic-bezier(0.23, 1, 0.32, 1)` | Anything arriving: rows, toasts, dialogs, candles |
| `--ease-in-out` | `cubic-bezier(0.65, 0, 0.35, 1)` | Sliding tab indicator, shakes |
| `--ease-back` | `cubic-bezier(0.34, 1.56, 0.64, 1)` | Stamps, verdicts, dice, pops |
| `--dur-press` | 100ms | Button press |
| `--dur-hover` | 160ms | Hover and colour |
| `--dur-exit` | 180ms | Toast and dialog leaving |
| `--dur-enter` | 260ms | Rows, toasts, dialogs, page change (320ms) |
| `--dur-reveal` | 420ms | Verdict, stamp, die flip (640ms) |
| `--dur-flash` | 900ms | A highlight fading out of a changed level or row |

What moves, and why:

| Moment | Motion | Where |
|---|---|---|
| Cold start | Candles print up to a dashed "now", a "?" waits; after 3.5s a line explains the server is waking | `index.html`, `.boot` |
| Page change | The new page fades in and rises 8px | `.page` |
| Home hero | Headline lines rise (0 and 90ms), "playing." stamps on (380ms), lede, buttons and stats follow (260 to 420ms), the chart card slides in and its candles deal left to right | `.hero-line`, `.chip`, `.live-card`, `tradeground.revealCandles` |
| Hero demo | A candle a second prints at "now"; call Up or Down and the next 10 print into the hatched future, then the result | `HeroChart` |
| Timeframe switch | Indicator slides to the new tab; the chart dims while it loads | `.tabs::before`, `.chart-card.loading` |
| New chart | Candles deal in left to right | `revealCandles` |
| Making a call | The pressed button stays down; the future replays a candle every 70ms; the call level draws across | `.call.chosen`, `.candle.fresh`, `.call-level` |
| Verdict | Card rises with an overshoot, the mark stamps; right = confetti, wrong = one small shake | `.verdict` |
| Run tally | The streak number, right/wrong counts and newest pip pop when they change; 3+ in a row turns the flame yellow | `.anim-pop`, `.pip.new`, `.streak.hot` |
| Order book | A level that appears or changes size flashes sun once; the spread text fades on change | `.level.changed`, `.spread span` |
| Trades and news | New rows drop in from the top and flash their side's colour | `.feed li.fresh` |
| Positions | Cash, position and P&L pop when they change | `.stats .anim-pop` |
| Order ticket | Buy/sell indicator slides and takes the side's colour; the result line rises in, a rejection shakes | `.segmented`, `.ticket-result` |
| Room code | Tiles flip in one by one like a departures board | `.room-code span` |
| Dice | A revealed die spins over; at settlement the hidden ones turn in sequence | `.die.flip` |
| Settlement | Panel rises, "Settled at" stamps, rows follow | `.results` |
| Dialogs and toasts | Rise in; fade and drop out (Escape too) | `dialog.howto`, `.toast.leaving` |
| "End the round" armed | Turns orange and nudges, so the second click is a choice | `.btn.armed` |

**Reduced motion.** Under `prefers-reduced-motion: reduce` every animation and transition collapses to
1ms (so things that fade in still end up visible), loops stop, confetti is hidden, and the C# side skips
the hero ticker, the candle replay and the Web Animations calls.

**To replay an animation when a value changes** (Blazor reuses elements), give the element a `@key`
that changes with the value: `<span class="anim-pop" @key="cash">@cash</span>`.

## Components and classes

| Class | What it is |
|---|---|
| `.page`, `.page-head`, `.title-row`, `.section-head`, `.stack`, `.cta` | Page frame, title rows (title left, actions right), vertical stacks, button rows |
| `.btn` + `.btn-primary` / `.btn-dark` / `.btn-light` / `.btn-ghost` / `.btn-buy` / `.btn-sell` | Buttons with an edge. Sizes `.btn-sm` (44px hit area kept), `.btn-lg`, `.btn-block`. `disabled` dims |
| `.card`, `.panel`, `.panel-head`, `.card-raised`, `.panel-raised` | Surfaces. `.panel` is a grid with an `h2` title; `-raised` adds the edge |
| `.badge` + `.badge-up` / `-down` / `-sun` / `-ink` / `-mint` / `-quiet` | Small status labels (`.tag` and `.pill` are older names) |
| `.field` (label + input/select), `.input`, `.field-hint`, `.form-error` | Form fields; `aria-invalid="true"` turns the border red |
| `.tabs`, `.segmented` (buttons with `aria-pressed`) | Switchers with a sliding indicator, up to 6 options; `.buy`/`.sell` buttons colour it |
| `.stat-tiles` (`dl` of `div > dt + dd`) | Stat tiles; value above label. `.tally` and `.stats` are the game versions |
| `.table` (+ `tr.me`), `.table-wrap` | Number tables, right-aligned; wrap to scroll sideways on phones |
| `.waiting` + `.loader` (three `i`), `.skeleton` | Loading states |
| `.empty`, `.notice` (the `Notice` component) | Empty and error states |
| `.up`, `.down`, `.side-buy`, `.side-sell`, `.muted`, `.num`, `.visually-hidden` | Text utilities |
| `.anim-enter`, `.anim-pop`, `.anim-stamp`, `.anim-shake`, `.anim-flash` | One-shot motion on insert |
| `.pulse` | A breathing live dot (uses `currentColor`) |
| `kbd` | A key cap |

Game-specific pieces: `.chart*`, `.candle`, `.future-zone`, `.call`, `.streak`, `.pip`, `.verdict`,
`.live-card` (home), `.game`, `.meter` (difficulty as three candles), `.rail`, `.die`, `.ladder`,
`.level`, `.feed`, `.room-code`, `.results`.

## Light and dark

Dark mode follows the system (`prefers-color-scheme`). The tokens swap; components don't need their own
dark rules, with three exceptions: dark screens get a hairline outline so they don't melt into a dark
page, the error bar switches to ink text, and candles use a brighter cobalt.

## Constraints that shaped this

- **Content Security Policy** `default-src 'self'; script-src 'self' 'wasm-unsafe-eval'`: no inline
  styles or scripts, no CDNs or hosted fonts. Varying positions use fixed classes (axis labels, stagger
  delays, tab indexes via `:has()`) or SVG attributes (depth bars, candles). Timed motion that CSS can't
  express uses the Web Animations API from `wwwroot/js/tradeground.js`.
- **Accessibility**: visible focus everywhere (3px ring, sun on dark screens), AA contrast in both
  schemes, 44px touch targets, live regions for results and news, no horizontal scroll at 360px.
