# Lesson 12: Git, CI, Docker and Azure: from a commit to the live site

> About 30 minutes. You need: Git, Docker for exercise 2; the Azure CLI is optional.
> Previous: [11 Security](11-security.md) · [Course index](README.md) · Next: [13 Interview prep](13-interview-prep.md)

## In one sentence

Every push to `main` is built and tested by GitHub Actions, packed into a small Docker image on
GitHub's container registry, and rolled out to Azure Container Apps by applying Bicep files, with
OpenID Connect instead of passwords, on infrastructure sized to cost nothing.

---

## Part 1: The plain-English picture

The whole journey, as a factory:

```mermaid
flowchart LR
    Dev[You: commit on a branch] --> PR[Pull request]
    PR -->|CI checks| Merge[Merge to main]
    Merge --> Test[Build and test]
    Test --> E2E[Browser tests]
    Test --> Img[Docker image]
    Img --> GHCR[(ghcr.io<br/>tagged with the commit)]
    E2E --> Deploy
    GHCR --> Deploy[Deploy: sign in with OIDC,<br/>apply infra/main.bicep]
    Deploy --> ACA[Azure Container Apps]
    ACA --> PG[(Azure PostgreSQL)]
    Deploy --> Health[Check /health]
```

- **Git** keeps the history of every change.
- **CI (continuous integration)** = a robot that builds and tests every change, so broken code can't
  sneak in.
- **CD (continuous deployment)** = the same robot ships passing code to production.
- **Docker** packs the app and everything it needs into one **image** that runs the same everywhere.
- **Azure Container Apps** runs that image in the cloud.
- **Bicep** describes the cloud resources as code, so the setup is reviewable and repeatable.

| This repo | AWS equivalent |
|---|---|
| GitHub Actions | GitHub Actions too, or AWS CodePipeline / CodeBuild |
| GitHub Container Registry (ghcr.io) | Amazon ECR |
| Azure Container Apps | AWS App Runner, or ECS on Fargate |
| Azure Database for PostgreSQL flexible server | Amazon RDS for PostgreSQL |
| Bicep (compiles to ARM templates) | CloudFormation, or the CDK (which compiles to CloudFormation) |
| Managed identity + OIDC federated credential | IAM role + IAM OIDC identity provider |
| Resource group | Roughly a CloudFormation stack / a tag-scoped set of resources |
| Microsoft Entra ID | AWS IAM (identities) / IAM Identity Center |

---

## Part 2: Git, the parts you actually use

### The ideas

- A **repository** is the project plus its complete history.
- A **commit** is a saved snapshot with a message saying what changed and why. Like a save point in a
  game.
- A **branch** is a movable label pointing at a line of commits. You make a branch to work on
  something without disturbing `main`. Like a parallel universe you can merge back.
- A **merge** combines two branches' changes. If both changed the same lines differently, that's a
  **merge conflict** you resolve by hand.
- A **pull request (PR)** is a GitHub page that says "please merge my branch into `main`", where CI
  runs and people review.

### How this repo uses it

Look at the history yourself:

```bash
git log --oneline --graph -20
```

You'll see merge commits like `Merge pull request #5: deploy to Azure` and
`Merge pull request #6: ID-based OIDC subject`. Each feature was built on its own branch and merged
through a PR. Some merges record conflicts in their message (for example in
`src/Tradeground.Web/wwwroot/js/tradeground.js`), which is normal when two branches touch the same file.

Commit messages explain **why**, not just what. A real one:

```
Update ASP.NET Core packages to 10.0.16 for a security fix

10.0.15 pulls in Microsoft.Extensions.Validation 10.0.15, which has a known
high-severity advisory (GHSA-rqwp-67g9-2w53); NuGet audit fails the build.
```

A short summary line, a blank line, then the reason. Future you (and interviewers reading your
GitHub) will thank you.

The everyday commands:

```bash
git switch -c feature/my-change      # new branch from where you are
git status                           # what changed?
git diff                             # see the changes
git add path/to/file.cs              # stage specific files (avoid "git add ." so nothing unexpected sneaks in)
git commit -m "Explain why"          # save a snapshot
git push -u origin feature/my-change # publish the branch, then open a PR on GitHub
git switch main && git pull          # after merging, get the latest main
```

