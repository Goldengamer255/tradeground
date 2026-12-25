# Lesson 09: Blazor WebAssembly and the design system

> About 30 minutes. You need: the repo open, `dotnet run --project src/Tradeground.Api`, and a
> browser with developer tools (F12).
> Previous: [08 SQL, EF Core and Identity](08-sql-ef-core-identity.md) · [Course index](README.md) ·
> Next: [10 Testing](10-testing.md)

> **Heads up:** the site's *look* is being redesigned right now (a bright, illustrated "market town"
> style). This lesson teaches the Blazor ideas and the design-system idea using code that the redesign
> doesn't change: components, parameters, data binding, services, JS interop, the security rules and
> the browser/server split. If a colour or a class name in the CSS has changed by the time you read
> this, the ideas still hold.

## In one sentence

The Tradeground website is a C# app compiled to run *inside the browser* on WebAssembly, built from
small reusable components that call the API through typed services, using a tiny JavaScript file only
for things C# can't reach, all inside a strict security policy that forbids inline scripts and styles.

---

## Part 1: The plain-English picture

### What Blazor WebAssembly is (and isn't)

Let's untangle the names first, because they get mixed up a lot:

| Thing | What it is | Language you write |
|---|---|---|
| **React** | A JavaScript library for building UIs out of components | JavaScript / JSX (or TypeScript) |
| **Angular** | A full JavaScript framework (routing, forms, DI built in) | TypeScript |
| **TypeScript** | A *language*: JavaScript with types. Not a framework | TypeScript |
| **Blazor** | Microsoft's framework for building UIs out of components | C# and Razor (HTML + C#) |
| **WebAssembly (WASM)** | A *format* browsers can run, like a second "machine language" next to JavaScript | You don't write it; compilers produce it |
| **Blazor WebAssembly** | Blazor where the .NET runtime itself is shipped to the browser as WebAssembly, and your C# runs there | C# |

So: **Blazor is to C# what React is to JavaScript.** Both build a page out of components, both
re-render when data changes, both use a "virtual DOM"-style diff to update only what changed. The
difference is the language and how it gets into the browser.

Analogy: a browser normally only "speaks" JavaScript. WebAssembly is like giving the browser a
second language it understands natively. Blazor WebAssembly ships a small .NET runtime (compiled to
WebAssembly) to the browser, and that runtime runs your compiled C#. The server just hands out
files, like any static website.

```
Your C# (.razor, .cs) --build--> .NET assemblies (.dll / .wasm files)
                                       |
                    downloaded once by the browser
                                       v
Browser: [ .NET runtime on WebAssembly ] runs your components --> updates the page (DOM)
                                       |
                       fetch / WebSocket calls to the API
```

### Why C# in the browser for this project?

- **One language end to end.** The API, the game rules and the web app are all C#.
- **Shared types.** The request/response classes in `Tradeground.Contracts` are the *same code* on
  both sides, so the browser and server can't disagree about a field name.
- **The trade-off:** a bigger first download than a small React app (the .NET runtime), so there's a
  loading screen. Worth knowing for interviews: be honest about trade-offs.

### Components, like LEGO bricks

A **component** is a reusable piece of UI: a `.razor` file that mixes HTML with C#. Small components
(`Notice`, `FieldError`, `OrderBook`) are snapped together into pages (`UpOrDown`, `Room`). A page is
just a component with an `@page "/address"` line at the top.

| React | Blazor |
|---|---|
| `function OrderBook(props)` | `OrderBook.razor` |
| `props.book` | `[Parameter] public BookSnapshot Book { get; set; }` |
| `props.children` | `[Parameter] public RenderFragment? ChildContent { get; set; }` |
| `onPick` callback prop | `[Parameter] public EventCallback<...> OnPick { get; set; }` |
| `useState` | an ordinary private field, e.g. `private ChartView? chart;` |
| `useEffect(() => ..., [])` | `OnInitializedAsync()` / `OnAfterRenderAsync(firstRender)` |
| `key={id}` in a list | `@key="id"` |
| `setState` causes a re-render | Blazor re-renders after events automatically; `StateHasChanged()` forces one |
| Context or a store | A **service** injected with `@inject` |

