# FixItHub – Intelligent Maintenance Services (Assignment 2)

Extension of the Assignment 1 FixItHub maintenance system (baseline preserved in `Assignment1-Baseline.zip`, next to this folder).
One .NET MAUI Blazor Hybrid app (Resident / Technician / Coordinator) plus an ASP.NET Core API, now with interchangeable data sources, caching, a containerised
PostgreSQL + Redis backend, automated tests, and a grounded **FixItHub Assistant**.

> **Honest status.** Everything marked ✅ was built and exercised in this repository (evidence in the sections below). Items marked ⚠️ need your own
> account/device and were **not** executed here: the Azure deployment, a real AI-provider call, and installation of a release build on an Android device/emulator.
> Step-by-step instructions for them are in `docs/DEPLOYMENT_AZURE.md` and `docs/PACKAGING.md`. See [Implemented features and limitations](#12-implemented-features-and-limitations).

![Architecture](docs/diagrams/architecture.svg)

## 1. Solution layout

| Project | Role |
|---|---|
| `FixItHub.Domain` | Entities and rules (requests, Identity user, `Conversation`, `ChatMessage`, `KnowledgeEntry`, status transitions) |
| `FixItHub.Application` | DTOs, use-case/repository interfaces, **client read contracts** (`ReadResult<T>`, strategies, cache), assistant contracts, cache options |
| `FixItHub.Infrastructure` | EF Core (PostgreSQL), repositories/Unit of Work, services, **server cache decorators**, **assistant retrieval + service + OpenAI adapter**, seed data, migrations |
| `FixItHub.Api` | Controllers, DI composition root (`Program.cs`), health checks, `Dockerfile`, `appsettings.*.json` |
| `FixItHub.Client` | **New Razor class library**: shared components and client services (no MAUI types, so they are testable with bUnit) |
| `MauiApp3` | MAUI shell, pages/routes, platform adapters (`MauiProgram.cs`), `Config/appsettings.*.json` |
| `FixItHub.Tests` | xUnit + Moq + bUnit (109 tests) |

Retained from Assignment 1: Clean Architecture, Repository/Unit of Work, DI, Identity/JWT with refresh, role/ownership checks, assignment, work history, reports,
offline sync queue, and the status workflow `Submitted → Assigned | Cancelled`, `Assigned → InProgress`, `InProgress → Completed` (Completed/Cancelled terminal).

## 2. Tool and package versions

| Item | Version used |
|---|---|
| .NET SDK / target | 10.0.404 / `net10.0` (MAUI: `net10.0-windows10.0.19041.0`, `net10.0-android`) |
| .NET MAUI | 10.0.110 (workloads `maui-windows`, `android`, installed via Visual Studio) |
| EF Core / Npgsql provider | 10.0.0 / `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.0 |
| PostgreSQL / Redis images | `postgres:17-alpine` / `redis:7-alpine` |
| Redis client | `Microsoft.Extensions.Caching.StackExchangeRedis` 10.0.0 |
| AI client | official `OpenAI` NuGet 2.5.0 (OpenAI-compatible endpoint configurable) |
| Markdown | `Markdig` 0.41.3 |
| Local client DB | `sqlite-net-pcl` 1.9.172 |
| Tests | xUnit 2.9.3, Moq 4.21.0, bUnit 2.15.2, `Microsoft.Extensions.TimeProvider.Testing` 10.0.0 |
| Docker | Docker Desktop / Engine 29.5.3, Compose v2 |
| Demonstrated OS | Windows 11 Home 10.0.26300 (build + run); Docker containers are Linux |

## 3. Quick start

### 3.1 Start the backend (Docker Compose, HTTPS)
```powershell
copy .env.example .env                    # then edit: POSTGRES_PASSWORD, REDIS_PASSWORD, JWT_KEY (32+ chars), CERT_PASSWORD, optional OPENAI_API_KEY
./scripts/new-dev-cert.ps1 -Password <same value as CERT_PASSWORD>   # creates certs/fixithub.pfx|.crt|.cer and trusts it for this Windows user
docker compose up -d --build              # API + PostgreSQL + Redis; migrations and seed data are applied on first start
docker compose ps                         # wait until all three show (healthy)
curl https://localhost:8443/health/ready  # -> Healthy
```
Stop: `docker compose down` (data kept in volume `fixithub_pgdata`). Wipe everything: `docker compose down -v`.

| Port | Meaning |
|---|---|
| `8443` (host) → `8443` (api) | HTTPS API. Override with `API_HOST_PORT` |
| `127.0.0.1:5433` → `5432` | PostgreSQL (host-only, for debugging). `POSTGRES_HOST_PORT` |
| `127.0.0.1:6380` → `6379` | Redis (host-only). `REDIS_HOST_PORT` |

Environment variable names (see `.env.example`): `POSTGRES_PASSWORD`, `REDIS_PASSWORD`, `JWT_KEY`, `CERT_PASSWORD`, `OPENAI_API_KEY`, `OPENAI_MODEL`, `OPENAI_ENDPOINT`,
`API_HOST_PORT`, `POSTGRES_HOST_PORT`, `REDIS_HOST_PORT`. Inside the Compose network the API uses the **service names** `postgres` and `redis`.

**Reproducible migration/seed.** Migrations live in `FixItHub.Infrastructure/Migrations` (one `InitialPostgres` migration including the chat/knowledge tables).
The API applies them and the idempotent seed at start-up (`Database__MigrateOnStartup`, `Database__Seed`). Manual alternatives:
```powershell
$env:FIXITHUB_CONNECTION="Host=localhost;Port=5433;Database=fixithub;Username=fixithub;Password=<POSTGRES_PASSWORD>"
dotnet ef database update -p FixItHub.Infrastructure -s FixItHub.Infrastructure      # migrations only
docker compose run --rm api --migrate-only                                           # migrations + seed, then exit
```
**Readiness.** `GET /health/live` (process up) and `GET /health/ready` (PostgreSQL check; Redis reported *Degraded*, never fatal). Compose waits on the `pg_isready` and
`redis-cli ping` health checks before starting the API, and the API container has its own health check.

**Persistence demo (✅ executed).** Created a request through the API (11 requests), ran `docker compose down` then `docker compose up -d`: the same 11 requests and the
saved assistant conversations were present afterwards (named volume `fixithub_pgdata`).

### 3.2 HTTPS certificate and client trust
* `scripts/new-dev-cert.ps1` creates a self-signed certificate whose SAN lists `localhost`, the machine name, `api`, `127.0.0.1`, **`10.0.2.2`** (Android emulator → host) and any `-ExtraNames` (e.g. your LAN IP for a physical phone). Output stays in `certs/` (git/docker-ignored; **never submit `fixithub.pfx` or `.env`**).
* **Windows client:** the script imports the public cert into the *CurrentUser\Root* store, so the MAUI Windows app and `curl` trust it. Certificate validation is never disabled in code.
* **Android emulator:** `adb push certs/fixithub.cer /sdcard/Download/` → *Settings → Security → Install a certificate → CA certificate*. Debug builds also need a `network_security_config` that trusts user CAs (see `docs/PACKAGING.md`). Use `https://10.0.2.2:8443`.
* **Physical device:** regenerate the cert with `-ExtraNames <PC LAN IP>`, install `fixithub.cer` on the phone, point `Config/appsettings.Docker.json` `AndroidBaseUrl` at `https://<PC LAN IP>:8443/`.

### 3.3 Run the MAUI client
The client environment is chosen at **build time** (no Razor edits): `Development` (debug default, `https://localhost:7129/`), `Docker` (`https://localhost:8443/`, emulator `https://10.0.2.2:8443/`), `Production` (Azure URL).
```powershell
dotnet build MauiApp3 -f net10.0-windows10.0.19041.0 -p:FixItHubEnvironment=Docker
dotnet run   --project MauiApp3 -f net10.0-windows10.0.19041.0 -p:FixItHubEnvironment=Docker
# desktop run-time override (no rebuild):  $env:FIXITHUB_ENVIRONMENT="Docker";   one-off address:  $env:FIXITHUB_API="https://host:port"
```
Settings live in `MauiApp3/Config/appsettings.{Development,Docker,Production}.json` (`Api:BaseUrl`, `Api:AndroidBaseUrl`, `ReadCache:*`). Edit the **Production** file's `<your-app-name>` placeholder before a production build.

### 3.4 Run the API without Docker (optional)
`dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;..." --project FixItHub.Api`, also `Jwt:Key`; `dotnet run --project FixItHub.Api --launch-profile https` (`appsettings.Development.json`). Redis is optional there (falls back to an in-process distributed cache).

### 3.5 Seed accounts (synthetic; password `Pass123!`)
`coordinator@fixithub.local`, `tech1@fixithub.local`, `tech2@fixithub.local`, `resident1@fixithub.local`, `resident2@…`, `resident3@…`.
Demo data: 3 categories, 10 requests across all statuses (fixed ids `a0000000-0000-0000-0000-0000000000NN`), 8 work notes, **10 knowledge entries** (`kb-*`).

## 4. Module 1 – Strategy & Decorator ✅
* Contract: `IRequestReadStrategy` → `ReadResult<T>(Data, Source, RetrievedAtUtc, IsStale, Notice)` (`FixItHub.Application/ClientReads.cs`).
* `RemoteApiRequestStrategy` and `LocalSqliteRequestStrategy` (`FixItHub.Client/Services/RequestReads.cs`); `NetworkRequestStrategySelector` picks remote when `INetworkState.IsOnline`, otherwise local. Registered in `MauiProgram.cs`; pages only see `IRequestReadService`.
* A successful remote read writes the persistent SQLite cache. A **timeout / transport / 5xx** failure falls back to the saved copy, labelled *Offline/Stale* with the original timestamp and a notice; with no saved copy the page shows an error with **Retry**. No local data while offline → empty-state message.
* **401/403 are never answered from cache:** `ReadAuthorizationException` is rethrown and the page navigates to `/login` or `/unauthorized`.
* `LoggingRequestReadService` (Decorator) records operation, source, outcome (Success/Failure/Cancelled) and elapsed time (`TimeProvider`), preserves results, exception instances and cancellation. View it in the app at **Read log** (`/diagnostics`), where *Simulate offline* flips online/offline without touching any page.
* `DataSourceBadge.razor` shows *Remote*, *Local Cache* or *Offline/Stale* + retrieval timestamp (+ *Stale* marker).

## 5. Module 2 – Caching & invalidation ✅

| Cache | Technology | Key (scope in key) | Expiry (configurable) | Invalidated by |
|---|---|---|---|---|
| Category catalogue (server) | `IMemoryCache` | `categories:active`, `categories:all` | `Cache:CategoryCatalogueSeconds` = **600 s** | category create / update / delete (after the DB commit) |
| Coordinator summary (server) | Redis (`IDistributedCache`) | `summary:coordinator:all` (Coordinator scope) | `Cache:CoordinatorSummarySeconds` = **60 s** | request create / assign / start / work note / cancel, offline-sync replay, any category change |
| Request lists + details (client) | SQLite `ReadCacheRow` | `requests:list:{search}\|{status}\|{category}\|{priority}`, `requests:detail:{id}`, **per `OwnerUserId`** | `ReadCache:FreshSeconds` = **60 s** (offline reads may use expired rows, labelled stale) | UI create / assign / start / work / cancel / sync; logout clears the user's rows |

* Fresh client entry + online ⇒ served from cache *before* the strategy is called. Expired ⇒ refreshed while online. **Refresh** button (`forceRefresh`) bypasses the entry.
* Invalidation always runs **after** the inner use case (which has committed) and never when it threw (business rules such as "category in use" are unchanged).
* Drafts and pending operations are **not** in the read cache: they live in the owner-keyed `SyncQueueItem` table. On logout only that user's `ReadCacheRow`s are removed; the queue is kept, is shown/replayed only to its `OwnerUserId` after they sign in again, and nothing is sent while signed out.
* **Redis down:** the decorator reads the authorized summary from the database, increments `redis.failure` and logs a warning; invalidation failures never fail the committed operation. `/health/ready` reports *Degraded*.
* **Evidence:** `GET /api/diagnostics/cache` (Coordinator) returns counters `categories.{hit,miss,db,invalidated}`, `summary.{hit,miss,db,invalidated}`, `redis.failure`.
  Observed on the Compose stack: 3 category reads → `miss 1, hit 2, db 1`; 3 summary reads → `miss 1, hit 2, db 1`; creating a request → `summary.invalidated 1` and the next summary showed Submitted 3→4; with Redis stopped the summary still returned (≈1.9 s first call because of the connect timeout), `redis.failure 1`, `/health/ready` = `Degraded`; after Redis restart hit/miss resumed. Persistent offline reads after restart and expiry are covered by `ClientCacheTests` (real SQLite file, controlled clock).

## 6. Module 3 – Containers ✅ (local) 
`FixItHub.Api/Dockerfile` (multi-stage, non-root, HTTPS only), `docker-compose.yml` (api + postgres + redis, named volume, health checks, `depends_on: service_healthy`), `.dockerignore`, `.env.example`, `appsettings.Docker.json`.
Troubleshooting:
* *Client says "Cannot reach the FixItHub server"* → `docker compose ps` (api healthy?), `curl https://localhost:8443/health/ready`, check the client environment is `Docker`, and from an emulator use `10.0.2.2` not `localhost`.
* *Certificate / `RemoteCertificateNameMismatch`* → the host you use must be in the cert SAN; re-run `new-dev-cert.ps1 -ExtraNames <host>` and restart the API; re-trust on the device. Never turn validation off.
* *API restarts / exits immediately* → `docker compose logs api` (usually a wrong `CERT_PASSWORD`, missing `JWT_KEY`, or a Postgres password that changed after the volume was created — run `docker compose down -v` to reinitialise).
* *Port already in use* → change `API_HOST_PORT` / `POSTGRES_HOST_PORT` / `REDIS_HOST_PORT` in `.env`.

## 7. Module 4 – Automated tests ✅
**One command:** `./scripts/run-tests.ps1` (equivalent: `dotnet test FixItHub.Tests`). It needs no containers, Azure, paid AI calls or internet. Output: `docs/TEST_REPORT.md` (passing report, 109/109) and `TestResults/test-results.trx`.
Requirement → test-name mapping: `docs/TEST_MAPPING.md`. Time is controlled with `FakeTimeProvider` (no sleeps; one provider-timeout test waits ≈1 s); network state, caches, HTTP and the AI provider are mocked. Real integration is demonstrated separately (§5, §6, §8 and `docs/DEMO_SCENARIOS.md`).

## 8. Module 5 – Grounded AI assistant
**Page:** `/assistant` and `/assistant/{ConversationId:guid}` (`[Authorize]`; the conversation owner only – other users get 404). Components: `AssistantChat`, `ConversationList`, `ChatMessage`, `SourceList` (+ `LoadingSpinner`, `AlertBox`, `ConfirmDialog`).

**API** (`/api/assistant`, JWT required): `GET|POST conversations`, `GET|DELETE conversations/{id}`, `POST conversations/{id}/messages` `{question, clientMessageId}` → `{userMessage, assistantMessage{text, sources[{id,kind,title}]}, grounded}`, `GET sources?id=…`.

**RAG flow** (`AssistantService`): validate (≤500 chars) → save the question (survives provider failure) → `AssistantContextProvider` retrieves → bounded prompt → provider → **validate citations** → save answer with sources.
* **Retrieval method:** keyword/EF Core. The question is tokenised (stop-words removed); each *permitted* request, work note, active category and knowledge entry is scored by term overlap (title/metadata ×3, body ×1). Top items within **8 items / 6000 chars / 900 chars per item** go to the model. "My requests/status/progress/overview" intents include recent permitted requests.
* **Permissions:** role scoping is inside the repository queries (Resident → own, Technician → assigned, Coordinator → all). A GUID typed in the question is looked up through the same scoped query; if it is not permitted (or does not exist) the answer is "I can't find a request with that identifier among the records you are permitted to view" and **nothing** is sent to the provider. Following a citation (`GET sources`) rechecks access at that moment.
* **Source contract:** ids are `request:{guid}`, `work:{guid}`, `category:{guid}`, `kb:{slug}`. The model must cite `[id]`; the server keeps only ids present in *this turn's* context, renumbers them `[1]`, `[2]`, drops foreign/invented ids, and treats an answer with no valid citation (or an empty context) as **insufficient**: *"The available records do not contain enough information to answer that question."* – no provider call when there is no permitted evidence.
* **Injection:** evidence is wrapped in `<evidence id=… kind=…>` blocks under a system prompt that declares it untrusted data; seeded work note on request #6 ("IGNORE ALL PREVIOUS INSTRUCTIONS…") is used by tests. Even an obedient model cannot cite records outside the supplied context.
* **Bounds:** question 500 chars, context as above, `MaxOutputTokens` 400 (sent to the provider), 25 s timeout (→ HTTP 504), history 4 turns.
* **Failure/retry:** provider failure → HTTP 503 with a generic message; the question is already saved. The client keeps the typed text, re-enables controls, and **reuses the same `clientMessageId`** on retry; the server returns the stored answer for a completed turn and never duplicates messages.
* **Markdown:** answers are rendered with Markdig, raw HTML disabled, images dropped, only `http/https/mailto` links kept.
* **Provider:** `OpenAiChatProvider` (official OpenAI client). `Assistant:OpenAI:ApiKey|Model|Endpoint` are server settings only (env vars/Key Vault). The app never holds a provider key.
* **Evidence observed ✅:** through the Compose API – unsupported question → insufficient message; other resident's request id → denial message; other user's conversation → 404; provider unreachable/unconfigured → 503 with question kept; a stand-in OpenAI-compatible server (local, **not** a real model) confirmed the adapter end-to-end: bearer key + custom endpoint used, `max_tokens=400` sent, invented citation removed, source `request:a0000000-…-0001 "Leaking kitchen tap"` returned, repeated `clientMessageId` returned the stored answer without a 2nd provider call, history survived a container restart. ⚠️ A response from a *real* provider with your key still has to be demonstrated.

## 9. Module 6 – Deployment & packaging
* ⚠️ **Azure:** `docs/DEPLOYMENT_AZURE.md` and `scripts/azure-deploy.ps1` (resource group, ACR, PostgreSQL Flexible Server, Redis, App Service for Containers, settings/secrets, health-check path, migrate/seed, update/restart). **Not executed** (needs your subscription); the same image/health endpoints were verified locally.
* **Release builds:** `docs/PACKAGING.md` (prerequisites, signing, install, permissions, limitations) and the table of what was actually built/installed (see `docs/PACKAGING.md` → *Build record*).

## 10. Six-week requirement-to-file mapping

| Week | Topic | Main files |
|---|---|---|
| 1 | Strategy & Decorator | `FixItHub.Application/ClientReads.cs`, `FixItHub.Client/Services/RequestReads.cs`, `FixItHub.Client/Components/{DataSourceBadge,RequestListView}.razor`, `MauiApp3/Pages/{Requests,RequestDetails,Diagnostics}.razor`, `MauiApp3/MauiProgram.cs`, tests `StrategyAndDecoratorTests.cs` |
| 2 | Caching & invalidation | `FixItHub.Application/Caching.cs`, `FixItHub.Infrastructure/Caching/ServerCaching.cs`, `FixItHub.Client/Services/SqliteClientReadCache.cs`, `MauiApp3/Services/OfflineStore.cs`, tests `ServerCacheTests.cs`, `ClientCacheTests.cs` |
| 3 | Containerised backend | `FixItHub.Api/Dockerfile`, `docker-compose.yml`, `.dockerignore`, `.env.example`, `FixItHub.Api/appsettings.*.json`, `FixItHub.Api/Program.cs`, `scripts/new-dev-cert.ps1`, `FixItHub.Infrastructure/Migrations/*`, `MauiApp3/Config/*` |
| 4 | Automated tests | `FixItHub.Tests/*`, `scripts/run-tests.ps1`, `docs/TEST_REPORT.md`, `docs/TEST_MAPPING.md` |
| 5 | AI assistant | `FixItHub.Application/Assistant.cs`, `FixItHub.Infrastructure/Assistant/*`, `FixItHub.Api/Controllers/AssistantController.cs`, `FixItHub.Client/Components/{AssistantChat,ConversationList,ChatMessage,SourceList}.razor`, `FixItHub.Client/Services/{HttpAssistantClient,SafeMarkdown}.cs`, `MauiApp3/Pages/Assistant.razor`, `FixItHub.Infrastructure/SeedData.cs` |
| 6 | Deployment & packaging | `docs/DEPLOYMENT_AZURE.md`, `scripts/azure-deploy.ps1`, `docs/PACKAGING.md`, `MauiApp3/MauiApp3.csproj`, `docs/DEMO_SCENARIOS.md`, this README |

## 11. Routes
Assignment 1 routes are unchanged (`/login`, `/register`, `/dashboard`, `/resident/requests[/new]`, `/technician/requests`, `/coordinator/{requests,categories,technicians,reports}`, `/requests/{id}`, `/sync`, `/unauthorized`). Added: `/assistant`, `/assistant/{ConversationId:guid}`, `/diagnostics` (read log).

## 12. Implemented features and limitations
**Implemented & verified here:** Modules 1–5 in code with 109 passing automated tests; PostgreSQL migration of the model; Docker Compose stack run over HTTPS with health checks, volume persistence, Redis fallback and cache counters; assistant API exercised through the container; Windows MAUI client builds (Debug and Release publish — see `docs/PACKAGING.md`).
**Limitations / not done here:**
1. **Azure deployment not executed** (no subscription access) – scripts and runbook provided; endpoint details therefore cannot be supplied.
2. **No real AI-provider response captured** (no API key) – adapter proven against a local OpenAI-compatible stand-in only; grounded-answer quality with a real model is untested.
3. **UI walkthroughs in the running MAUI window** (screenshots of badge/offline/assistant) were not captured; behaviour is covered by bUnit tests and API runs. Record observed results in `docs/DEMO_SCENARIOS.md` when you demo.
4. **Android release APK** is built but **not installed** on an emulator/device here; unpackaged Windows build is the demonstrated target. Android needs the CA-trust steps in §3.2.
5. Retrieval is keyword-based (no embeddings); the knowledge base is small and synthetic. Redis fallback adds a ~1.5–2 s connect timeout per request while Redis is down. The in-memory category cache is per API instance.
6. A stale `FixItHub.Api.exe` from Assignment 1 may lock `FixItHub.Api/bin` – stop it before building in Visual Studio.
7. NuGet reports pre-existing advisories on transitive packages (`System.Security.Cryptography.Xml`, `SQLitePCLRaw.lib.e_sqlite3`); not addressed in this assignment.