---

## Part 3: The CI pipeline, job by job

The pipeline is [.github/workflows/ci.yml](../../.github/workflows/ci.yml). A **workflow** has
**jobs**; each job runs on a fresh virtual machine (`ubuntu-latest`) and has **steps**.

### When it runs (lines 1 to 20)

```yaml
on:
  push:
    branches: [main]
  pull_request:

permissions:
  contents: read

env:
  IMAGE: ghcr.io/goldengamer255/tradeground
  RELEASE: ${{ github.event_name == 'push' && github.ref == 'refs/heads/main' }}

concurrency:
  group: ci-${{ github.ref }}
  cancel-in-progress: ${{ github.event_name == 'pull_request' }}
```

- Runs on every **pull request** (to check it) and every **push to main** (to release it).
- `RELEASE` is true only for a push to main: only then is the image published and deployed.
- `permissions: contents: read`: least privilege by default (lesson 11).
- `concurrency`: on a PR, a newer push cancels the older run (it's pointless now). On main, runs finish
  in order so a deploy is never cut off halfway.

### The jobs and how they depend on each other

```mermaid
flowchart LR
    test[test<br/>Build and test] --> e2e[e2e<br/>End-to-end tests]
    test --> docker[docker<br/>Docker image]
    e2e --> deploy[deploy<br/>Deploy to Azure<br/>main only]
    docker --> deploy
```

`needs:` creates the arrows. `e2e` and `docker` run **in parallel** after `test`, and `deploy` waits
for both.

**1. `test`: Build and test** ([lines 23 to 52](../../.github/workflows/ci.yml#L23-L52))

- Check out the code, install .NET 10, `dotnet restore`.
- `dotnet build --configuration Release`. "Warnings are errors" (from `Directory.Build.props`), so a
  compiler warning or a vulnerable package (NuGet audit) fails here.
- `dotnet test --filter "Category!=E2E"`: every test except the browser ones, including the database
  tests (GitHub's Ubuntu runners have Docker, so Testcontainers works, and `CI=true` means they never
  skip).
- Upload test results (TRX) and code coverage as an **artifact**, even if tests failed (`if: always()`),
  so you can download and inspect them.

**2. `e2e`: End-to-end tests** ([lines 54 to 74](../../.github/workflows/ci.yml#L54-L74))

- Build the E2E project, install Chromium *with its Linux system libraries* (`--with-deps`), run the
  Playwright tests. Separate job because it's slower and needs a browser.

**3. `docker`: Docker image** ([lines 76 to 104](../../.github/workflows/ci.yml#L76-L104))

- Gets `packages: write` (only this job) so it can push to ghcr.io.
- On a PR it **builds** the image (proving the Dockerfile works) but doesn't push. On main it signs
  in with the built-in `GITHUB_TOKEN` and pushes.
- The tag is the commit SHA: `ghcr.io/goldengamer255/tradeground:<sha>`. Every deploy points at exactly
  one version of the code, and **rolling back means deploying an older tag**. (No `latest` tag, which
  would be ambiguous.)

**4. `deploy`: Deploy to Azure** ([lines 106 to 153](../../.github/workflows/ci.yml#L106-L153))

- Only on push to main, in the `production` **environment** (GitHub only lets `main` use it).
- `id-token: write` lets it request the OIDC token.
- **Check the image is public** (lines 122 to 131): Azure pulls the image without a password, so the
  package must be public. GitHub makes new packages private, so on the very first deploy this step
  stops with instructions instead of the deploy hanging. A nice example of making a failure explain
  itself.
- **Sign in to Azure** with `azure/login`, passing only the client, tenant and subscription ids (plain
  variables, not secrets).
- **Apply `infra/main.bicep`** with `az deployment group create ... --parameters image=$IMAGE:<sha>`,
  and read the site's URL from the template's output.
- **Check the live site answers**: up to 6 tries, 10 seconds apart, on `/health`. If the new version
  doesn't come up, the run goes red.

**Nightly** ([nightly.yml](../../.github/workflows/nightly.yml)) runs the BenchmarkDotNet suite at
06:00 UTC (or on demand with `workflow_dispatch`) and uploads the results, so slow checks never
hold up a PR.

---

## Part 4: Docker

### Images and containers

- An **image** is a read-only package: an operating-system base, the .NET runtime, your compiled app,
  and the command to start it. Like a recipe plus all the ingredients, sealed in a box.
- A **container** is a running instance of an image. One image, many containers, like one class and
  many objects.
- Images are built in **layers**, one per instruction in the Dockerfile. Docker **caches** each layer
  and reuses it if nothing it depends on changed.

### Walk the Dockerfile

[src/Tradeground.Api/Dockerfile](../../src/Tradeground.Api/Dockerfile):

```dockerfile
# ---- Stage 1: build with the full SDK (~800 MB, thrown away afterwards) ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

COPY Directory.Build.props Directory.Packages.props ./
COPY src/Tradeground.Engine/Tradeground.Engine.csproj src/Tradeground.Engine/
...
RUN dotnet restore src/Tradeground.Api/Tradeground.Api.csproj -p:ContainerBuild=true

COPY src/ src/
RUN dotnet publish src/Tradeground.Api/Tradeground.Api.csproj \
    --configuration Release --no-restore -p:ContainerBuild=true --output /app
```

**Layer caching trick (lines 10 to 18).** It copies only the `.csproj` files first and restores
NuGet packages. That layer only changes when a project file or package version changes. Then it copies
the source code. So editing a `.cs` file reuses the cached restore layer and skips re-downloading every
package. Order instructions from "rarely changes" to "often changes".

**Multi-stage build.** Stage 1 uses the big SDK image (compilers and all, about 800 MB) to build.

```dockerfile
# ---- Stage 2: run with just the ASP.NET runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-composite AS runtime
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Tradeground.Api.dll"]
```

Stage 2 starts from a small **runtime-only** image and copies in just the published output. The SDK,
the source code and the build leftovers are thrown away. Analogy: you bake in a full kitchen, but you
only ship the cake.

- **Chiseled**: Ubuntu stripped to what .NET needs, no shell or package manager, about half the size of
  the regular image. Smaller download, faster cold start, less for an attacker (lesson 11).
- **Composite**: ASP.NET itself ships precompiled, which speeds startup.
- `USER $APP_UID`: run as non-root.
- `ENTRYPOINT`: the command a container runs when it starts.

Note that publishing the API also publishes the Blazor browser app into its `wwwroot`: one image, one
origin, one container.

### ReadyToRun

Normally .NET compiles your code to **IL** (an intermediate language) and the **JIT** compiler turns
each method into machine code the first time it runs. That's a lot of work at startup.
**ReadyToRun** precompiles most of it to Linux machine code at publish time.
[Tradeground.Api.csproj](../../src/Tradeground.Api/Tradeground.Api.csproj#L8-L12), lines 8 to 12:

```xml
<PropertyGroup Condition="'$(ContainerBuild)' == 'true'">
  <RuntimeIdentifier>linux-x64</RuntimeIdentifier>
  <SelfContained>false</SelfContained>
  <PublishReadyToRun>true</PublishReadyToRun>
</PropertyGroup>
```

Only for container builds (the Dockerfile passes `ContainerBuild=true`), so local builds and the Blazor
project are unaffected. The commit that added the chiseled composite image and ReadyToRun says the live
site "took ~14 s to wake after idling"; both changes target that wake-up time.

### The local stack: docker compose

[docker-compose.yml](../../docker-compose.yml) runs the API, PostgreSQL and Redis together with
`docker compose up --build`:

- The API gets a connection string with a local-only password, so accounts are on.
- `depends_on ... condition: service_healthy` waits until `pg_isready` says PostgreSQL is ready.
- Redis is started but **not used yet**: it's there for a future SignalR backplane (lesson 13's
  "what I'd do next").
- Small inconsistency worth knowing: compose uses `postgres:16-alpine`, while the tests and production
  use version 17.

---

## Part 5: Azure Container Apps

### What it is

**Azure Container Apps** runs your container and handles HTTPS, a public address, scaling and
restarts. You don't manage servers or Kubernetes (it runs on Kubernetes underneath, hidden from you).
Closest AWS services: **App Runner** (simplest) or **ECS on Fargate** (more control).

### Walk main.bicep's container app

[infra/main.bicep](../../infra/main.bicep#L45-L121), lines 45 to 121. The important parts:

```bicep
configuration: {
  activeRevisionsMode: 'Single'
  ingress: {
    external: true
    targetPort: 8080
    transport: 'auto'      // allows the HTTP/1.1 upgrade that SignalR's WebSockets need
    allowInsecure: false   // Azure provides HTTPS; plain HTTP is redirected
  }
}
```

- **Revision**: each deploy creates a new revision (version). `Single` mode replaces the old one rather
  than running old and new side by side.
- **Ingress**: the front door. Azure terminates HTTPS and forwards to port 8080 in the container.

```bicep
resources: { cpu: json('0.25'), memory: '0.5Gi' }
probes: [
  { type: 'Readiness', httpGet: { path: '/health', port: 8080 }, periodSeconds: 10 }
  { type: 'Liveness',  httpGet: { path: '/health', port: 8080 }, initialDelaySeconds: 10, periodSeconds: 30 }
]
scale: {
  minReplicas: 0
  maxReplicas: 1
}
```

- **The smallest size**: a quarter of a CPU and half a gigabyte of memory. Plenty for a game server.
- **Probes**: Azure calls `/health` (mapped in [Program.cs](../../src/Tradeground.Api/Program.cs#L90),
  line 90). **Readiness**: don't send traffic until it answers. **Liveness**: restart it if it stops
  answering.

### Scale to zero, and why at most one replica

- `minReplicas: 0`: when nobody is playing, **no container runs** and idle time costs nothing. The first
  visitor after a quiet spell waits a few seconds for a cold start; the plain-HTML loading screen in
  `index.html` covers it ("The server is waking up...").
- `maxReplicas: 1`: **never more than one copy.** Rooms, Up or Down runs and the order books live in
  the server's **memory**. With two copies, a load balancer could send Alice to copy A and Bob to copy
  B, and they'd be in different "rooms" that happen to have the same code. SignalR groups would be
  split too.

This is a deliberate trade-off, and a great interview topic: **in-memory state is simple and fast but
limits you to one server.** Scaling out would need shared state: a Redis backplane so SignalR messages
reach every server, and either sticky sessions (each room always handled by the same server) or room
state moved out of memory. One replica also makes running migrations at startup safe (lesson 08).

---

## Part 6: Infrastructure as code with Bicep

### The idea

Instead of clicking around the Azure portal (and forgetting what you clicked), you **describe** the
resources you want in a file, commit it, and let Azure make reality match. That's **infrastructure as
code (IaC)**.

- **Declarative**: you say *what* you want ("a container app with this image"), not *how* to create it.
- **Idempotent**: applying the same file twice changes nothing the second time. Applying it with a new
  image tag changes only the image.
- **Reviewable**: infrastructure changes go through PRs like code.

**Bicep** is Azure's IaC language. It compiles to **ARM templates** (JSON). AWS's equivalents are
**CloudFormation** (YAML/JSON) and the **CDK** (write TypeScript, Python or C#; it generates
CloudFormation). Terraform works on both clouds.

### The three files

| File | When it runs | What it creates |
|---|---|---|
| [infra/github-access.bicep](../../infra/github-access.bicep) | Once, by a person with Owner rights | The deploy identity, its OIDC trust, Contributor on the resource group |
| [infra/main.bicep](../../infra/main.bicep) | Every deploy, by CI | The app's identity, the container apps environment, the container app; calls database.bicep |
| [infra/database.bicep](../../infra/database.bicep) | As a module of main.bicep | PostgreSQL server, firewall rule, database, the app identity as Entra admin |

### Walk main.bicep

```bicep
@description('The container image to run, tagged with the commit it was built from.')
param image string

param location string = resourceGroup().location
```

- **Parameters** are inputs. CI passes `image`; `location` defaults to the resource group's region
  (New Zealand North, closest to Auckland).

```bicep
resource appIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${name}-app'
  location: location
}

module database 'database.bicep' = {
  name: 'database'
  params: {
    serverName: '${name}-db-${uniqueString(resourceGroup().id)}'
    appIdentityName: appIdentity.name
    appIdentityPrincipalId: appIdentity.properties.principalId
    ...
  }
}
```

- A **resource** is one thing in Azure. The string `'Type@apiVersion'` says what kind.
- A **module** is another Bicep file used like a function. The database module needs the identity's
  id, which only exists once the identity is created; Bicep works out that order from the references.
- `uniqueString(resourceGroup().id)` makes a short stable hash, because PostgreSQL server names must be
  unique across all of Azure.
- **User-assigned** identity (its own resource) rather than system-assigned (tied to the app), so it
  exists *before* the container app and the database can be told to trust it first
  (lines 17 to 20 explain).

The container app's environment variables (lines 78 to 91) wire it together: a password-less
connection string built from the database module's **outputs**, `Database__UseManagedIdentity=true`,
and `AZURE_CLIENT_ID`. (In .NET configuration, `__` in an environment variable name means `:`, so
`ConnectionStrings__Tradeground` is `ConnectionStrings:Tradeground`.) Using the module's outputs also
makes Azure create the app only after the database trusts its identity, which matters because the app
runs migrations at startup.

The template ends with an **output**, the site's URL (line 123), which the deploy job reads.

[database.bicep](../../infra/database.bicep) shows cost-conscious choices, each commented: the
`Standard_B1ms` burstable size, 32 GB with `autoGrow: 'Disabled'` ("better to fail loudly" than start
paying), 7-day backups, no geo-redundant backup, no high availability, and `passwordAuth: 'Disabled'`.

---

## Part 7: The first-deploy debugging story (AADSTS700213)

A real story, worth practising out loud.

**Situation.** The deploy pipeline was finished: OIDC sign-in, Bicep, health check. First push to main.

**What happened.** The "Sign in to Azure" step failed. Microsoft Entra ID rejected the token with error
**AADSTS700213**, which means *no matching federated identity record found for the presented assertion
subject*. In plain English: "I don't have a trust rule for the `sub` claim in this token."

**Investigation.** The federated credential expected this subject:

```
repo:OWNER/tradeground:environment:production
```

But GitHub's token now named the repository with the owner's and repository's **immutable numeric IDs**
as well as their names:

```
repo:OWNER@<owner id>/tradeground@<repo id>:environment:production
```

The subject must match exactly, character for character, so it never matched.

**Fix.** Look up the IDs (`gh api repos/OWNER/tradeground --jq '.owner.id, .id'`, as the comment in
[github-access.bicep](../../infra/github-access.bicep#L13-L16) records), put the ID-based form in the
`repository` parameter, apply it in Azure, and merge it as PR #6 ("Match GitHub's ID-based OIDC subject
in the deploy credential"). The next deploy signed in.

**What it taught.**

1. Read the exact error code and look it up; it pointed straight at the subject claim.
2. With OIDC, debugging means comparing the token's claims (issuer, subject, audience) with what the
   cloud trusts.
3. The new form is *more* secure: a repository deleted and re-created by someone else with the same name
   would have different IDs, so it could never match.
4. Change infrastructure through code, so the fix is reviewed and recorded rather than a forgotten
   portal click.

The same failure happens on AWS when an IAM role's trust policy condition on
`token.actions.githubusercontent.com:sub` doesn't match the token; the error there is
"Not authorized to perform sts:AssumeRoleWithWebIdentity".

---

## Part 8: Costs and the free tiers

The README's claim is "costs nothing". Here's what makes that work:

| Choice | Why it's cheap | Where |
|---|---|---|
| Scale to zero | No running container when nobody plays; Container Apps' consumption plan includes a monthly free allowance of compute and requests | `minReplicas: 0` in main.bicep |
| Smallest container | 0.25 vCPU, 0.5 GiB | main.bicep |
| No Log Analytics workspace | Log storage is billed per GB | comment in main.bicep, lines 37 to 38 |
| PostgreSQL B1ms, 32 GB, no autogrow, no HA, no geo backup | Covered by Azure's free allowance for that size (750 hours a month, 32 GB, per the comment in database.bicep) | database.bicep |
| No private network (VNet) | Paid networking avoided; Entra-only sign-in compensates | database.bicep comment |
| Public image on ghcr.io | Free for public packages; no registry to pay for | ci.yml |
| GitHub Actions | Free minutes (unlimited for public repos) | |

Free allowances change and some depend on your subscription type (for example, a student subscription's
free services may only last a set period), so check the current Azure pricing pages before relying on
them. Interview tip: being able to say *what you'd pay for first as traffic grows* (more replicas, a
Redis cache, logs, a bigger database) shows maturity.

---

## Your turn

### Exercise 1: Read the history like a detective

```bash
git log --oneline --graph -25
git show 9888b3b              # the OIDC subject fix
git show 5ae819d --stat       # the faster cold start: which files changed?
```

Answer: (a) Which PR number fixed the OIDC subject? (b) Which files did the cold-start commit touch,
and what does each change do? (c) Find a merge commit whose message lists conflicts.

<details><summary>Hints</summary>

- (a) Look for "Merge pull request #6".
- (b) Two files: the Dockerfile (the chiseled composite base image) and the API `.csproj` (ReadyToRun
  for container builds only). Read the diff with `git show 5ae819d`.
- (c) `git log --grep "Conflicts"` finds them.

</details>

### Exercise 2: Build and poke the image

```bash
docker build -f src/Tradeground.Api/Dockerfile -t tradeground-api .
docker images tradeground-api                 # how big is it?
docker history tradeground-api                # the layers
docker run --rm -d -p 8080:8080 --name tg tradeground-api
curl http://localhost:8080/health
docker exec -it tg sh                         # try to get a shell...
docker stop tg
```

Then edit any `.cs` file (add a comment) and build again. Which steps say `CACHED`?

<details><summary>What to expect</summary>

- `/health` answers `Healthy`. Without a connection string, accounts are off and the app runs for
  guests; open http://localhost:8080 and play.
- `docker exec ... sh` fails: there is no shell in a chiseled image. That's the point.
- On the rebuild, the `COPY ...csproj` and `dotnet restore` steps are `CACHED`; only `COPY src/` onwards
  re-runs. That's the layer-ordering trick.

</details>

### Exercise 3: Change the infrastructure (on paper or with the CLI)

1. In your notes, answer: what would go wrong if you changed `maxReplicas: 1` to `maxReplicas: 3` and
   two friends joined the same Market Maker room code? What else would you need to change?
2. Optional, if you have the Azure CLI: `az bicep build --file infra/main.bicep` and open the generated
   `infra/main.json`. Find the container app resource and the `minReplicas` value. Delete `main.json`
   afterwards (don't commit it).
3. Translate the container app part of `main.bicep` into the AWS service you'd use. Which AWS service,
   and what would replace the managed identity and the OIDC credential?

<details><summary>Hints</summary>

1. Each replica has its own memory, so the room might exist on only one of them, and the friends could
   land on different replicas; SignalR events from one replica wouldn't reach clients on another. You'd
   need a Redis backplane, sticky routing per room (or room state outside memory), and migrations as a
   separate step.
3. App Runner or ECS Fargate (a task definition and service); an IAM task role with RDS IAM auth for the
   database; an IAM OIDC provider and a role trusted for the repo's `sub` for the pipeline; ECR for the
   image; CloudFormation or CDK for the template.

</details>

---

## Check yourself

1. What's the difference between an image and a container?
2. Why does the Dockerfile copy the `.csproj` files before the rest of the source?
3. Which CI jobs run on a pull request, and which only on main?
4. Why is `maxReplicas` 1, and what does `minReplicas: 0` save and cost?
5. What did AADSTS700213 mean in the first deploy, and what was the fix?

<details><summary>Answers</summary>

1. An image is a read-only package (base OS, runtime, app, start command). A container is a running
   instance of it.
2. So the NuGet restore layer is cached and only re-runs when a project file or package version
   changes, not on every code edit.
3. `test`, `e2e` and `docker` (build only, no push) run on PRs. Pushing the image and `deploy` happen
   only on a push to main.
4. Game state lives in memory, so a second replica would split rooms and SignalR groups. Zero minimum
   replicas means idle time costs nothing, at the price of a few seconds' cold start for the first
   visitor.
5. Entra ID found no federated credential matching the token's subject. GitHub's subject used the owner's
   and repo's numeric IDs; the credential used names only. The fix put the ID-based subject in
   `github-access.bicep` and applied it.

</details>

---

## Interview questions

**Q1. "Describe your CI/CD pipeline."**

> GitHub Actions. On every PR and push it builds in Release with warnings as errors, runs unit,
> property, integration and database tests (PostgreSQL via Testcontainers), then in parallel runs
> Playwright browser tests and builds the Docker image. On main it pushes the image to GitHub Container
> Registry tagged with the commit SHA, signs in to Azure with OIDC, applies the Bicep template with the
> new image, and polls `/health` on the live site. Rollback is redeploying an older tag.

**Q2. "Why Docker, and how did you keep the image small and fast?"**

> It makes the artefact identical from my laptop to production. It's a multi-stage build: the SDK image
> compiles, and only the published output goes into a chiseled, composite ASP.NET runtime image, which
> has no shell or package manager and runs as non-root. Project files are copied before source so the
> restore layer caches. ReadyToRun precompiles the server for Linux, which together with the smaller
> image targets cold-start time after scaling from zero.

**Q3. "Why does your app only run one instance? Isn't that a scalability problem?"**

> It's a deliberate trade-off. Rooms and order books live in memory in an actor per room, which keeps
> matching simple and fast with strict ordering. Two instances would split rooms and SignalR groups. For
> a portfolio game, one small instance that scales to zero is the right cost point. To scale out I'd add
> a Redis backplane for SignalR and route each room to one instance, or move room state out of process,
> and run migrations as a separate deploy step.

**Q4. "What is infrastructure as code and why use it?"**

> Describing cloud resources in versioned files, here Bicep, which compiles to ARM templates, like
> CloudFormation on AWS. It's declarative and idempotent, so every deploy makes Azure match the file;
> changes are reviewed in PRs; and the setup is reproducible. My pipeline applies `main.bicep` on every
> deploy, so what runs always matches what's in git.

**Q5. "Tell me about a deployment problem you debugged."**

> The first deploy failed at the Azure sign-in step with AADSTS700213: no federated credential matched
> the token's subject. I compared the claims: GitHub's OIDC subject now identifies the repo by the
> owner's and repo's immutable IDs, while my credential used just the names. I updated the Bicep
> parameter to the ID-based subject, applied it, and merged it as a PR. It's also safer, because a
> re-created repo with the same name can't impersonate mine.

---

## Words to know

| Word | Meaning |
|---|---|
| **Commit / branch / merge** | A snapshot / a movable line of commits / combining branches. |
| **Pull request (PR)** | A request to merge a branch, where CI runs and review happens. |
| **Merge conflict** | Two branches changed the same lines differently; resolve by hand. |
| **CI / CD** | Automatically build and test every change / automatically ship passing changes. |
| **Workflow / job / step** | GitHub Actions: a pipeline file / a unit run on one machine / one command. |
| **`needs`** | A job dependency in GitHub Actions. |
| **Artifact** | A file a CI run saves for download (test results, coverage, benchmarks). |
| **Image / container** | A packaged app / a running instance of it. |
| **Layer / cache** | One build step's result / reusing unchanged layers. |
| **Multi-stage build** | Build in a big image, copy only the output into a small one. |
| **Chiseled image** | Minimal Ubuntu base with no shell or package manager. |
| **JIT / ReadyToRun** | Compile methods at first use / precompile at publish for faster startup. |
| **Registry** | Where images are stored (ghcr.io here; ECR on AWS). |
| **Container Apps** | Azure's managed container hosting (like App Runner / ECS Fargate). |
| **Revision** | One deployed version of a container app. |
| **Ingress** | The public front door that terminates HTTPS and forwards traffic. |
| **Readiness / liveness probe** | "Ready for traffic?" / "Still alive, or restart it?" |
| **Replica / scale to zero** | One running copy / no copies when idle. |
| **Cold start** | The delay while a stopped app starts for the first request. |
| **Infrastructure as code** | Cloud resources described in versioned files. |
| **Bicep / ARM template** | Azure's IaC language / the JSON it compiles to (CloudFormation on AWS). |
| **Parameter / module / output** | Bicep inputs / a reusable file / values a deployment returns. |
| **Idempotent** | Doing it twice has the same effect as once. |
| **AADSTS700213** | Entra ID error: no federated credential matches the token's subject. |