---

## Part 2: Walk the real code

### 2.1 Where the app starts

[src/Tradeground.Web/Program.cs](../../src/Tradeground.Web/Program.cs#L7-L24), lines 7 to 24:

```csharp
var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<TradegroundApi>();
builder.Services.AddScoped<BrowserStorage>();
...
await builder.Build().RunAsync();
```

- `RootComponents.Add<App>("#app")`: "draw the `App` component inside the element with id `app`".
  In [index.html](../../src/Tradeground.Web/wwwroot/index.html#L24-L39) that element first holds a
  plain-HTML loading screen, which Blazor replaces once it starts.
- `builder.Services.Add...`: **dependency injection (DI)**, the same idea as on the server. Register
  a service once; any component can ask for it with `@inject`.
- `HttpClient` with `BaseAddress` set to wherever the app was loaded from: the API lives on the
  same origin, so `"api/charts"` just works.
- In Blazor WebAssembly, `AddScoped` effectively means "one per browser tab", because the whole app
  is one long-lived scope.

[App.razor](../../src/Tradeground.Web/App.razor) is the **router**: it reads the address and picks
the page whose `@page` matches, wrapping it in the shared layout. Unknown addresses show a `Notice`.

### 2.2 A small component with parameters

[Components/Notice.razor](../../src/Tradeground.Web/Components/Notice.razor), all 21 lines:

```razor
<section class="page">
    <div class="notice">
        ...
        <h1>@Title</h1>
        <p>@Body</p>
        <div class="cta">@ChildContent</div>
    </div>
</section>

@code {
    [Parameter, EditorRequired] public string Title { get; set; } = "";
    [Parameter, EditorRequired] public string Body { get; set; } = "";
    [Parameter] public RenderFragment? ChildContent { get; set; }
}
```

- `@Title` prints a C# value into the HTML (safely escaped, so `<script>` shows as text).
- `[Parameter]` makes a property settable from outside, like a React prop. `EditorRequired` makes
  the IDE warn if you forget it.
- `RenderFragment? ChildContent` is "whatever markup is placed between my tags", like
  `props.children`.

Using it, in [UpOrDown.razor](../../src/Tradeground.Web/Pages/UpOrDown.razor#L11-L16):

```razor
<Notice Title="Couldn't load the chart" Body="@error">
    <a class="btn btn-primary" href="">Back to the games</a>
</Notice>
```

The `<a>` link becomes the `ChildContent`.

### 2.3 Events going up: `EventCallback`

Data flows **down** through parameters; events flow **up** through callbacks.
[Components/OrderBook.razor](../../src/Tradeground.Web/Components/OrderBook.razor#L25-L32), lines 25 to 32:

```csharp
[Parameter, EditorRequired] public BookSnapshot Book { get; set; } = default!;
[Parameter] public bool Clickable { get; set; }
[Parameter] public EventCallback<(Side Side, long Price)> OnPick { get; set; }
```

When a player clicks a price level (line 88):

```razor
<button type="button" ... @onclick="() => OnPick.InvokeAsync((action, level.Price))">
```

and the parent page listens (in `Room.razor`, line 205):

```razor
<OrderBook Book="book" Words="words" Clickable="@(!IsHost && phase == RoomPhase.Trading)" OnPick="PickLevel" />
```

The order book doesn't know what "picking" means; the page decides (it fills in the order ticket).
That keeps the component reusable.

### 2.4 Reacting to new parameters: `OnParametersSet`

[OrderBook.razor](../../src/Tradeground.Web/Components/OrderBook.razor#L39-L54), lines 39 to 54. Every
time the parent passes a new `Book`, `OnParametersSet` compares it with the previous one and remembers
which price levels changed, so they can flash once. It skips work if the snapshot's sequence number
hasn't moved. This is like a React `useEffect` that depends on `[props.book]`.

### 2.5 Data binding: `@bind`

[Pages/SignIn.razor](../../src/Tradeground.Web/Pages/SignIn.razor#L44-L49), lines 44 to 49:

```razor
<form class="account-form" @onsubmit="Submit" @onsubmit:preventDefault>
    <input ... @bind="email" @bind:event="oninput" />
```

- `@bind="email"` is **two-way binding**: the input shows the `email` field, and typing updates the
  field. In React you'd write `value={email} onChange={e => setEmail(e.target.value)}`.
- `@bind:event="oninput"` updates on every keystroke (the default is when the box loses focus).
- `@onsubmit:preventDefault` stops the browser doing a full-page form post; C# handles it instead.

### 2.6 The lifecycle: when does my code run?

```mermaid
flowchart TD
    A[Component created, parameters set] --> B[OnInitialized / OnInitializedAsync<br/>runs once: load data]
    B --> C[OnParametersSet / OnParametersSetAsync<br/>runs whenever parameters change]
    C --> D[Render: HTML diffed into the page]
    D --> E[OnAfterRender / OnAfterRenderAsync firstRender<br/>the elements exist now: safe to call JavaScript]
    E -->|event, StateHasChanged, new parameters| C
```

The Up or Down page shows both async hooks.
[UpOrDown.razor](../../src/Tradeground.Web/Pages/UpOrDown.razor#L208-L245), lines 208 to 245:

```csharp
protected override async Task OnInitializedAsync()
{
    var loaded = await Api.GetTimeframes();
    ...
    key = await Storage.GetSession(KeyName);
    if (key is not null && await Api.GetChart(key, timeframe) is { Ok: true, Data: { } existing })
    {
        chart = existing;
    }
    else
    {
        var started = await Api.StartChart(timeframe);
        ...
    }
```

- Runs **once**, when the page opens. It loads data: the timeframes, then either carries on this tab's
  game (a key saved in `sessionStorage`) or starts a new one.
- Important: Blazor **renders once before this finishes** (while it awaits the API), which is why the
  page has a "Dealing a chart…" loading state (lines 17 to 24), and renders again when it completes.

Lines 247 to 270:

```csharp
protected override async Task OnAfterRenderAsync(bool firstRender)
{
    if (firstRender)
    {
        reducedMotion = await JS.InvokeAsync<bool>("tradeground.prefersReducedMotion");
        self = DotNetObjectReference.Create(this);
        keys = await JS.InvokeAsync<IJSObjectReference>("tradeground.listenForKeys", self, new[] { "ArrowUp", "ArrowDown", "Enter" });
    }

    // The first chart usually arrives after the first render ...
    if (chart is not null && !guideChecked)
    {
        guideChecked = true;
        await HowTo.ShowFirstTime(HowTo.UpOrDown);
    }
    ...
}
```

- `OnAfterRenderAsync` runs **after every render**. `firstRender` is true only the first time.
- It's the right place for JavaScript calls, because the HTML elements now exist.
- The guide check is deliberately **not** inside `if (firstRender)`. That was a real bug: on the first
  render the chart hadn't arrived yet (still loading), so the guide was never shown, and the first
  render never happens again. A browser test caught it. You'll see the full story in
  [lesson 10](10-testing.md).

### 2.7 Cleaning up: `IAsyncDisposable`

Line 2 says `@implements IAsyncDisposable`, and lines 391 to 407 remove the keyboard listener when you
leave the page. Forgetting this is a memory leak, and a bug: the old page would keep receiving key
presses. Same idea as returning a cleanup function from React's `useEffect`.

### 2.8 Services: sharing state between components

Two components that aren't parent and child can share through a service. The account menu and every
account page need to know who's signed in.
[Services/AccountSession.cs](../../src/Tradeground.Web/Services/AccountSession.cs#L14-L28), lines 14 to 28:

```csharp
public sealed class AccountSession(AccountApi api)
{
    public bool Enabled { get; private set; }
    public AccountUser? User { get; private set; }
    public event Action? Changed;
    public Task EnsureLoaded() => _loading ??= Reload();
```

- It asks the server once (`/api/account/status`) and caches the answer (`??=` means "only if not
  already set").
- It raises a `Changed` **event** when you sign in or out.

[Components/AccountMenu.razor](../../src/Tradeground.Web/Components/AccountMenu.razor#L21-L32) listens:

```csharp
protected override async Task OnInitializedAsync()
{
    Account.Changed += Redraw;
    await Account.EnsureLoaded();
}
private void Redraw() => InvokeAsync(StateHasChanged);
public void Dispose() => Account.Changed -= Redraw;
```

- `StateHasChanged()` tells Blazor "my data changed, re-render me". Blazor does this automatically
  after a UI event *inside* the component, but not when something *outside* (an event, a SignalR
  message) changes data.
- `InvokeAsync(...)` runs it on Blazor's own context, the safe way to re-render from a callback.
- Unsubscribe in `Dispose`, or a closed component would keep getting events.

Note the security comment in `AccountSession` (lines 10 to 13): the browser never decides on its own
that someone is signed in; it only shows what the server said, and the server checks the cookie on
every request.

### 2.9 HttpClient and shared Contracts

[Services/TradegroundApi.cs](../../src/Tradeground.Web/Services/TradegroundApi.cs#L23-L25) wraps every
API call in one place:

```csharp
public sealed class TradegroundApi(HttpClient http)
{
    private static readonly TradegroundJsonContext Json = TradegroundJsonContext.Default;

    public Task<ApiResult<ChartView>> CallChart(string key, Direction direction, string timeframe) =>
        Send(HttpMethod.Post, "api/charts/mine/call", Json.ChartView,
             Body(new CallRequest(direction, timeframe), Json.CallRequest), (ApiHeaders.ChartKey, key));
```

- `ChartView`, `CallRequest`, `Direction` and `ApiHeaders.ChartKey` all come from
  **`Tradeground.Contracts`**, the project the API also uses. Rename a field there and *both* sides
  fail to compile until fixed. In a MERN app, the front end and back end can silently disagree.
- The secret chart key travels in a header (`X-Chart-Key`), never in the URL (lesson 11).
- `Send` (lines 110 to 144) never throws: it returns an `ApiResult<T>` with either data or a readable
  error message. Pages just check `result.Ok`.

### 2.10 The source-generated JSON context and trimming

When the browser app is published, the build **trims** it: it removes code that nothing seems to use,
to shrink the download. Problem: normal JSON (de)serialisation uses **reflection** (inspecting types
at runtime), and the trimmer can't see what reflection needs, so it might delete it.

The fix is in [TradegroundJsonContext.cs](../../src/Tradeground.Contracts/TradegroundJsonContext.cs#L16-L54),
lines 16 to 54:

```csharp
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(ChartView))]
[JsonSerializable(typeof(CallRequest))]
...
public sealed partial class TradegroundJsonContext : JsonSerializerContext;
```

A **source generator** writes the JSON code for every listed type **at compile time**. Nothing to trim
away, and faster too. `Json.ChartView` above is that generated code.

> **Gotcha:** add a new contract type and forget its `[JsonSerializable]` line, and the browser can't
> (de)serialise it. Adding the line is part of adding an endpoint.

Another download-size setting: [Tradeground.Web.csproj](../../src/Tradeground.Web/Tradeground.Web.csproj#L8)
sets `InvariantGlobalization`, so no culture data ships; the app formats its own numbers and dates.

### 2.11 The browser never references `Tradeground.Game`

This is the single most important architecture rule on the front end. Look at what the web project
references, [Tradeground.Web.csproj](../../src/Tradeground.Web/Tradeground.Web.csproj#L14-L16):

```xml
<ProjectReference Include="..\Tradeground.Contracts\Tradeground.Contracts.csproj" />
```

Only Contracts (which brings the small, pure `Tradeground.Engine` for order-book types like `Side`).
Never `Tradeground.Game`. Why? **Everything the browser app references is downloaded to the player's
machine.** `Tradeground.Game` contains the embedded chart data *including the future candles* and the
hidden dice. If the browser referenced it, anyone could open the download and read the answers. The
comment in [Tradeground.Contracts.csproj](../../src/Tradeground.Contracts/Tradeground.Contracts.csproj#L2-L6)
says the same, and a test enforces it
([WebTests.cs](../../tests/Tradeground.Web.Tests/WebTests.cs#L93-L101)):

```csharp
var referenced = typeof(Format).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToList();
referenced.ShouldContain("Tradeground.Contracts");
referenced.ShouldNotContain("Tradeground.Game");
referenced.ShouldNotContain("Tradeground.Api");
```

### 2.12 JS interop: the small JavaScript bridge

Some browser features have no C# API in Blazor: `localStorage`, the native `<dialog>`, keyboard
listeners on the whole document, the clipboard, the Web Animations API. For those there's one file,
[wwwroot/js/tradeground.js](../../src/Tradeground.Web/wwwroot/js/tradeground.js), defining
`window.tradeground = { ... }`.

**C# calling JavaScript.** [Services/BrowserStorage.cs](../../src/Tradeground.Web/Services/BrowserStorage.cs#L10-L19):

```csharp
public sealed class BrowserStorage(IJSRuntime js)
{
    public ValueTask<string?> GetSession(string key) =>
        js.InvokeAsync<string?>("tradeground.storageGet", "sessionStorage", key);
```

and the JavaScript side, [tradeground.js](../../src/Tradeground.Web/wwwroot/js/tradeground.js#L7-L13):

```js
storageGet(kind, key) {
  try {
    return window[kind].getItem(key);
  } catch {
    return null;   // storage blocked (private mode): forget things instead of crashing
  }
},
```

`IJSRuntime.InvokeAsync` calls a JavaScript function by name and converts the result back to C#.

**JavaScript calling C#.** The keyboard shortcuts go the other way. In `UpOrDown.razor`,
`DotNetObjectReference.Create(this)` hands JavaScript a reference to the page, and
[tradeground.js](../../src/Tradeground.Web/wwwroot/js/tradeground.js#L42-L55) calls back:

```js
dotNetPage.invokeMethodAsync("OnShortcut", event.key);
```

which lands in a C# method marked `[JSInvokable]`
([UpOrDown.razor](../../src/Tradeground.Web/Pages/UpOrDown.razor#L272-L290)). `listenForKeys` returns
an object with a `dispose` function; C# keeps it as an `IJSObjectReference` and calls it on cleanup.

**Passing an element.** `@ref="chartCard"` gives C# an `ElementReference` to a real DOM element, which
it passes to `tradeground.revealCandles(root)` to animate the candles.

### 2.13 Living inside the Content Security Policy

The server sends this header on every response
([Program.cs](../../src/Tradeground.Api/Program.cs#L64-L73), lines 64 to 73):

```
default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; img-src 'self' data:; ...
```

A **Content Security Policy (CSP)** is a list of rules the browser enforces: "only load things from
these places". Here it means:

- Scripts only from this site's own files. **No inline scripts** (`<script>alert(1)</script>` in the
  page) and no `onclick="..."` attributes. If an attacker ever injected HTML, their script wouldn't run.
- **No inline styles** either: `style="width: 40%"` is blocked, because `default-src 'self'` covers
  styles and there's no `'unsafe-inline'`.
- `'wasm-unsafe-eval'` is the one extra permission: it lets the browser compile the .NET runtime,
  which is WebAssembly, not script.
- No CDNs, no Google Fonts: fonts are self-hosted, so no third party learns a player's IP address.

So how does the UI draw a depth bar 40% wide, or move a chart label, without inline styles? Three
tricks, all in code that the redesign keeps:

1. **SVG attributes are allowed.** An SVG `<rect width="40">` is an attribute, not a style.
   [OrderBook.razor](../../src/Tradeground.Web/Components/OrderBook.razor#L100-L103), lines 100 to 103:

   ```razor
   @* The depth bar is SVG: its width is an attribute, which the security policy allows (inline styles it doesn't). *@
   <svg class="bar" viewBox="0 0 100 1" preserveAspectRatio="none" aria-hidden="true">
       <rect x="@(isAsk ? 100 - width : 0)" y="0" width="@width" height="1" />
   </svg>
   ```

   [ChartScale.cs](../../src/Tradeground.Web/Components/ChartScale.cs#L14-L31) turns prices into SVG
   percentage coordinates ("37.5%") the same way.
2. **Fixed CSS classes** for things that vary among a few options (`class="pip win"`,
   `"level ask changed"`), chosen in C#.
3. **The Web Animations API** for timed motion CSS can't express on its own (candles dealing in, the
   draining time bar). `element.animate(...)` from a script file is allowed; an inline style isn't.
   See the comment at [tradeground.js](../../src/Tradeground.Web/wwwroot/js/tradeground.js#L76-L78).

A test pins the policy down
([WebHostingTests.cs](../../tests/Tradeground.Api.Tests/WebHostingTests.cs#L12-L26)): the home page
must have `default-src 'self'`, `script-src 'self' 'wasm-unsafe-eval'`, and must **not** contain
`unsafe-inline`.

### 2.14 Live updates with SignalR (C# client)

The Market Maker page connects to the server's SignalR hub with the C# client
([Room.razor](../../src/Tradeground.Web/Pages/Room.razor#L437-L453), lines 437 to 453):

```csharp
hub = new HubConnectionBuilder()
    .WithUrl(Nav.ToAbsoluteUri(MarketEvents.HubPath))
    .WithAutomaticReconnect()
    .AddJsonProtocol(o => o.PayloadSerializerOptions.TypeInfoResolverChain.Insert(0, TradegroundJsonContext.Default) ...)
    .Build();

hub.On<BookSnapshot>(MarketEvents.BookUpdated, snapshot => OnUi(() => ApplyBook(snapshot)));
```

Then `CatchUp` (lines 482 onwards) **subscribes first, then fetches** the current state. If it fetched
first, an event arriving between the fetch and the subscribe would be lost. Good detail for an
interview about real-time systems.

---

## Part 3: A design system = tokens + components

### The idea in plain English

A **design system** is a shared vocabulary for how the site looks, so every page feels like the same
product and nobody picks colours by eye.

Analogy: a paint shop's colour chart plus a box of pre-made furniture. You don't mix "a nice blue"
each time; you pick "Cobalt No. 3" from the chart. You don't build a new chair; you use the standard
one.

It has two layers:

1. **Design tokens**: named values for colour, type size, spacing, corner radius, shadow and motion
   timing, stored as CSS custom properties: `--up`, `--surface`, `--s-4` (16px), `--r-lg`,
   `--dur-enter`, `--ease-out`. Pages use the *names*, never raw values like `#2f5bff` or `16px`.
   Change a token once and every page follows; dark mode is just a second set of token values.
2. **Components**: reusable pieces built from tokens. In CSS, classes like `.btn`, `.card`,
   `.badge`, `.field`, `.table`. In Blazor, components like `Notice`, `FieldError`, `AccuracyBars`,
   `OrderBook`.

Tokens also carry **meaning**, not just looks. A token like `--up` means "price up / buy / gain",
whatever colour it currently is. The current system uses blue and orange rather than green and red
so red-green colour-blind players can tell up from down, and pairs colour with text or an icon so
colour is never the only signal.

The rules live in [docs/DESIGN.md](../DESIGN.md) (being rewritten for the new look) and the tokens in
`wwwroot/css/app.css`. The *rules about motion* are a good interview topic whatever the look:

- Motion explains a change (a new candle grows in, a changed book level flashes once).
- Only `transform` and `opacity` animate, so nothing causes layout shift.
- Everything switches off under `prefers-reduced-motion` (both CSS and the C# side check it:
  `tradeground.prefersReducedMotion()`).

### Accessibility is part of the component

Look at [FieldError.razor](../../src/Tradeground.Web/Components/FieldError.razor):

```razor
@if (Message is not null)
{
    <p class="field-error" id="@Id">@Message</p>
}
```

and how `SignIn.razor` links the input to it with `aria-describedby` and `aria-invalid`. A screen
reader then reads the error when the box is focused. Build it into the component once and every form
gets it. [AccuracyBars.razor](../../src/Tradeground.Web/Components/AccuracyBars.razor) does the same
for charts: the bars are `aria-hidden`, and the numbers are in real text beside them.

---

## Your turn

### Exercise 1: Watch the lifecycle happen

1. In [UpOrDown.razor](../../src/Tradeground.Web/Pages/UpOrDown.razor), add
   `Console.WriteLine($"Init start, chart null? {chart is null}");` as the first line of
   `OnInitializedAsync`, and `Console.WriteLine($"After render: first={firstRender}, chart null? {chart is null}");`
   as the first line of `OnAfterRenderAsync`.
2. Run the app, open http://localhost:5080/chart, open the browser console (F12).
3. Before running, predict: how many "After render" lines, and is `chart` null on the first one?
4. Then undo your changes (`git checkout -- src/Tradeground.Web/Pages/UpOrDown.razor`).

<details><summary>What you should see, and why</summary>

`Console.WriteLine` in Blazor WebAssembly writes to the browser console. You'll see "Init start"
first, then "After render: first=True, chart null? True" (Blazor rendered the loading state while
the API calls were still running), then at least one more "After render: first=False, chart null?
False" once the chart arrived. That second render is exactly why the first-time guide check had to
move out of `if (firstRender)`.

</details>

### Exercise 2: Break the security policy on purpose

1. In [Notice.razor](../../src/Tradeground.Web/Components/Notice.razor), change `<h1>@Title</h1>` to
   `<h1 style="color: red">@Title</h1>`.
2. Run the app and visit an address that doesn't exist, e.g. http://localhost:5080/nope.
3. Is the heading red? Look in the console for a message about "Content Security Policy".
4. Now make the heading red the CSP-friendly way (hint: a class), then revert everything.

<details><summary>Hints</summary>

- The heading stays its normal colour and the console reports the inline style was refused because it
  violates the `default-src 'self'` directive (no `'unsafe-inline'`). That's the policy working.
- The allowed way: add a class (`<h1 class="notice-alert">`) and a rule for it in a stylesheet file.
  Better still, use an existing token, e.g. `color: var(--bad)`, so it follows the design system and
  dark mode.

</details>

### Exercise 3: Prove the "never reference Game" rule is enforced

1. In [Tradeground.Web.csproj](../../src/Tradeground.Web/Tradeground.Web.csproj), add
   `<ProjectReference Include="..\Tradeground.Game\Tradeground.Game.csproj" />` next to the Contracts
   reference.
2. Use something from it in the Web project, e.g. add the line `_ = typeof(Tradeground.Game.GameRoom);`
   as the first line of the `Number` method in `Services/Format.cs`. (A reference that's never used is
   dropped by the compiler, so the test wouldn't notice it.)
3. Run `dotnet test tests/Tradeground.Web.Tests`. Which test fails, and what does its message say?
4. Revert both changes.

<details><summary>Hint</summary>

`BrowserSafetyTests.The_browser_app_never_ships_the_game_logic` fails on
`referenced.ShouldNotContain("Tradeground.Game")`. Explain to yourself, out loud, what a player could
do if this reference shipped: open the browser's network tab, download `Tradeground.Game.wasm` (or
the .dll), decompile it, and read the future candles.

</details>

---

## Check yourself

1. Is Blazor a language? What do you actually write?
2. A parent passes data to a child component through ___; the child tells the parent something
   happened through ___.
3. Why is it safe to call JavaScript in `OnAfterRenderAsync` but not in `OnInitializedAsync`?
4. What problem does the source-generated `TradegroundJsonContext` solve?
5. Name two ways the UI positions or animates things without inline styles.

<details><summary>Answers</summary>

1. No. Blazor is a UI framework. You write C# and Razor (HTML mixed with C#); it compiles to .NET
   assemblies that a .NET runtime, itself compiled to WebAssembly, runs in the browser.
2. `[Parameter]` properties; an `EventCallback` (e.g. `OnPick`).
3. In `OnAfterRenderAsync` the HTML elements exist in the page, so JavaScript can find and use them.
   `OnInitializedAsync` runs before the first render, when there's nothing on the page yet.
4. Trimming removes code that looks unused; reflection-based JSON needs code the trimmer can't see.
   The source generator writes the (de)serialisation code at compile time, so it survives trimming
   (and is faster).
5. Any two of: SVG attributes (`width`, `x`, percentage coordinates via `ChartScale`), fixed CSS classes
   chosen in C#, and the Web Animations API (`element.animate`) from the script file.

</details>

---

## Interview questions

**Q1. "Why Blazor instead of React?"**

> I wanted the whole stack in C#. The main win is shared contracts: the request and response types
> are one project that both the API and the browser app reference, so they can't drift apart; a
> renamed field is a compile error, not a runtime bug. Components, parameters, events and lifecycle
> map closely onto React's props, callbacks and effects, so the concepts carry over. The trade-off is a
> larger first download because the .NET runtime ships to the browser, which I cover with a plain-HTML
> loading screen. For a team of JavaScript developers I'd probably pick React or Next.js.

**Q2. "How do you stop players cheating by reading the answers in the browser?"**

> The browser app only references the shared contracts project, never the game project that holds the
> chart data and hidden dice, and a unit test fails the build if that reference ever appears. The
> server sends only what a player is allowed to see: history candles until you call, played candles in
> Trade Through History, and prices as an index where "now" is 100 with no timestamps, so even the
> price doesn't give the market away.

**Q3. "Your CSP forbids inline styles. How do you draw dynamic charts?"**

> The charts are SVG built in Razor, and SVG geometry is attributes, which CSP allows; positions are
> percentages computed in C#. Things that vary among a few states use fixed CSS classes. Timed motion
> uses the Web Animations API from our own script file. And a test asserts the policy never gains
> `unsafe-inline`.

**Q4. "How does real-time work in the front end?"**

> The C# SignalR client connects to a hub on the same origin and registers handlers for events like
> `bookUpdated`. On connect, it subscribes first and then fetches the current state, so nothing that
> happens in between is missed. It reconnects automatically and re-syncs after reconnecting. Actions
> still go over REST; SignalR is only for pushes.

**Q5. "What is a design system and why bother on a solo project?"**

> Tokens (named colours, spacing, type sizes, radii and motion timings) plus reusable components built
> on them. Even solo, it made pages consistent, made dark mode a token swap rather than a rewrite, and
> let me bake accessibility into components, like errors linked to inputs with `aria-describedby`, so
> every form gets it for free.

---

## Words to know

| Word | Meaning |
|---|---|
| **WebAssembly (WASM)** | A compact binary format browsers run natively, alongside JavaScript. |
| **Blazor WebAssembly** | Blazor with the .NET runtime running in the browser on WASM; your C# runs client-side. |
| **Razor / .razor file** | HTML mixed with C# (`@` switches to C#); one component per file. |
| **Component** | A reusable piece of UI with its own markup, state and logic. |
| **`@page`** | Makes a component a page at an address (`@page "/chart"`). |
| **`[Parameter]`** | A component input set by its parent, like a React prop. |
| **`RenderFragment` / `ChildContent`** | Markup passed into a component, like `props.children`. |
| **`EventCallback`** | A callback parameter for telling the parent something happened. |
| **`@bind`** | Two-way binding between an input and a field. |
| **Lifecycle methods** | `OnInitializedAsync`, `OnParametersSet`, `OnAfterRenderAsync(firstRender)`. |
| **`StateHasChanged` / `InvokeAsync`** | Ask for a re-render / run code on Blazor's context, e.g. from an event. |
| **`@key`** | Tells the diff which element is which; a changing key forces a fresh element. |
| **Dependency injection / `@inject`** | Register services once, ask for them anywhere. |
| **JS interop** | C# calling JavaScript (`IJSRuntime`) and JavaScript calling C# (`[JSInvokable]`). |
| **Trimming** | Removing unused code from the published app to shrink the download. |
| **Source generator** | Compile-time code generation; here, the JSON (de)serialisers. |
| **Content Security Policy (CSP)** | A response header listing what the browser may load or run. |
| **Design token** | A named design value (`--up`, `--s-4`) used instead of raw values. |
| **Design system** | Tokens + components + rules shared by every page. |
| **`prefers-reduced-motion`** | A user setting the site respects by switching animations off. |
