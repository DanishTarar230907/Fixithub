# FixItHub Assignment 2 – Viva Prep (built from YOUR code)

Companion to the older A1 sheets (`VIVA_STUDY_GUIDE.md`, `VIVA_NOTES.md`, `VIVA_WHERE_IS_WHAT.md`). Paths are relative to `MauiApp3/`.

---

## 0. Fix these BEFORE the viva (marks at risk)

| Gap (from your own `docs/DEMO_SCENARIOS.md`) | Rubric row | What to do / say |
|---|---|---|
| **Azure not deployed** (6a ⬜) | Deployment 15 marks: 6 for working Azure + 3 for HTTPS/readiness | Biggest risk. If you can deploy, do it and record the URL in `docs/DEPLOYMENT_AZURE.md`. If not, say plainly: "documented, not deployed", and be able to walk through every step. Don't claim it works. |
| **Real OpenAI response never seen** (5a ⬜) – only a local OpenAI-compatible stand-in | AI 25 marks | Set `OPENAI_API_KEY` in `.env`, `docker compose up -d`, ask the 4 demo questions, screenshot. Rubric explicitly says "real provider response". |
| **Android APK built, not installed**; signed with debug key | Deployment 4 marks | Windows build launched = enough for "install on one target". Say Android is "built, not installed" and "debug-signed, not Play-ready". |
| **MAUI click-throughs ⬜** (offline toggle, restart persistence, sign-in) | Strategy 15, Caching 15 | Rehearse once in the real window; they will ask you to do it live. |

Rule for the viva: **distinguish ✅ observed / 🧪 unit-tested / ⬜ not done**. You already do this in the docs; do it out loud too.

---

## 1. 30-second pitch

FixItHub keeps A1's roles and workflow. A2 adds: (1) Strategy+Decorator for reads (remote vs SQLite), (2) two cache layers on the server (IMemoryCache, Redis) plus a persistent per-user SQLite read cache on the client, (3) Docker Compose (API + PostgreSQL + Redis over HTTPS), (4) 109 tests, (5) a grounded RAG assistant on the server, (6) Azure/packaging docs. Server DB stays authoritative; client cache is only a convenience copy.

```
MAUI Blazor UI ─► IRequestReadService (Decorator: LoggingRequestReadService)
                     └► RequestReadService ─► fresh-cache check ─► selector ─► Remote | LocalSqlite strategy
                                                                      │ HTTPS + JWT
MAUI ─► HttpAssistantClient ───────────────────────────────────────► ASP.NET Core API ─► PostgreSQL (EF Core)
                                                                         ├─► IMemoryCache (categories)
                                                                         ├─► Redis (coordinator summary)
                                                                         └─► OpenAI (server-side key only)
```

Layers (unchanged rule: dependencies point inward): Domain ← Application (interfaces/DTOs/options) ← Infrastructure (EF, caches, OpenAI adapter) ← Api. `FixItHub.Client` = shared Razor components + client services (testable with bUnit outside MAUI). `MauiApp3` = MAUI host, pages, platform adapters, `MauiProgram.cs`.

---

## 2. Module 1 – Strategy & Decorator

**Files:** `FixItHub.Client/Services/RequestReads.cs` (everything), `SwitchableNetworkState.cs`, contracts in `FixItHub.Application/ClientReads.cs`, DI in `MauiApp3/MauiProgram.cs` ("Module 1" block).

**Flow of `RequestReadService.ListAsync` (know this by heart):**
1. Get signed-in user; none → `ReadAuthorizationException` (→ login flow).
2. If **not** forceRefresh **and** online **and** SQLite entry exists **and** `ExpiresAtUtc > now` → return it (source = LocalCache, not stale). *Strategy not invoked.*
3. `selector.Select()` → `network.IsOnline ? remote : local`.
4. Remote throws `RemoteReadException` (timeout/transport/5xx) → try local; if local has data → return it relabelled **OfflineStale**, `IsStale = true`, notice "server did not respond in time…". If no local data → rethrow (page shows error + Retry).
5. 401/403 → `ReadAuthorizationException`, **never** answered from cache.

