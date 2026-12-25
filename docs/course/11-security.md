# Lesson 11: Security, from the browser to the cloud

> About 30 minutes. You need: the repo open; Docker and `curl` for exercise 2.
> Previous: [10 Testing](10-testing.md) · [Course index](README.md) · Next: [12 Git, CI, Docker and Azure](12-git-ci-docker-azure.md)

## In one sentence

Tradeground is defended in layers: secrets are random, travel in headers and are compared in
constant time; the browser never receives answers; a strict CSP and hardened cookies protect players;
sign-in resists guessing and never reveals which emails exist; and in the cloud nothing holds a
password at all.

---

## Part 1: Threat modelling in plain English

**Threat modelling** is asking, before an attacker does: *what's worth stealing or breaking, who
might try, how, and what stops them?*

Analogy: securing a house. You list what's valuable (laptop, passport), who might come (a burglar, a
nosy neighbour), how they'd get in (door, window, a copied key), and then pick locks, alarms and a safe.
You don't put a bank vault door on the garden shed.

### What's worth protecting in Tradeground

| Asset | Why it matters |
|---|---|
| **Fair play**: future candles, hidden dice, the market's identity | If a player can read them, the game is pointless |
| **Seat and host keys** | Whoever holds one *is* that player or host |
| **Accounts**: passwords, emails | Reused passwords; emails are personal data |
| **The cloud**: the deploy pipeline, the database | Whoever controls these controls the site |
| **Availability and cost** | A flood of requests shouldn't crash it or run up a bill |

### Who might attack, and how

| Attacker | Likely attack | Main defences (this lesson) |
|---|---|---|
| A curious or cheating player | Read answers from the download or API; guess another player's key | Server keeps the future; the browser never references the game code; 128-bit keys |
| A password guesser | Try many passwords on one account, or one password on many accounts | Lockout, per-IP rate limit, slow hashing |
| An email harvester | Find out which emails have accounts | Same message for every failure, decoy hash |
| A malicious website | Make your browser act as you (CSRF) | `SameSite=Strict` cookie, JSON APIs, no CORS |
| Injected script (XSS) | Steal your session, run code in the page | Razor escapes output, CSP blocks inline scripts, `HttpOnly` cookie |
| Someone who steals a secret | Use a leaked cloud password | There are no long-lived cloud or database passwords |
| A poisoned dependency | A known-vulnerable package | NuGet audit fails the build |
| Someone who breaks into the container | Use the shell and tools inside | Chiseled image: no shell, non-root |

A useful mental checklist interviewers know is **STRIDE**: Spoofing (pretending to be someone),
Tampering, Repudiation (denying you did it), Information disclosure, Denial of service, Elevation of
privilege. You don't need to recite it, but mapping a few defences to it shows structure.

---

## Part 2: Walk the real code

### 2.1 Guest keys: random, in headers, compared in constant time

Guests don't have accounts. When you join a room you get a **seat key**; the host gets a **host key**.
Whoever presents the key *is* that seat. That makes it a **bearer token**: like a cloakroom ticket,
whoever bears it gets the coat.

