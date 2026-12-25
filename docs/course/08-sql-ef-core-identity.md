# Lesson 08: Databases, SQL, EF Core and Identity

> About 30 minutes. You need: the repo open, and Docker if you want to do the hands-on parts.
> [Course index](README.md) · Next: [09 Blazor and design](09-blazor-and-design.md)

## In one sentence

Signed-in players' Up or Down calls and Trade Through History results are saved as rows in a
PostgreSQL database, which C# talks to through EF Core, while ASP.NET Core Identity handles
passwords, lockout and the sign-in cookie; and if no database is configured, the whole thing
switches off and the games carry on for guests.

---

## Part 1: The plain-English picture

### What a relational database is

Think of a **spreadsheet workbook**:

| Spreadsheet word | Database word | In Tradeground |
|---|---|---|
| A workbook | A **database** | `tradeground` |
| One sheet | A **table** | `users`, `chart_calls`, `history_results` |
| A column header | A **column** | `email`, `timeframe`, `final_value` |
| One row | A **row** (or "record") | One player, or one Up or Down call |

The differences that matter:

1. **Every column has a type and rules.** `final_value` must be a whole number (`bigint`).
   `display_name` must be text of at most 20 characters and can never be empty. A spreadsheet lets you
   type "banana" into a number column; a database refuses.
2. **Rows point at each other.** A row in `chart_calls` says *which player* made the call by storing
   that player's `id`. That link is called a **foreign key**.
3. **You ask questions in a language called SQL**, and the database works out the fastest way to
   answer them.
4. **It's safe with many users at once.** Two people saving at the same instant can't corrupt it.

"Relational" just means "tables that relate to each other through keys".

### The four key ideas, with an analogy

Picture a school office with a filing cabinet.

- **Primary key** = each student's unique student ID. No two students share one. In every
  Tradeground table, the `id` column is the primary key.
- **Foreign key** = writing a student ID on a detention slip. The slip doesn't copy the student's
  name and address; it just points at the student. `chart_calls.user_id` points at `users.id`.
- **Index** = the alphabetical tabs on the cabinet. Without them, you'd flip through every folder
  to find "Patel". With them, you jump straight there. Indexes make lookups fast but cost a little
  space and a little time on every insert.
- **Unique index** = a rule that two folders can't have the same tab. Tradeground uses one so that
  no two players can have the display name "Ana" (in any mix of upper and lower case).

### What EF Core is

**EF Core** (Entity Framework Core) is an **ORM**: an Object-Relational Mapper. It translates
between C# objects and database rows.

- You write C# classes (`ChartCallEntity`) and EF Core maps them to tables (`chart_calls`).
- You write C# queries with LINQ (`.Where(c => c.UserId == userId)`) and EF Core **translates them
  into SQL** and sends that to PostgreSQL.

If you used Mongoose in your MERN project, EF Core plays the same role: Mongoose sat between
JavaScript and MongoDB, EF Core sits between C# and PostgreSQL. The big difference is that
PostgreSQL is relational (tables, joins, strict types) while MongoDB stores JSON-like documents.

### What ASP.NET Core Identity is

**Identity** is Microsoft's ready-made library for user accounts. It knows how to:

- store users (it brings its own table columns: `email`, `password_hash`, `lockout_end` ...),
- hash passwords safely,
- count wrong passwords and lock an account,
- sign people in with a cookie.

Writing these yourself is how security bugs happen, so the app uses the library and only
configures it.

AWS equivalent: **Amazon Cognito** is a hosted user directory. Identity is different: it is a
library *inside your app* that stores users in *your* database.

### The shape of it

```mermaid
flowchart LR
    Game[Up or Down / Trade Through History] -->|"finished game"| IGR[IGameRecords]
    IGR -->|no database| No[NoGameRecords: does nothing]
    IGR -->|database configured| Ef[EfGameRecords]
    Ef --> EF[EF Core + Npgsql]
    Id[Identity: users, passwords, lockout] --> EF
    Dash[Dashboard + leaderboard endpoints] --> EF
    EF --> PG[(PostgreSQL)]
```

---

## Part 2: The real tables