**Likely questions**
- *Why Strategy?* Same `ReadResult<T>` contract, two interchangeable algorithms (HTTP vs SQLite). Adding a third (e.g. gRPC) = new class + DI line, no page changes (OCP).
- *Where is the selection logic?* `NetworkRequestStrategySelector` – not in Razor. Pages only see `IRequestReadService`.
- *Why Decorator and not logging inside the service?* SRP; `LoggingRequestReadService` wraps `IRequestReadService` and records operation / source / outcome / elapsed. It rethrows the original exception (`throw;`, stack preserved), logs `OperationCanceledException` as *Cancelled* and rethrows. Registered in `MauiProgram.cs`: `new LoggingRequestReadService(sp.GetRequiredService<RequestReadService>(), …)`.
- *Strategy vs Decorator difference?* Strategy swaps *what* does the work; decorator adds behaviour *around* the same interface without changing it.
- *How did you demo online/offline without changing the page?* `SwitchableNetworkState` wraps real `IConnectivity`; the `/diagnostics` toggle forces offline. Selector reads `INetworkState`, page doesn't know.
- *Why does a timeout fall back but 401 doesn't?* Timeout = availability problem → stale copy is useful and labelled. 401/403 = security problem → showing cached data would bypass the access-denied flow.
- *How do you distinguish timeout from user cancel?* `catch (OperationCanceledException) when (!ct.IsCancellationRequested)` – if the caller's token isn't cancelled, it was my linked timeout CTS (8 s, `ReadCacheOptions.RemoteTimeoutSeconds`).
- *Scoping per user?* Cache row id = `{ownerGuid}|{key}`; `OwnerUserId` indexed; every get/set takes `user.UserId`.
- *Offline filtered list never fetched?* `LocalSqliteRequestStrategy` falls back to filtering the saved unfiltered list locally.

---

## 3. Module 2 – Caching & invalidation

### Server
| Cache | Where | Key | TTL (default) | Why |
|---|---|---|---|---|
| Category catalogue | `IMemoryCache` in `CachedCategoryService` | `categories:active` / `categories:all` | **600 s** (`Cache:CategoryCatalogueSeconds`) | Rarely changes, per-instance is fine |
| Coordinator summary | Redis via `IDistributedCache` in `CachedReportReader` | `summary:coordinator:all` (scope = coordinator in key; endpoint is Coordinator-only) | **60 s** (`Cache:CoordinatorSummarySeconds`) | Aggregates fast-changing data, shared across API instances |

- Both are **decorators** over the real service (`ActivatorUtilities.CreateInstance<CachedCategoryService>` in `Program.cs`).
- Expiry checked against injected `TimeProvider` as well as native TTL → deterministic tests without sleeping.
- **Invalidation after commit:** `CachedCategoryService` calls inner (which commits) *then* invalidates. `InvalidatingRequestWorkflow` does the same for create/assign/start/addWork/cancel; `InvalidatingSyncService` for replayed offline ops (only when `outcome.Accepted`). If inner throws, invalidation is skipped (test: `A_failed_category_mutation_does_not_invalidate_the_cache`).
- **Redis down:** `CachedReportReader` catches, increments `redis.failure`, logs warning, reads DB. `AbortOnConnectFail=false` and 1.5 s timeouts so it doesn't hang. Invalidation failure is swallowed too (entry expires by TTL). `/health/ready` reports Redis as `Degraded`, not Unhealthy.
- **Evidence:** `GET /api/diagnostics/cache` counters (`categories.hit/miss/db`, `summary.*`, `redis.failure`). Observed: 3 reads → miss 1, hit 2, db 1.