[RoomRegistry.cs](../../src/Tradeground.Api/Rooms/RoomRegistry.cs#L36-L47), lines 36 to 47:

```csharp
public static class Secrets
{
    /// <summary>128 random bits as hex: unguessable, so it can act as a bearer key.</summary>
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>Constant-time comparison, so response timing can't leak how much of a key matched.</summary>
    public static bool Matches(string? provided, string expected) =>
        provided is not null &&
        CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(provided),
            System.Text.Encoding.UTF8.GetBytes(expected));
}
```

**Why `RandomNumberGenerator`, not `Random`?** `Random` is predictable: see enough outputs and you can
work out the next ones. `RandomNumberGenerator` is cryptographically secure. 16 bytes = 128 bits =
about 3.4 × 10^38 possibilities. Guessing one is not a thing.

**Why constant-time comparison?** A normal string comparison stops at the first wrong character. So
a key that's right for the first 10 characters takes a tiny bit longer to reject than one wrong at
character 1. With enough tries and careful timing, an attacker could find the key one character at a
time. That's a **timing attack**. Analogy: a safe that clicks when each dial number is right.
`FixedTimeEquals` always compares every byte, so the time says nothing.

It's used wherever a request's key is compared with one known value: the host's actions in Market
Maker ([RoomEndpoints.cs](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L246), line 246,
and line 269) and starting a friends game in Trade Through History
([HistoryEndpoints.cs](../../src/Tradeground.Api/History/HistoryEndpoints.cs#L201), line 201).
Player keys work differently: they are looked up in the room's dictionary of players, so there's no
single expected value to compare against, and the 128 bits of randomness are the protection.

**Why headers, not the URL?** Keys travel as `X-Trader-Key`, `X-Host-Key`, `X-Chart-Key`,
`X-History-Key` and `X-History-Host-Key` (names in
[Protocol.cs](../../src/Tradeground.Contracts/Protocol.cs)). A URL like `/rooms/ABC/me?key=...` ends
up in browser history, server logs, and the `Referer` header sent to other sites. Headers don't. For
belt and braces, every response also carries `Referrer-Policy: no-referrer`
([Program.cs](../../src/Tradeground.Api/Program.cs#L71), line 71).

### 2.2 The browser never receives the answers

The most important "security" property for a game is fairness. The rule: **the server decides what
each player may see, and sends nothing more.**

- **Up or Down.** [ChartEndpoints.cs](../../src/Tradeground.Api/Charts/ChartEndpoints.cs#L140-L151):
  the view contains `round.Visible(timeframe)`, only the history candles until you've called. Candles
  carry no timestamps and prices are an index where "now" is 100, so neither dates nor price levels give
  the market away. The reveal (market name, dates, real prices) is only included once
  `round.Result` exists.
- **Ticker tape.** The home page's highlights could have leaked a future candle; `ChartHighlights` only
  takes candles from before each month's earliest "now", and
  [WebHostingTests.cs](../../tests/Tradeground.Api.Tests/WebHostingTests.cs#L68-L85) checks no
  highlight overlaps any chart's future.
- **Trade Through History.** The room view has played candles only; the API test
  `Nothing_identifies_the_market_until_the_game_is_over` checks it.
- **The download itself.** The browser app never references `Tradeground.Game`, which holds the data,
  and a test enforces it (lesson 09).

Golden rule for any client/server app: **never trust the client, and never send it a secret you
don't want it to have.** Hiding something with CSS or "not displaying it" isn't hiding it.

### 2.3 Content Security Policy and other headers

[Program.cs](../../src/Tradeground.Api/Program.cs#L64-L73), lines 64 to 73:

```csharp
headers.ContentSecurityPolicy =
    "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; img-src 'self' data:; " +
    "base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
headers.XContentTypeOptions = "nosniff";
headers["Referrer-Policy"] = "no-referrer";
```

| Directive | What it stops |
|---|---|
| `default-src 'self'` | Loading anything (styles, fonts, connections) from other sites; no inline styles |
| `script-src 'self' 'wasm-unsafe-eval'` | Inline and third-party scripts. The one extra allows compiling the .NET WebAssembly runtime |
| `img-src 'self' data:` | Images from elsewhere (`data:` is for the small inline favicon) |
| `base-uri 'self'` | An injected `<base>` tag redirecting every relative link |
| `form-action 'self'` | An injected form posting your data to another site |
| `frame-ancestors 'none'` | Other sites putting Tradeground in an invisible iframe and tricking clicks (**clickjacking**) |
| `X-Content-Type-Options: nosniff` | The browser guessing a file's type, e.g. running an "image" as script |

**XSS** (cross-site scripting) is when an attacker gets their script to run in your page, usually by
sneaking HTML into something displayed, like a display name `<script>...`. Two layers stop it here:

1. **Razor escapes output.** `@user.DisplayName` prints `<script>` as text, not a tag.
2. **The CSP refuses inline scripts.** Even if HTML got through, the browser won't run it.

Plus a third, belt and braces: display names are restricted to letters, digits and `. _ -` by
[DisplayNameValidator.cs](../../src/Tradeground.Api/Accounts/DisplayNameValidator.cs#L22-L26), which
also stops look-alike letters from other alphabets (impersonation).

### 2.4 The sign-in cookie, flag by flag

[AccountSetup.cs](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L100-L115), lines 100 to 115:

```csharp
options.Cookie.Name = "__Host-tradeground";
options.Cookie.HttpOnly = true;
options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
options.Cookie.SameSite = SameSiteMode.Strict;
options.ExpireTimeSpan = TimeSpan.FromDays(14);
options.SlidingExpiration = true;
```

| Flag | Plain English | Stops |
|---|---|---|
| `HttpOnly` | JavaScript can't read this cookie | An injected script stealing your session |
| `Secure` | Only sent over HTTPS | Someone on café Wi-Fi reading it |
| `SameSite=Strict` | Never sent on a request started by another site | Cross-site request forgery |
| `__Host-` name prefix | The *browser* insists on Secure, `Path=/` and no `Domain` | A sibling subdomain setting or overwriting the cookie |
| 14 days, sliding | Expires unless you keep visiting | Forgotten sessions living forever |

The cookie's contents are encrypted and signed with the Data Protection keys (lesson 08), so it can't
be read or forged. A test checks the real `Set-Cookie` header
([AccountApiTests.cs](../../tests/Tradeground.Api.Tests/Accounts/AccountApiTests.cs#L112-L127)).

Also note lines 118 to 127: an API should answer **401/403**, not redirect to a login page that doesn't
exist.

### 2.5 CSRF, and why this app is protected

**Cross-site request forgery**: you're signed in to Tradeground. You visit `evil.example`, which has a
hidden form that posts to Tradeground. Your browser helpfully attaches your Tradeground cookie, so the
request runs *as you*.

Analogy: someone slips a pre-filled, pre-signed form into your stack of papers at the bank counter.

Defences here, in layers:

1. **`SameSite=Strict`**: the browser doesn't attach the cookie to a request that another site
   started. This is the main defence, and the comment at
   [AccountSetup.cs](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L109-L111) says so.
2. **JSON APIs**: endpoints read JSON bodies. A plain HTML form can't send `application/json`; a script
   on another site would need a CORS preflight to do it.
3. **No CORS policy**: the app never calls `AddCors`, so the browser refuses such cross-origin
   requests, and other sites' scripts can't read responses.
4. **Destructive actions re-check the password**: deleting an account needs it
   ([AccountEndpoints.cs](../../src/Tradeground.Api/Accounts/AccountEndpoints.cs#L199-L208)).

Why no anti-forgery tokens? They're the classic defence for cookie-based form posts. With a
same-origin JSON API and `SameSite=Strict` they'd add complexity for little gain here. Saying *why*
you didn't use something is a strong interview answer.

### 2.6 Stopping password guessing: lockout and rate limiting

Two attacks, two defences:

- **Many passwords against one account** → **lockout**: 5 wrong in a row pauses that account for 15
  minutes ([AccountSetup.cs](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L79-L83)).
- **One password against many accounts** (credential stuffing) → **rate limiting per IP**: by default
  10 sign-ups, sign-ins or deletions per minute per address
  ([lines 137 to 153](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L137-L153)), answering
  `429 Too Many Requests` with `Retry-After: 60`.

```csharp
options.AddPolicy(PasswordAttemptsPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
    http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
    _ => new FixedWindowRateLimiterOptions { PermitLimit = attemptsPerMinute, Window = TimeSpan.FromMinutes(1) }));
```

A **fixed window** limiter: a bucket per IP that refills every minute.

**The proxy gotcha.** In Azure every request arrives through Container Apps' proxy, so
`RemoteIpAddress` would be the *proxy's* address and every player would share one limit.
[Lines 155 to 166](../../src/Tradeground.Api/Accounts/AccountSetup.cs#L155-L166) read the real address
from `X-Forwarded-For`, but only the **last** entry (`ForwardLimit = 1`), the one Azure's proxy added.
Anything earlier in that header came from the client and could be made up.

AWS equivalent: an ALB adds `X-Forwarded-For` too; AWS WAF offers managed rate-based rules.

### 2.7 Not revealing which emails have accounts

**User enumeration**: an attacker learns which emails are registered, then targets them (phishing, or
password guessing). Tradeground closes three leaks in
[AccountEndpoints.cs](../../src/Tradeground.Api/Accounts/AccountEndpoints.cs#L130-L163):

**Leak 1: the message.** Unknown email, wrong password and locked account all get the same text
(`SignInFailed`, lines 32 to 33).

**Leak 2: the timing.** Checking a real password runs PBKDF2, which is deliberately slow. If an unknown
email returned instantly, the *speed* would reveal it. So for an unknown email the code still checks the
password against a throwaway **decoy hash** (line 40 and lines 143 to 148):

```csharp
private static readonly string DecoyHash = new PasswordHasher<AppUser>().HashPassword(new AppUser(), Guid.NewGuid().ToString());
...
if (user is null)
{
    hasher.VerifyHashedPassword(new AppUser(), DecoyHash, password);
    return Results.Problem(title: "Sign-in failed", detail: SignInFailed, statusCode: StatusCodes.Status401Unauthorized);
}
```

**Leak 3: the lockout timing.** Found in a review: a locked account is refused *before* its password is
hashed, so it answered fast and gave away that the email exists. The fix (lines 153 to 158) does the
same decoy work there too. The commit "Fix three issues found in review" records it.

A test checks the messages are identical
([AccountApiTests.cs](../../tests/Tradeground.Api.Tests/Accounts/AccountApiTests.cs#L52-L73)).

**An honest gap:** there's no email sending yet, so sign-up says "An account with that email already
exists". The README admits this; the rate limit slows harvesting. The proper fix is email confirmation:
always say "check your inbox", and send "you already have an account" to the existing owner.

### 2.8 Validate everything that comes in

Every value from a request is untrusted. Examples:

- Register: email length 1 to 254, password at most 128 (so nobody makes the server hash a megabyte),
  then Identity's rules ([AccountEndpoints.cs](../../src/Tradeground.Api/Accounts/AccountEndpoints.cs#L80-L94)).
- Up or Down: the timeframe must be a known one, and `Enum.IsDefined(request.Direction)` rejects
  made-up numbers ([ChartEndpoints.cs](../../src/Tradeground.Api/Charts/ChartEndpoints.cs#L85-L96)).
- Leaderboard: a scenario filter longer than 64 characters is rejected
  ([LeaderboardEndpoints.cs](../../src/Tradeground.Api/Accounts/LeaderboardEndpoints.cs#L29-L34)).
- Orders: the engine and pre-trade risk checks reject bad quantities and prices before they reach the
  book (covered in the earlier engine and game lessons).

**Resource limits** are validation too, against denial of service: at most 10,000 Up or Down runs with
idle ones swept after 2 hours ([ChartRunStore.cs](../../src/Tradeground.Api/Charts/ChartRunStore.cs#L17-L37)),
100 players per room, and each room's mailbox is bounded at 1,000 items, answering `503` with
`Retry-After` when full instead of growing memory forever ([Program.cs](../../src/Tradeground.Api/Program.cs#L46-L58)).

Errors go through `UseExceptionHandler` and ProblemDetails, so a crash returns a plain error, not a
stack trace.

### 2.9 Least privilege in Azure

**Least privilege**: every person and program gets the minimum access it needs, nothing more. Like a
hotel key card that opens your room and the gym, not every room.

- **The deploy identity** can change only one resource group, and can't hand out access
  ([github-access.bicep](../../infra/github-access.bicep#L36-L47), lines 36 to 47): the built-in
  **Contributor** role, scoped to the resource group. Creating that identity and its role assignment
  needs Owner rights, so a person runs that file once by hand; the pipeline never has those rights.
- **The app's identity** is the only identity the database trusts
  ([database.bicep](../../infra/database.bicep#L77-L89)).
- **GitHub Actions permissions** start at `contents: read` for every job
  ([ci.yml](../../.github/workflows/ci.yml#L8-L9)). Only the Docker job gets `packages: write` (to push
  the image), and only the deploy job gets `id-token: write` (to ask for an OIDC token).
- **The `production` environment** in GitHub only lets `main` deploy, and the Azure credential only
  trusts tokens for that environment.

AWS equivalent: IAM policies scoped to specific resources, permission boundaries, and not giving CI
`iam:*`.

### 2.10 OIDC: deploying from GitHub with no stored secret

The old way: create a cloud password (a "service principal secret" in Azure, access keys in AWS),
paste it into GitHub Secrets, and hope it never leaks. It never expires on its own, and anyone who
gets it can act as your pipeline.

**OpenID Connect (OIDC)** replaces it with a short-lived, signed ID card:

```mermaid
sequenceDiagram
    participant Job as GitHub Actions deploy job
    participant GH as GitHub's token service
    participant Entra as Microsoft Entra ID
    participant Azure as Azure Resource Manager
    Job->>GH: I need an ID token (allowed by id-token: write)
    GH-->>Job: Signed JWT: iss=token.actions.githubusercontent.com,<br/>sub=repo:OWNER@ownerId/tradeground@repoId:environment:production
    Job->>Entra: Swap this token for an Azure token (client id, tenant id)
    Entra->>Entra: Check signature, issuer, audience, and that sub matches the federated credential
    Entra-->>Job: Azure access token, valid for minutes
    Job->>Azure: az deployment group create ...
```

The trust is defined in [github-access.bicep](../../infra/github-access.bicep#L26-L34), lines 26 to 34:

```bicep
properties: {
  issuer: 'https://token.actions.githubusercontent.com'
  subject: 'repo:${repository}:environment:${environmentName}'
  audiences: ['api://AzureADTokenExchange']
}
```

Entra only accepts a token if the **issuer** is GitHub, the **audience** is the Azure token exchange,
and the **subject** names exactly this repository *and* the `production` environment.

**The ID-based subject** (lines 13 to 16). GitHub's token names the repository with the owner's and
the repository's **permanent numeric IDs** as well as their names: `OWNER@<owner id>/tradeground@<repo id>`.
The credential uses that form. Bonus: if the repository were deleted and someone else created one
with the same name, its IDs would differ, so it could never match. (How the mismatch broke the first
deploy is a story in [lesson 12](12-git-ci-docker-azure.md).)

What GitHub stores: only the client id, tenant id and subscription id, as plain Actions *variables*
(`vars.AZURE_CLIENT_ID` in [ci.yml](../../.github/workflows/ci.yml#L133-L138)). They're identifiers,
not secrets; the comment at the end of `github-access.bicep` says so.

AWS equivalent: an **IAM OIDC identity provider** for `token.actions.githubusercontent.com` and an IAM
**role** whose trust policy has a condition on `token.actions.githubusercontent.com:sub`; the workflow
uses `aws-actions/configure-aws-credentials` with `role-to-assume`. Same idea, different names.

### 2.11 Managed identity to the database

Covered in lesson 08: the app asks Azure for a token and uses it as the PostgreSQL password, refreshed
every 5 minutes; password sign-in is off on the server. The whole chain has **no long-lived secret**:

```
GitHub --(OIDC token)--> Azure deploy --> Container App runs as a managed identity --(Entra token)--> PostgreSQL
```

The one password in the repo, `local_dev_only` in `docker-compose.yml` and the README, is for a
database on your own machine, and its name says so.

The database firewall allows connections from inside Azure (the special `0.0.0.0` rule), which
includes other people's Azure resources. The comment in
[database.bicep](../../infra/database.bicep#L51-L56) explains the trade-off: reaching the server isn't
enough without an Entra token for a trusted identity, and a private network would cost money.

### 2.12 Dependency vulnerabilities: the NuGet audit

Most code in any app is other people's packages, and packages get security advisories.

The .NET SDK's **NuGet audit** checks every package (including **transitive** ones, the packages your
packages pull in) against a database of known vulnerabilities during restore and reports a warning.
This repo sets `TreatWarningsAsErrors` for every project
([Directory.Build.props](../../Directory.Build.props#L8-L9)), so a vulnerable package **fails the build**.

That really happened. The commit "Update ASP.NET Core packages to 10.0.16 for a security fix" says
version 10.0.15 pulled in `Microsoft.Extensions.Validation` 10.0.15, which had a high-severity advisory
(GHSA-rqwp-67g9-2w53), and the audit failed the build. Because versions are managed centrally in
[Directory.Packages.props](../../Directory.Packages.props), the fix was a four-line change in one file.

Check yourself any time:

```bash
dotnet list package --vulnerable --include-transitive
```

AWS equivalent: Amazon Inspector scans ECR images; on GitHub, Dependabot alerts do similar.

### 2.13 Chiseled, non-root containers

[Dockerfile](../../src/Tradeground.Api/Dockerfile#L25-L38), lines 25 to 38:

```dockerfile
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-composite AS runtime
...
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
```

- **Chiseled** = Ubuntu stripped to only what .NET needs: **no shell, no package manager**. If an
  attacker found a way to run commands, there's no `sh`, no `curl`, no `apt` to work with. A smaller
  **attack surface**.
- **`USER $APP_UID`**: the app runs as a non-root user, so even inside the container it can't change
  system files.
- **Port 8080**, not 80: ports below 1024 traditionally need root.
- The image is public on GitHub's registry (so Azure can pull it without a password), which is fine
  because it contains **no secrets**: configuration arrives as environment variables at runtime.

---

## Your turn

### Exercise 1: Pin down the other security headers

[WebHostingTests.cs](../../tests/Tradeground.Api.Tests/WebHostingTests.cs) checks the CSP, but not
the other headers. Add a test `Every_response_forbids_framing_sniffing_and_referrers` that fetches `/`
and checks:

- the CSP contains `frame-ancestors 'none'`,
- `X-Content-Type-Options` is `nosniff`,
- `Referrer-Policy` is `no-referrer`.

Then try an API address too (`/api/modes`): are the headers there as well? Why does that matter?

<details><summary>Hints</summary>

- `response.Headers.GetValues("X-Content-Type-Options").ShouldHaveSingleItem().ShouldBe("nosniff");`
- The headers middleware in `Program.cs` runs for every request before the endpoints, so API responses
  get them too. That matters because a JSON response could otherwise be framed or content-sniffed.
- Run it: `dotnet test tests/Tradeground.Api.Tests --filter "FullyQualifiedName~WebHostingTests"`.

</details>

### Exercise 2: Measure the decoy hash yourself

1. Start PostgreSQL and the app with accounts on (lesson 08, exercise 1), and create an account with
   the email `me@example.com`.
2. Time a wrong password for a real account, and any password for an email that doesn't exist:

   ```bash
   for i in 1 2 3; do
     curl -s -o /dev/null -w "real account:    %{time_total}s\n" -H "Content-Type: application/json" \
       -d '{"email":"me@example.com","password":"wrong password here"}' http://localhost:5080/api/account/login
     curl -s -o /dev/null -w "unknown account: %{time_total}s\n" -H "Content-Type: application/json" \
       -d '{"email":"nobody@example.com","password":"wrong password here"}' http://localhost:5080/api/account/login
   done
   ```

3. Are the times similar? Now comment out the `hasher.VerifyHashedPassword(...)` line in the
   `user is null` branch of `Login`, restart, and measure again. Then put it back.

<details><summary>What to expect</summary>

With the decoy, both take roughly the same time (PBKDF2 costs some milliseconds). Without it, the
unknown email answers noticeably faster: that difference is the leak. Note you'll hit the rate limit
(10 attempts a minute) quickly; wait a minute or reduce the loop. And after 5 wrong tries the real
account is locked for 15 minutes, which (since the review fix) costs the same decoy work too.

</details>

### Exercise 3: Threat-model one feature

Pick the **Market Maker host key**. Fill in this table in your notes:

| Question | Your answer |
|---|---|
| What can the host key do? | |
| How does a player normally get the room code? How does the host get the key? | |
| Where is the host key kept in the browser, and why there? | |
| What if a player guessed or stole it? | |
| Which lines of code defend it? | |
| What would you add next? | |

<details><summary>Hints</summary>

- Endpoints that check it: `RevealClue` and `Settle` in `RoomEndpoints.cs`.
- Storage: `Seats.SaveHost` in [BrowserStorage.cs](../../src/Tradeground.Web/Services/BrowserStorage.cs#L35-L54)
  puts host keys in localStorage "so closing the host's tab by accident doesn't lose control of the
  room"; player keys go in sessionStorage, one per tab.
- Trade-off: localStorage is readable by any script on the page, which is why the CSP blocking
  injected scripts matters so much.
- Ideas for "next": rooms expiring, rotating the key, a confirmation step before settling (there's
  already an "armed" second click in the UI).

</details>

---

## Check yourself

1. Why compare host keys with `FixedTimeEquals` instead of `==`?
2. Name the four cookie protections and what each stops.
3. How does `SameSite=Strict` defend against CSRF?
4. Why does `Login` hash the password even when the email doesn't exist?
5. What secret does GitHub store to deploy to Azure? What replaces it?

<details><summary>Answers</summary>

1. `==` stops at the first different character, so the response time leaks how much of the key matched
   (a timing attack). `FixedTimeEquals` always compares every byte.
2. `HttpOnly` (scripts can't read it: XSS theft), `Secure` (HTTPS only: network sniffing),
   `SameSite=Strict` (not sent on cross-site requests: CSRF), `__Host-` prefix (browser enforces
   Secure, `Path=/`, no Domain: subdomains can't set or overwrite it).
3. The browser won't attach the cookie to any request another site started, so a forged request
   arrives signed out and is refused.
4. So the response takes as long as a real wrong password; otherwise the timing reveals which emails
   have accounts (user enumeration).
5. None. Only identifiers (client, tenant and subscription ids) as plain variables. OIDC replaces the
   secret: GitHub issues a short-lived signed token for this repo and environment, and Azure trusts it
   through a federated credential.

</details>

---

## Interview questions

**Q1. "Walk me through how you secured sign-in."**

> ASP.NET Core Identity hashes passwords with PBKDF2. I require 10 characters with no composition rules,
> as NIST recommends, and cap length at 128. Five wrong passwords lock an account for 15 minutes, and a
> per-IP fixed-window rate limit slows attacks across many accounts; behind Azure's proxy I read the
> client IP from the last X-Forwarded-For entry only. Unknown email, wrong password and locked account
> all return the same message, and I run a decoy hash so the timing matches too. A code review caught
> that the locked case was still fast, which I fixed. The session is a `__Host-` cookie that's HttpOnly,
> Secure and SameSite=Strict.

**Q2. "How do you prevent CSRF?"**

> The main defence is the SameSite=Strict cookie: the browser doesn't send it on requests another site
> starts. On top of that the API only takes JSON, which a cross-site form can't send, and there's no
> CORS policy, so other origins can't make those requests from script. Account deletion also needs the
> password again. Since the browser app and API share one origin, that's enough without anti-forgery
> tokens.

**Q3. "How does your pipeline authenticate to Azure?"**

> With OpenID Connect, so no cloud secret is stored. The deploy job has `id-token: write`, gets a
> short-lived JWT from GitHub whose subject names the repo, by its permanent IDs, and the `production`
> environment, and exchanges it with Entra ID through a federated credential on a user-assigned managed
> identity. That identity is Contributor on one resource group only. Only main can deploy to the
> production environment. On AWS it would be an IAM OIDC provider and a role with a trust policy on the
> `sub` claim.

**Q4. "How do you stop players cheating?"**

> The server is the source of truth and only sends what a player may see: history candles until you
> call, played candles in Trade Through History, prices as an index with no timestamps, and the market
> only after the game. The browser app can't contain the answers because it never references the game
> assembly, which a test enforces. Guest seats use 128-bit random keys in headers, and host keys are
> compared in constant time.

**Q5. "How do you handle vulnerable dependencies?"**

> NuGet audit runs on every restore, including transitive packages, and because warnings are errors,
> a known vulnerability fails CI. It happened once: an ASP.NET Core patch release pulled in a package
> with a high-severity advisory, and since versions are managed centrally it was a one-file upgrade.
> The runtime image is chiseled and runs as non-root, so even a compromised process has very little to
> work with.

---

## Words to know

| Word | Meaning |
|---|---|
| **Threat model** | A list of assets, attackers, attacks and defences. |
| **STRIDE** | Spoofing, Tampering, Repudiation, Information disclosure, Denial of service, Elevation of privilege. |
| **Bearer token** | Whoever holds it is trusted (seat and host keys). |
| **CSPRNG** | Cryptographically secure random generator (`RandomNumberGenerator`). |
| **Timing attack** | Learning a secret from how long responses take. |
| **Constant-time comparison** | Comparing every byte regardless of mismatches (`FixedTimeEquals`). |
| **XSS** | Cross-site scripting: an attacker's script running in your page. |
| **CSP** | Content Security Policy: what the browser may load or run. |
| **Clickjacking** | Framing a site invisibly to trick clicks; stopped by `frame-ancestors 'none'`. |
| **CSRF** | Cross-site request forgery: another site making your browser act as you. |
| **SameSite / HttpOnly / Secure / `__Host-`** | Cookie protections against CSRF / script theft / sniffing / subdomain tampering. |
| **CORS** | The browser's rules for cross-origin requests from scripts. Not enabled here. |
| **Lockout** | Pausing an account after repeated wrong passwords. |
| **Rate limiting** | Capping requests per client per time window (429 when exceeded). |
| **User enumeration** | Discovering which accounts exist. |
| **Least privilege** | Minimum access needed, nothing more. |
| **OIDC** | OpenID Connect: short-lived signed identity tokens instead of stored passwords. |
| **Federated credential** | Azure's rule for which external tokens (issuer, subject, audience) to trust. |
| **Managed identity** | An Azure identity for a resource; AWS's nearest is an IAM role. |
| **Transitive dependency** | A package your packages depend on. |
| **NuGet audit** | The SDK's check of packages against known vulnerabilities. |
| **Chiseled image** | A minimal container base with no shell or package manager. |
| **Attack surface** | Everything an attacker could try to use. Smaller is safer. |