The schema is created by one migration file. Here are the tables you need to know (Identity also
creates small `roles`, `user_claims`, `user_logins`, `user_roles`, `user_tokens` tables that the app
doesn't use yet).

```mermaid
erDiagram
    users ||--o{ chart_calls : "makes"
    users ||--o{ history_results : "finishes"
    users {
        text id PK
        varchar display_name "max 20, required"
        varchar normalized_display_name "UNIQUE index"
        varchar email
        varchar normalized_email "indexed"
        text password_hash
        timestamptz lockout_end
        int access_failed_count
        timestamptz created_at
    }
    chart_calls {
        bigint id PK
        text user_id FK
        varchar symbol
        timestamptz moment_now
        varchar timeframe
        varchar call
        boolean correct "null when flat"
        timestamptz at
    }
    history_results {
        bigint id PK
        text user_id FK
        varchar scenario_id
        varchar scenario_title
        varchar mode
        int minutes
        bigint starting_cash "cents"
        bigint final_value "cents"
        bigint buy_and_hold_value "cents"
        int rank
        int players
        timestamptz finished_at
    }
    data_protection_keys {
        int id PK
        text friendly_name
        text xml
    }
```

Three things to notice:

1. **Money is `bigint` cents**, never a floating-point number. 10,000.00 credits is stored as
   `1000000`. This is the "integer money" rule from earlier lessons, carried all the way into the
   database.
2. **`correct` can be null.** A call is right (`true`), wrong (`false`) or the price ended exactly
   flat (`null`). This matters for every count below.
3. **`data_protection_keys`** isn't game data at all. It stores the keys that encrypt the sign-in
   cookie (more on that in Part 6).

---

## Part 3: SQL basics, using the app's real queries

SQL reads almost like English. Every query below is one the dashboard or leaderboard really runs
(EF Core writes the exact SQL; the comments in the code show roughly what it produces).

### SELECT and WHERE: "give me these columns, from these rows"

```sql
SELECT c.correct
FROM chart_calls c
WHERE c.user_id = 'abc123'
ORDER BY c.at, c.id;
```

- `SELECT c.correct`: only the `correct` column.
- `FROM chart_calls c`: from the `chart_calls` table, nicknamed `c`.
- `WHERE c.user_id = ...`: only this player's rows.
- `ORDER BY c.at, c.id`: oldest first; if two calls have the same time, the lower id first, so the
  order is always the same.

The dashboard needs this to work out **streaks**, which depend on order.

### GROUP BY and COUNT: "squash rows into groups and count each group"

```sql
SELECT c.symbol, c.timeframe,
       count(*),
       count(*) FILTER (WHERE c.correct),
       count(*) FILTER (WHERE NOT c.correct)
FROM chart_calls c
WHERE c.user_id = 'abc123'
GROUP BY c.symbol, c.timeframe;
```

Imagine sorting a pile of call slips into little stacks, one stack per (market, timeframe) pair,
then counting each stack three ways:

- `count(*)`: every slip in the stack.
- `count(*) FILTER (WHERE c.correct)`: only the right ones.
- `count(*) FILTER (WHERE NOT c.correct)`: only the wrong ones.

`FILTER` is a PostgreSQL feature that counts only rows matching a condition. Notice that flat calls
(`correct` is null) are in the first count but in **neither** of the other two, because
`WHERE null` and `WHERE NOT null` are both "unknown", not true. That's exactly the rule the game
wants: flats are neither right nor wrong.

At most 4 markets x 5 timeframes = 20 rows come back, however many calls the player has made.

### ORDER BY with LIMIT: "the top N"

```sql
SELECT ... FROM chart_calls c
WHERE c.user_id = 'abc123'
ORDER BY c.at DESC, c.id DESC
LIMIT 20;
```

The 20 most recent calls. `DESC` means newest first.

### JOIN: "combine two tables using the key"

The leaderboard needs display names, but `chart_calls` only has `user_id`. A **JOIN** glues each
call to its player's row:

```sql
SELECT c.user_id, u.display_name,
       count(*) FILTER (WHERE c.correct) AS right,
       count(*) AS decided
FROM chart_calls c
JOIN users u ON c.user_id = u.id
WHERE c.correct IS NOT NULL
GROUP BY c.user_id, u.display_name
HAVING count(*) >= 20;
```

Read it in this order:

1. `FROM chart_calls c JOIN users u ON c.user_id = u.id`: put each call next to its owner.
2. `WHERE c.correct IS NOT NULL`: drop flat calls (only decided calls count for accuracy).
3. `GROUP BY` the player: one stack per player.
4. `HAVING count(*) >= 20`: keep only players with at least 20 decided calls. `HAVING` is like
   `WHERE`, but it filters **groups after** counting, while `WHERE` filters **rows before**.

Then the app sorts by accuracy and takes the top 20.

> **Common interview trap:** "What's the difference between WHERE and HAVING?" WHERE filters rows
> before grouping; HAVING filters groups after aggregation. You can't use `count(*)` in a WHERE.

---

## Part 4: Walk the real code

### 4.1 The DbContext: the C# picture of the database

[AppDbContext.cs](../../src/Tradeground.Api/Data/AppDbContext.cs#L17-L28), lines 17 to 28:

```csharp
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser>(options), IDataProtectionKeyContext
{
    public DbSet<ChartCallEntity> ChartCalls => Set<ChartCallEntity>();
    public DbSet<HistoryResultEntity> HistoryResults => Set<HistoryResultEntity>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
```

- A **DbContext** is your session with the database. Each `DbSet<T>` is one table you can query.
- It inherits from `IdentityDbContext<AppUser>`, which adds the `Users` table and the other Identity
  tables for free.
- `IDataProtectionKeyContext` is the promise "I have a table for cookie encryption keys".

Lines 55 to 68 describe `chart_calls`:

```csharp
builder.Entity<ChartCallEntity>(call =>
{
    call.ToTable("chart_calls");
    call.Property(c => c.Symbol).HasMaxLength(20);
    ...
    call.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
    call.HasIndex(c => new { c.UserId, c.At });
});
```

- `HasForeignKey(c => c.UserId)`: `user_id` must match a real `users.id`. The database refuses a call
  for a player who doesn't exist.
- `OnDelete(DeleteBehavior.Cascade)`: **ON DELETE CASCADE**. Delete a user and the database itself
  deletes all their calls. No saved game can outlive its account.
- `HasIndex(c => new { c.UserId, c.At })`: a **composite index** on (user_id, at). It's like a phone
  book sorted by surname, then first name: you can quickly find "all of this user's calls, already
  in time order". That's precisely what the streak query asks for, so PostgreSQL can skip sorting.

Lines 44 to 53 make display names unique regardless of case:

```csharp
user.HasIndex(u => u.NormalizedDisplayName).IsUnique();
```

[AppUser.cs](../../src/Tradeground.Api/Data/AppUser.cs#L26-L30) stores the name in upper case
(`Normalize` is `Trim().ToUpperInvariant()`), so "Ana" and "ANA" collide on the unique index.

### 4.2 Entities: the row shapes

[RecordEntities.cs](../../src/Tradeground.Api/Data/RecordEntities.cs#L8-L28) defines `ChartCallEntity`:
plain classes with properties, one per column. `bool? Correct` (line 25) is nullable, which becomes
a nullable `boolean` column.

Why separate `ChartCallEntity` (database row) from `ChartCallRecord` (what the game hands over)? The
comment at the top of the file says it: "either can change without the other". The game shouldn't
care how the database stores things.

### 4.3 snake_case naming

C# names are `PascalCase` (`MomentNow`); PostgreSQL's style is `snake_case` (`moment_now`).
[AccountSetup.cs](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L202-L209), lines 202 to 209:

```csharp
options
    .UseNpgsql(dataSource, npgsql => npgsql.EnableRetryOnFailure())
    .UseSnakeCaseNamingConvention();
```

- `UseNpgsql`: talk to PostgreSQL through the **Npgsql** driver.
- `EnableRetryOnFailure()`: if the network blips in the cloud, retry instead of failing the request.
- `UseSnakeCaseNamingConvention()` (from the `EFCore.NamingConventions` package): `MomentNow`
  becomes `moment_now`, so hand-written SQL needs no `"QuotedNames"`.

Identity names its tables `AspNetUsers` etc. by name, which the convention leaves alone, so
[AppDbContext.cs](../../src/Tradeground.Api/Data/AppDbContext.cs#L37-L46) renames them (`users`,
`roles`, ...) so every table reads the same way.

### 4.4 LINQ becomes SQL

Here's the "group by market and timeframe" query from
[DashboardEndpoint.cs](../../src/Tradeground.Api/Accounts/DashboardEndpoint.cs#L62-L87), lines 62 to 87:

```csharp
var calls = db.ChartCalls.Where(c => c.UserId == userId);

var groups = await calls
    .GroupBy(c => new { c.Symbol, c.Timeframe })
    .Select(g => new
    {
        g.Key.Symbol,
        g.Key.Timeframe,
        Calls = g.Count(),
        Right = g.Count(c => c.Correct == true),
        Wrong = g.Count(c => c.Correct == false),
    })
    .ToListAsync(cancellationToken);
```

Line by line:

- `db.ChartCalls.Where(...)` doesn't run anything yet. It builds an `IQueryable`: a *description* of
  a query. Think of it as writing a shopping list, not going to the shop.
- `.GroupBy(...)` and `.Select(...)` add to the description.
- `.ToListAsync()` is the moment EF Core translates the whole chain into **one SQL statement**,
  sends it, and turns the rows into C# objects.
- `g.Count(c => c.Correct == true)` becomes `count(*) FILTER (WHERE c.correct)`.

This is the most important EF Core idea: **`IQueryable` runs in the database; `IEnumerable` runs in
C# memory.** Everything before `ToListAsync` happens inside PostgreSQL, so only 20 small rows travel
over the network, not thousands of calls.

The remarks at the top of the file (lines 13 to 22) make a promise you can repeat in an interview:
"At most eleven small statements, the same number whether the player has made ten calls or ten
thousand: never one query per call or game." That avoids the classic **N+1 query problem**, where
code runs one query for a list and then one more query for each item.

### 4.5 Sharing one query between two endpoints

[LeaderboardEndpoints.cs](../../src/Tradeground.Api/Accounts/LeaderboardEndpoints.cs#L103-L115),
lines 103 to 115, builds the Up or Down board as an `IQueryable` and returns it *unsorted*:

```csharp
internal static IQueryable<UpOrDownBoardRow> UpOrDownBoard(AppDbContext db) =>
    db.ChartCalls
        .Where(c => c.Correct != null)
        .Join(db.Users, c => c.UserId, u => u.Id, (c, u) => new { Call = c, u.DisplayName })
        .GroupBy(x => new { x.Call.UserId, x.DisplayName })
        .Select(g => new UpOrDownBoardRow { ..., Right = g.Count(x => x.Call.Correct == true), Decided = g.Count() })
        .Where(x => x.Decided >= MinimumCalls);
```

- `.Join(...)` is the SQL `JOIN users u ON c.user_id = u.id`.
- The final `.Where(x => x.Decided >= MinimumCalls)` comes *after* the grouping, so EF Core puts it
  in a `HAVING` clause.

Two endpoints use it differently:

- The **leaderboard** (lines 50 to 60) sorts it and takes 20.
- The **dashboard** counts how many rows are *ahead* of you
  ([DashboardEndpoint.cs](../../src/Tradeground.Api/Accounts/DashboardEndpoint.cs#L237-L242), lines
  237 to 242). Your rank is "1 + number of players ahead". Counting is cheaper than sorting everyone.

A neat detail: accuracies are compared by **cross-multiplying** (`x.Right * myDecided > myRight *
x.Decided`) instead of dividing. a/b > c/d exactly when a·d > c·b (for positive b and d), so there's
no rounding: 3 of 4 and 15 of 20 really are a tie.

### 4.6 Saving a row

[EfGameRecords.cs](../../src/Tradeground.Api/Data/EfGameRecords.cs#L63-L81), lines 63 to 81:

```csharp
await using var db = await contexts.CreateDbContextAsync(cancellationToken);
db.Add(row);
await db.SaveChangesAsync(cancellationToken);
```

- `db.Add(row)`: "I want this to be a new row". Nothing is sent yet.
- `SaveChangesAsync()`: sends an `INSERT` (inside a transaction) and fills in the new `id`.
- The `catch` on line 72 swallows any failure (except cancellation) and logs a warning. Saving stats
  is **best effort**: a player would rather see their result than an error page because the database
  hiccupped.

Why a **factory** (`IDbContextFactory`)? A DbContext is not thread-safe and is meant to live for one
"unit of work". `EfGameRecords` is a **singleton** (one instance for the app's whole life), so it
creates a fresh, short-lived context per save. Endpoints, by contrast, get a context **per request**
from dependency injection. The comment at
[AccountSetup.cs](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L59-L61) (lines 59 to 61) says
`AddDbContextFactory` registers both.

### 4.7 Migrations: version control for the schema

A **migration** is a C# file that says how to change the database from one version to the next. You
create one with:

```bash
dotnet tool restore                                     # installs dotnet-ef from dotnet-tools.json
dotnet ef migrations add AddSomething --project src/Tradeground.Api
```

EF Core compares your C# model with the last snapshot
([AppDbContextModelSnapshot.cs](../../src/Tradeground.Api/Data/Migrations/AppDbContextModelSnapshot.cs))
and writes the difference. The repo has one so far:
[20261224200153_CreateAccounts.cs](../../src/Tradeground.Api/Data/Migrations/20261224200153_CreateAccounts.cs#L92-L115).
Lines 92 to 115 create `chart_calls`; lines 109 to 114 are the cascading foreign key; lines 231 to
234 the `(user_id, at)` index. `Up()` applies it, `Down()` (line 291) undoes it.

The tool needs a DbContext without starting the whole app, which is what
[DesignTimeDbContextFactory.cs](../../src/Tradeground.Api/Data/DesignTimeDbContextFactory.cs#L11-L15)
provides (with a placeholder connection string; nothing connects).

Migrations run when the app starts:
[AccountSetup.cs](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L182-L190), lines 182 to 190,
calls `db.Database.MigrateAsync()`. The comment explains why that's safe *here*: at most one copy of
the app runs (`maxReplicas: 1`). With several copies starting at once they could race; then you'd run
migrations as a separate deploy step (`dotnet ef migrations bundle`).

### 4.8 Identity: passwords and lockout

[AccountSetup.cs](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L67-L95), lines 67 to 95:

```csharp
options.Password.RequiredLength = AccountEndpoints.MinPasswordLength;   // 10
options.Password.RequireDigit = false;
options.Password.RequireUppercase = false;
options.Password.RequireNonAlphanumeric = false;
...
options.Lockout.MaxFailedAccessAttempts = 5;
options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
```

- **Length over complexity**, as NIST SP 800-63B recommends. "correct horse battery staple" beats
  "P@ssw0rd!".
- **Lockout**: 5 wrong passwords in a row pause the account for 15 minutes. Identity tracks this in
  the `access_failed_count` and `lockout_end` columns.

**Password hashing.** In
[AccountEndpoints.cs](../../src/Tradeground.Api/Accounts/AccountEndpoints.cs#L105-L110), lines 105 to
110, `users.CreateAsync(user, password)` hashes the password before saving. The password itself is
never stored. Identity's default hasher uses **PBKDF2** (in current .NET: HMAC-SHA512, a random
128-bit salt per password and 100,000 iterations). In plain English:

- **Hash**: a one-way scramble. You can check a guess against it, but can't un-scramble it.
- **Salt**: a random value mixed in per user, so two people with the same password get different
  hashes, and precomputed "rainbow tables" are useless.
- **Many iterations**: deliberately slow (milliseconds per check). Nothing for one sign-in, but it
  makes trying billions of guesses against a stolen database very expensive.

This is why there's a `MaxPasswordLength` of 128 (line 26): someone could otherwise send a
one-megabyte "password" to make the server burn time hashing.

### 4.9 Cookies vs tokens

After a successful sign-in, `signIn.SignInAsync(user, isPersistent: true)` (line 126) sets a
**cookie**. There are two common ways to remember "who is this?":

| | Cookie (this app) | Token in JavaScript (e.g. JWT in localStorage) |
|---|---|---|
| Where it lives | The browser's cookie jar | Somewhere your JS can read |
| Sent how | Automatically by the browser, to the same site | Your code adds an `Authorization: Bearer ...` header |
| Can an injected script steal it? | No, if `HttpOnly` | Yes, if it's readable by JS |
| Main risk | Cross-site request forgery (CSRF) | Theft through cross-site scripting (XSS) |
| Good fit | Browser app on the same origin as the API | Mobile apps, third-party API clients, many origins |

Tradeground's browser app and API share one origin (one container serves both), so a cookie is the
simple, safe choice. The comment at
[AccountSetup.cs](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L97-L100) says exactly that.
The cookie's flags (`__Host-`, `HttpOnly`, `Secure`, `SameSite=Strict`) are covered in
[lesson 11](11-security.md).

Where does `data_protection_keys` come in? The cookie is **encrypted and signed** with keys ASP.NET
Core generates. By default those keys live in the container's files, which vanish whenever the app
scales to zero, and everyone would be signed out. Line 132 keeps them in the database instead:

```csharp
services.AddDataProtection().SetApplicationName("Tradeground").PersistKeysToDbContext<AppDbContext>();
```

### 4.10 Signing in to Azure PostgreSQL with no password

Normally a connection string contains a password. In Azure, Tradeground's has none. Look at the
connection string in [infra/main.bicep](../../infra/main.bicep#L78-L90), lines 78 to 90:

```
Host=...;Database=tradeground;Username=tradeground-app;Ssl Mode=Require
```

No `Password=`. Instead, [AccountSetup.cs](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L220-L238),
lines 220 to 238:

```csharp
var credential = new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(clientId));
builder.UsePeriodicPasswordProvider(
    async (_, cancellationToken) =>
        (await credential.GetTokenAsync(new TokenRequestContext([PostgresTokenScope]), cancellationToken)).Token,
    successRefreshInterval: TimeSpan.FromMinutes(5),
    failureRefreshInterval: TimeSpan.FromSeconds(10));
```

Plain English:

1. In Azure, the container app runs *as* a **managed identity**: an identity Azure creates and
   manages for a resource, like a staff badge issued to a machine.
2. The app asks Azure "give me a token for PostgreSQL" (`PostgresTokenScope`, line 36). This only
   works from inside Azure.
3. Npgsql uses that short-lived token *as the password*.
4. Tokens expire, so a fresh one is fetched every 5 minutes for new connections (every 10 seconds if
   it failed).

On the database side, [infra/database.bicep](../../infra/database.bicep#L40-L44) switches password
sign-in **off** (`passwordAuth: 'Disabled'`) and makes the app's identity the administrator. There is
no database password anywhere: nothing to leak, rotate or expire.

AWS equivalent: **RDS IAM database authentication**. An ECS task's IAM role calls
`generate-db-auth-token` and uses the 15-minute token as the PostgreSQL password. Same idea.

### 4.11 Why accounts are optional: `IGameRecords`

This is the design decision interviewers love. Open
[GameRecords.cs](../../src/Tradeground.Api/Records/GameRecords.cs#L12-L17), lines 12 to 17:

```csharp
public interface IGameRecords
{
    Task RecordChartCallAsync(string userId, ChartCallRecord call, CancellationToken cancellationToken = default);
    Task RecordHistoryResultAsync(string userId, HistoryResultRecord result, CancellationToken cancellationToken = default);
}
```

and lines 42 to 49:

```csharp
public sealed class NoGameRecords : IGameRecords
{
    public Task RecordChartCallAsync(...) => Task.CompletedTask;
    public Task RecordHistoryResultAsync(...) => Task.CompletedTask;
}
```

The games only know about the **interface**. Which implementation they get is decided at startup:

- [Program.cs](../../src/Tradeground.Api/Program.cs#L32-L39), line 32, registers `NoGameRecords`
  (does nothing). Line 39 calls `builder.AddAccounts()`.
- [AccountSetup.cs](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L42-L64), lines 42 to 48: if
  there's no `ConnectionStrings:Tradeground`, register `AccountsFeature(false)` and stop. Otherwise
  line 64 **replaces** `NoGameRecords` with `EfGameRecords`.

The caller in [ChartEndpoints.cs](../../src/Tradeground.Api/Charts/ChartEndpoints.cs#L115-L118)
(lines 115 to 118) saves a call only if the request has a signed-in user id, and it doesn't care
which implementation is behind the interface.

Analogy: a game console with a memory-card slot. Insert a card (a database) and progress is saved.
No card? Every game still plays. The games talk to "the slot", never to a specific card brand.

This is the **Dependency Inversion Principle** (the "D" in SOLID) and the **Null Object pattern**
(`NoGameRecords` is a do-nothing object, so nobody has to write `if (records != null)`). It's also
why the integration tests can swap in a `RecordingGameRecords` that just remembers what was saved
(lesson 10).

When accounts are off, [AccountEndpoints.cs](../../src/Tradeground.Api/Accounts/AccountEndpoints.cs#L44-L51)
(lines 44 to 51) still answers `/api/account/status` with `enabled: false` and every other account
address with a clear "Accounts are off" message, so the web app can explain itself instead of
showing a broken page.

---

## Your turn

### Exercise 1: Run the database and look inside

1. Start PostgreSQL in Docker and the app with accounts on (from the README):

   ```bash
   docker run -d --name tg-pg -e POSTGRES_USER=tradeground -e POSTGRES_PASSWORD=local_dev_only \
     -e POSTGRES_DB=tradeground -p 55432:5432 postgres:17-alpine
   ConnectionStrings__Tradeground="Host=localhost;Port=55432;Database=tradeground;Username=tradeground;Password=local_dev_only" \
     dotnet run --project src/Tradeground.Api
   ```

   (On PowerShell, set the variable first with `$env:ConnectionStrings__Tradeground = "..."`.)
2. Open http://localhost:5080, create an account and make five Up or Down calls.
3. Open a SQL prompt inside the container: `docker exec -it tg-pg psql -U tradeground`.
4. Try: `\dt` (list tables), `\d chart_calls` (describe a table: find the foreign key and the index),
   then `SELECT timeframe, call, correct, at FROM chart_calls ORDER BY at;`

<details><summary>Hints</summary>

- `\d chart_calls` lists `ix_chart_calls_user_id_at` under "Indexes" and
  `fk_chart_calls_users_user_id ... ON DELETE CASCADE` under "Foreign-key constraints".
- Type `\q` to leave psql.
- Look at `SELECT email, password_hash FROM users;`. The hash starts with `AQAAAA...`: that's Identity's
  versioned PBKDF2 format, not your password.

</details>

### Exercise 2: Write the dashboard query by hand

In psql, write the SQL that returns, for your player, **one row per timeframe** with total calls,
right calls and wrong calls. Then compare it with the comment in
[DashboardEndpoint.cs](../../src/Tradeground.Api/Accounts/DashboardEndpoint.cs#L74-L76).

<details><summary>Hint and answer</summary>

Find your id first: `SELECT id, display_name FROM users;`

```sql
SELECT timeframe,
       count(*)                               AS calls,
       count(*) FILTER (WHERE correct)        AS right_calls,
       count(*) FILTER (WHERE NOT correct)    AS wrong_calls
FROM chart_calls
WHERE user_id = 'paste-your-id'
GROUP BY timeframe
ORDER BY timeframe;
```

Bonus: put `EXPLAIN` in front. With only a few rows PostgreSQL may choose a sequential scan anyway:
reading 5 rows is cheaper than using an index. Indexes pay off with thousands of rows.

</details>

### Exercise 3: See the SQL EF Core writes

Run the app with EF Core's command logging switched on, by passing a configuration value on the
command line:

```bash
dotnet run --project src/Tradeground.Api -- --Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command=Information
```

Open your dashboard at http://localhost:5080/me and read the console. Count the SQL statements.
Is it "at most eleven", as the comment promises? Can you spot `FILTER (WHERE ...)` and `HAVING`?

<details><summary>Hints</summary>

- `WebApplication.CreateBuilder(args)` reads command-line arguments as configuration, so
  `--Logging:LogLevel:...=Information` works without editing any file.
- The leaderboard rank statements only run once you have enough calls (20 decided) or a finished
  Trade Through History game, so a new account sees fewer statements.

</details>

---

## Check yourself

1. What's the difference between a primary key and a foreign key?
2. A player deletes their account. What happens to their rows in `chart_calls`, and which line of
   code makes that happen?
3. In `count(*) FILTER (WHERE c.correct)`, are flat calls counted? Why?
4. When does an EF Core query actually run?
5. Why does `EfGameRecords` use `IDbContextFactory` instead of getting a `DbContext` injected?

<details><summary>Answers</summary>

1. A primary key uniquely identifies a row in its own table (`users.id`). A foreign key is a column
   that points at another table's primary key (`chart_calls.user_id` → `users.id`), and the database
   refuses values that don't match.
2. They are deleted by the database itself, because the foreign key is `ON DELETE CASCADE`:
   `.OnDelete(DeleteBehavior.Cascade)` in `AppDbContext.OnModelCreating`.
3. No. Flat calls have `correct = null`, and `WHERE null` is "unknown", not true, so they're skipped.
   They are still counted by plain `count(*)`.
4. When you "materialise" it: `ToListAsync`, `SingleOrDefaultAsync`, `CountAsync`, `foreach` and so
   on. Before that it's an `IQueryable`, just a description.
5. `EfGameRecords` is a singleton that lives for the whole app, but a DbContext isn't thread-safe and
   should live for one unit of work. The factory creates a fresh short-lived context per save.

</details>

---

## Interview questions

**Q1. "Why did you use a relational database rather than something like MongoDB?"**

> The data is naturally relational: users, and the calls and games that belong to them. I wanted
> foreign keys with cascade deletes, so deleting an account provably removes every saved game, and a
> unique index so two people can't claim the same display name even if they sign up at the same
> instant. The dashboard is all aggregation (GROUP BY, COUNT with FILTER, JOIN for the leaderboard),
> which SQL does really well inside the database. And Identity's EF Core store works with PostgreSQL
> out of the box.

**Q2. "How do you make sure the dashboard stays fast as a player's history grows?"**

> Two things. First, the database does the counting: each LINQ query becomes one SQL statement, so it's
> a fixed handful of statements per dashboard, never one query per call (no N+1). Second, every query
> filters by user_id first, and there are composite indexes on (user_id, at) and (user_id, finished_at),
> so PostgreSQL reads only that player's rows, already in time order. For ranks, I count the players
> ahead of you rather than sorting the whole leaderboard.

**Q3. "How are passwords stored?"**

> They're never stored. ASP.NET Core Identity hashes them with PBKDF2: a random salt per password and
> many iterations, so it's deliberately slow to brute-force. I chose a 10-character minimum without
> composition rules, following NIST, cap passwords at 128 characters so nobody can make the server hash
> a megabyte, and lock an account for 15 minutes after five wrong tries.

**Q4. "Your app connects to PostgreSQL in Azure. Where's the password?"**

> There isn't one. The container app runs as a user-assigned managed identity. At runtime it asks
> Microsoft Entra ID for a short-lived token for the database and passes it to Npgsql as the password,
> refreshing every few minutes. Password sign-in is disabled on the server, and only the app's identity
> is an administrator. It's the same idea as RDS IAM authentication on AWS.

**Q5. "Why are accounts optional, and how did you build that?"**

> Guests should be able to play everything with no sign-up, and the app should run with no database
> for local development and tests. The games depend on an `IGameRecords` interface, not on EF Core. At
> startup, if there's no connection string, a `NoGameRecords` null object is registered that does
> nothing; with one, `EfGameRecords` replaces it and Identity is switched on. Saving is also best effort,
> so a database outage never breaks a game.

---

## Words to know

| Word | Meaning |
|---|---|
| **Relational database** | Data in tables of typed columns, linked by keys, queried with SQL. PostgreSQL here. |
| **Primary key (PK)** | The column that uniquely identifies each row (`id`). |
| **Foreign key (FK)** | A column that must match another table's primary key (`user_id`). |
| **ON DELETE CASCADE** | Deleting the parent row deletes the child rows automatically. |
| **Index / composite index** | A sorted lookup structure for fast searches; composite = on several columns, e.g. (user_id, at). |
| **Unique index** | An index that also forbids duplicate values. |
| **SELECT / WHERE / ORDER BY / LIMIT** | Choose columns / filter rows / sort / take the first N. |
| **GROUP BY / HAVING** | Squash rows into groups / filter groups after counting. |
| **COUNT(\*) FILTER (WHERE ...)** | PostgreSQL: count only rows matching a condition. |
| **JOIN** | Combine rows of two tables using a key. |
| **ORM** | Object-Relational Mapper: maps classes to tables. EF Core here (like Mongoose for MongoDB). |
| **DbContext / DbSet** | EF Core's session with the database / one queryable table. |
| **IQueryable vs IEnumerable** | A query still to be run by the database vs items already in memory. |
| **N+1 problem** | One query for a list, then one per item: slow. Avoided here. |
| **Migration** | A versioned C# file that changes the schema; `Up` applies, `Down` undoes. |
| **snake_case** | `moment_now` style names; PostgreSQL's convention. |
| **ASP.NET Core Identity** | Microsoft's library for users, password hashing, lockout and sign-in. |
| **PBKDF2, salt, iterations** | Slow, salted, one-way password hashing. |
| **Lockout** | Pausing an account after too many wrong passwords. |
| **Data Protection keys** | The keys that encrypt the sign-in cookie; stored in the database here. |
| **Managed identity** | An Azure-managed identity for a resource; gets tokens without stored secrets. AWS: IAM role. |
| **Null Object pattern** | A do-nothing implementation (`NoGameRecords`) instead of null checks. |
| **Dependency inversion** | Depend on an interface (`IGameRecords`), not a concrete class. |