**Questions**
- *Why IMemoryCache for one and Redis for the other?* Brief mandates it; reasoning: catalogue is tiny and invalidated by the same instance; summary should be shared/consistent across instances. Honest limit: with several API instances, IMemoryCache invalidation only clears **that** instance (others serve stale ≤ 10 min).
- *Why invalidate after commit, not before?* Before commit, a concurrent read could repopulate the cache with old data. After commit, the next read sees new data.
- *Cache stampede / race?* Not handled (no lock); acceptable for this scale; say so.
- *Why not cache per-user request lists on the server?* Authorization scope explosion; only data with one scope was cached.
- *What if Redis returns corrupted JSON?* Deserialize exception caught by the same `catch` → DB fallback.

### Client (SQLite `ReadCacheRow`)
Columns: `Id (PK = owner|key)`, `OwnerUserId`, `CacheKey`, `Payload`, `RetrievedAtUtc`, `ExpiresAtUtc`. Fresh window **60 s** (`ReadCache:FreshSeconds`). Keys: `requests:list:{search}|{status}|{category}|{priority}` (filters in key), `requests:detail:{id}`.
- **Fresh** → satisfies repeat online read. **Expired + online** → strategy called, row replaced. **Expired + offline** → shown, labelled stale with original timestamp. **Refresh button** → `forceRefresh: true` skips step 2.
- **Invalidation:** `ReadCacheInvalidator.InvalidateRequestAsync` removes all list keys + that detail (or all details) for the current user only.
- **Logout:** clears only that user's *read* rows. Drafts/pending operations are in `OfflineStore`'s owner-keyed queue (a **separate table**) and survive; next login by the same owner can sync them. Another user can't see them.
- *Why separate tables?* Read cache is disposable and expires; queue is user work that must never be silently lost.

---

## 4. Module 3 – Containers

**Files:** `docker-compose.yml`, `FixItHub.Api/Dockerfile`, `.env.example`, `.dockerignore`, `FixItHub.Api/appsettings.Docker.json`, `MauiApp3/Config/appsettings.*.json`, `certs/` (never committed: `.pfx`; public `.crt` used for trust).

- Services: `postgres:17-alpine` (volume `pgdata`, `pg_isready` healthcheck), `redis:7-alpine` (password, healthcheck, no persistence), `api` (`depends_on: service_healthy`, healthcheck on `https://localhost:8443/health/ready` with `--cacert`).
- Inside the network the API uses **service names**: `Host=postgres`, `redis:6379`. Host ports: 8443 API, 127.0.0.1:5433 PG, 127.0.0.1:6380 Redis (bound to localhost only).
- **Migrations + seed:** API runs `MigrateAsync()` + `SeedData.InitializeAsync` at start (`Database:MigrateOnStartup`, `Database:Seed`); `--migrate-only` flag for a one-off job (used in production so multiple instances don't race).
- **Persistence:** `docker compose down` keeps `pgdata`; `down -v` wipes. Observed 11 requests before/after restart.
- **HTTPS:** Kestrel reads PFX from `/certs` mounted read-only; password via env var. Client does **not** disable validation (`new HttpClientHandler()` default); you trust `fixithub.crt` in the Windows store. Android emulator uses `https://10.0.2.2:8443` (`Api:AndroidBaseUrl`) and the cert needs a SAN for that name/IP, or the cert must be installed on the device.
- **Env selection:** `FIXITHUB_ENVIRONMENT` env var → build-time `FixItHubEnvironment` metadata → Development; `FIXITHUB_API` overrides one run (`ClientEnvironment.cs`). No Razor change needed.

**Questions**
- *Why two healthcheck endpoints?* `/health/live` (no checks, process alive) vs `/health/ready` (DB + Redis). Redis `Degraded` still returns 200 because the app works without it.
- *Why `depends_on: service_healthy`, not just `depends_on`?* Plain depends_on only waits for container start, not readiness.
- *Where are secrets?* `.env` (git-ignored), placeholders in `.env.example`; JWT key must be ≥ 32 chars or API refuses to start (`Program.cs`).
- *Why can't the phone use `localhost`?* localhost is the device itself; use host LAN IP or `10.0.2.2` on the Android emulator.
- *Troubleshooting if the app can't connect:* wrong URL for platform → untrusted cert/SAN mismatch → firewall → container unhealthy (`docker compose logs api`).

---

## 5. Module 4 – Tests

109 tests, all pass (`./scripts/run-tests.ps1`, report `docs/TEST_REPORT.md`, mapping `docs/TEST_MAPPING.md`). Stack: xUnit, Moq, bUnit, `FakeTimeProvider`, SQLite temp/in-memory in place of PostgreSQL.
- **Time control:** advance `FakeTimeProvider` past TTL – no `Thread.Sleep`.
- **Restart simulation:** create a new `SqliteClientReadCache` on the same file.
- **"Never reaches provider":** `Mock<IChatCompletionProvider>` + `Times.Never`.
- **Component tests** (`ComponentTests.cs`): spinner → data, empty state, offline label, failed API → error + Retry, spinner stops, chat with citations, persisted history, retry doesn't duplicate (same `ClientMessageId`).

**Questions**
- *Mocked tests vs real integration?* Mocks are fast/deterministic; they can't prove Postgres/Redis/HTTPS work. That's why Compose demo + `/api/diagnostics/cache` counters exist.
- *What does a "meaningful assertion" look like in your suite?* e.g. `A_request_id_typed_by_the_user_…`: asserts response text **and** provider mock never called.
- *What isn't tested?* MAUI-host code (`OfflineStore` uses `Preferences`), real PG/Redis/OpenAI, HTTPS.
- *SQLite instead of PostgreSQL in tests – risk?* Provider differences (case sensitivity, GUID/DateTime handling). Mention it.

---

## 6. Module 5 – Grounded AI assistant (25 marks – know it cold)

**Files:** `Infrastructure/Assistant/{AssistantService, AssistantContextProvider, AssistantRepository, OpenAiChatProvider}.cs`, `Api/Controllers/AssistantController.cs`, `Application/Assistant.cs`, `Client/Services/{HttpAssistantClient, SafeMarkdown}.cs`, components `AssistantChat/ChatMessage/SourceList/ConversationList.razor`, page `MauiApp3/Pages/Assistant.razor` (`@page "/assistant"` + `"/assistant/{ConversationId:guid}"`, `[Authorize]`).

**`AskAsync` pipeline**
1. Validate: non-empty, ≤ 500 chars, `ClientMessageId` required.
2. `OwnedAsync` – conversation must belong to caller, else 404 (not-owned == missing, no existence leak).
3. **Idempotency:** same `ClientMessageId` with stored answer → return it, no provider call. Question already saved but no answer → reuse the question, don't duplicate.
4. **Save the question first** (`SaveChanges`) so it survives provider failure.
5. `contextProvider.BuildAsync(userId, role, question)` – retrieval.
6. If request GUID typed that user can't see → fixed "can't find a request…" message, **no context at all** sent. If zero items → "records insufficient", **provider not called**.
7. Build prompt: system prompt + last 4 turns (each ≤ 600 chars) + `<evidence id=… kind=…>` blocks + question; `MaxOutputTokens = 400`; 25 s linked timeout.
8. Provider fail → 503 "question was saved; retry"; timeout → 504. No invented answer.
9. `ValidateCitations`: regex `[request|work|category|kb:…]`; ids not in **this turn's** context are stripped; remaining are renumbered `[1] [2]`; **no valid citation → InsufficientMessage**. Persist answer with `SourcesJson`.

**Retrieval method (documented):** keyword scoring. Tokenise (≥3 chars, stop-words removed); score = +3 per term in title-ish text, +1 in body; "overview" phrases ("my requests", "status", "progress"…) give a baseline score so generic questions still retrieve. Sources: permitted requests (cap 200), their work notes, active categories, knowledge entries. Top **8** items, ≤ **900** chars each, ≤ **6000** chars total.

**Permission model:** permission filtering happens **inside the repository query** (`PermittedRequestsAsync(userId, role)`): Resident → own; Technician → assigned; Coordinator → all. A typed GUID goes through `FindPermittedRequestAsync` (same scope). Following a citation (`GET api/assistant/sources?id=`) re-resolves with the **current** permissions (`ResolveSourceAsync`), not at answer time.

**Prompt injection:** retrieved text wrapped as `<evidence>` and the system prompt says it's untrusted data. But the **real defence is architectural**: unauthorized data never enters the context; and citations are validated server-side. Even an obedient model can't leak another user's record or cite it. Seed has an injection note on request #6; tests prove it.

**Markdown safety:** `SafeMarkdown` (Markdig) → `DisableHtml()` (raw HTML escaped), images disabled, only `http(s)`/`mailto` links (control chars stripped before the check to catch `java\tscript:`), unsafe URL → `#`, `rel="noopener noreferrer nofollow"`.

**Provider:** official `OpenAI` .NET client behind `IChatCompletionProvider`; key/model/endpoint from server config (`Assistant__OpenAI__*`); `Temperature 0.2`. Client only calls `/api/assistant/...` with JWT. Optional `Endpoint` allows Azure OpenAI / compatible servers.

**Questions to expect**
- *Is this RAG or just a chatbot?* Retrieval → bounded context with ids → generation → citation validation. If nothing retrieved the model isn't even called.
- *Why keyword instead of embeddings?* Brief allows it; dataset is small; deterministic and testable; no vector store dependency. Limit: synonyms/paraphrase miss ("faucet" vs "tap"). Upgrade path: embeddings + pgvector, behind the same `IAssistantContextProvider`.
- *Semantic Kernel or OpenAI?* OpenAI client (brief accepts either). Reason: smaller surface, simpler to mock via my own interface.
- *Can a resident extract another's request by guessing a GUID?* No – same message for unknown and forbidden; provider never called.
- *What if the model cites a fake id?* Stripped; if nothing valid remains → "insufficient".
- *What if the model hallucinates facts but cites a valid id?* Can't fully prevent – I only validate citations, not claim truthfulness. Mitigations: low temperature, "answer only from evidence", short context. Say this honestly.
- *Why save the question before calling the provider?* So failure doesn't lose it; retry with same `ClientMessageId` doesn't duplicate.
- *Deleting a conversation?* Ownership check, then delete (messages go with it); other user gets 404.
- *Why store `SourcesJson` instead of a table?* Simple, snapshot of what was shown. Trade-off: not queryable/relational; titles can go stale (hence re-check on click).
- *Context size bound where?* `AssistantOptions` (question 500, items 8, per-item 900, total 6000, output 400 tokens, timeout 25 s, history 4 turns).
- *Responsive UI while waiting?* Async call; send button disabled and "thinking" indicator; question preserved on error.

---

## 7. Module 6 – Deployment & packaging

- `docs/DEPLOYMENT_AZURE.md`: App Service (container) or Container Apps + Azure Database for PostgreSQL + Azure Cache for Redis; secrets via app settings / Key Vault; `Database__MigrateOnStartup=false` and run `--migrate-only` as a job; health probe `/health/ready`; client selects the endpoint via `Config/appsettings.Production.json` / `FIXITHUB_API`.
- `docs/PACKAGING.md`, `dist/`: `FixItHub-windows-x64-Docker-Release.zip` (built **and launched**), `FixItHub-android-Docker-Release-debugsigned.apk` (built, **not installed**, debug-signed).
- Distinguish: *build succeeded* ≠ *installed on a device*.
- *Why `Https:Redirect=false` in Docker?* Container listens only on HTTPS; redirect logic is for HTTP+HTTPS setups. `UseForwardedHeaders` handles TLS termination by Azure's front end.
- *Windows needs?* .NET 10 SDK + MAUI workload, Windows 10 SDK; unpackaged vs MSIX signing requirement – check what you actually did in `PACKAGING.md` before the viva.

---

## 8. "Why did you…?" design questions

| Question | Answer |
|---|---|
| Why is `FixItHub.Client` a separate project? | Shared Razor components + client services testable with bUnit outside the MAUI native host (brief requirement). |
| Where is DI composed? | Client: `MauiProgram.cs`. Server: `Api/Program.cs`. UI never news up providers. |
| How do decorators coexist with DI? | Concrete inner registered, interface registered via factory that wraps it (`ActivatorUtilities.CreateInstance` / explicit `new`). |
| Why Singleton on client, Scoped on server? | MAUI has one user/process; cache/log/selector are stateless or thread-safe. Server uses DbContext (Scoped); caches/invalidator/metrics are Singleton (shared state). |
| Thread safety of `InMemoryOperationLog`? | `lock(gate)`, bounded to 200 entries. |
| How do offline sync and the read cache interact? | Independent: writes while offline go to the queue (A1), replayed with idempotency by `OperationId`; after success, read cache invalidated. |
| What did you migrate from A1? | SQL Server → PostgreSQL (Npgsql); new migration for Conversation/ChatMessage/KnowledgeEntry; seeding adds 8+ KB entries, 10 requests, work notes, injection example. |
| What would you improve? | Real Azure deployment evidence, Redis-backed distributed invalidation for IMemoryCache across instances, embeddings retrieval, rate limiting on the assistant endpoint, proper signing for Android, token-bucket/back-off retries, hallucination evaluation set. |

---

## 9. Live demo script (10 min) – rehearse it

1. `docker compose ps` → 3 healthy; open `https://localhost:8443/health/ready` (no `-k`, no warning).
2. Run Windows build; log in `resident1@fixithub.local` / `Pass123!` → *My requests* → badge **Remote**.
3. `/diagnostics` → Simulate offline → back to list → **Offline/Stale** + timestamp; open a previously viewed detail; switch online → **Remote**; press **Refresh**. Show the read log (op / source / outcome / ms).
4. Assistant: *status of my leaking kitchen tap* (grounded + citations; click a source) → *can I cancel after a technician is assigned?* (kb) → *warranty on stadium roof* (insufficient) → `request a0000000-0000-0000-0000-000000000005` (denied). Show Markdown; reopen conversation from list after app restart.
5. Coordinator: Reports → create request as resident → Reports changes; `GET /api/diagnostics/cache`; `docker compose stop redis` → Reports still loads, `redis.failure` ↑; start redis.
6. `docker compose down && up -d` → data still there.
7. `./scripts/run-tests.ps1` → 109 pass; open `docs/TEST_MAPPING.md`.
8. Be ready to open: `RequestReads.cs`, `AssistantService.cs`, `AssistantContextProvider.cs`, `ServerCaching.cs`, `MauiProgram.cs`, `Program.cs`.

---

## 10. Drill – answer aloud without notes

1. Draw the read path from a Razor page to SQLite/HTTP. Where does the decorator sit?
2. A resident types another resident's GUID. List every place that blocks it.
3. Redis dies mid-demo. What does the user see, what does the log/metric say, and what does `/health/ready` return?
4. The user logs out with an unsynced draft. What is deleted, what is kept, who can see it?
5. Why can't the same `ClientMessageId` produce two answers?
6. Show where the OpenAI key lives and prove the APK doesn't contain it.
7. TTLs: 600 s / 60 s / 60 s / 8 s timeout / 25 s AI timeout – which is which and why?
8. What does "Degraded" mean vs "Unhealthy" here, and why did you choose it?
9. Name two things your tests do **not** prove.
10. Which demo scenarios were observed vs only unit-tested vs not done?
