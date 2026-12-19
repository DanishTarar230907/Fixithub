# FixItHub – Notes for EVERY topic in the code

Format per topic: **What** it is → **Where** (file) → **How it works** → **Why** → **Viva questions**.
Paths are relative to the solution folder. Short revision sheet: `VIVA_NOTES.md`. Long guide: `VIVA_STUDY_GUIDE.md`.

## Contents
1. Solution & project structure
2. Domain layer
3. Application layer
4. Infrastructure layer (DbContext, repositories, services, seed, migrations)
5. API layer (Program.cs, controllers, middleware)
6. Authentication & authorization (server)
7. Client startup & DI (MauiProgram)
8. Client auth (TokenStore, handler, state provider)
9. Client pages (one section per page)
10. Client components
11. Offline storage & sync (client)
12. Sync endpoint (server idempotency)
13. Native MAUI integration (About page, platform services)
14. EF Core concepts used
15. C# / .NET language features used
16. Blazor concepts used
17. SOLID mapping
18. Patterns used
19. Testing
20. Configuration, secrets, run & deploy
21. Security summary
22. Known limitations (admit them)

---

## 1. Solution & project structure
| Project | Type | References |
|---|---|---|
| `FixItHub.Domain` | class library | Identity.Stores package only |
| `FixItHub.Application` | class library | Domain |
| `FixItHub.Infrastructure` | class library | Application, Domain, EF Core SqlServer, Identity EF |
| `FixItHub.Api` | ASP.NET Core Web API | Domain, Application, Infrastructure, JwtBearer |
| `MauiApp3` | MAUI Blazor Hybrid client | Application, Domain (NOT Infrastructure), sqlite-net-pcl |
| `FixItHub.Tests` | xUnit | all server projects + 3 client files compiled in |

- **Dependency rule:** arrows point inward; Domain depends on nothing app-specific.
- **Why client references Application/Domain:** share DTOs + enums so contracts can't drift; entities with secrets (hashes) never leave the server because API returns DTOs.
- **Q: Why not reference Infrastructure from the client?** The client must not know about EF/SQL Server; it only talks HTTP.

## 2. Domain layer (`FixItHub.Domain/Models.cs`)
**Enums:** `UserRole` (Coordinator, Technician, Resident), `RequestStatus` (Submitted, Assigned, InProgress, Completed, Cancelled), `Priority` (Low, Normal, High), `SyncStatus`.

**Entities**
- `ApplicationUser : IdentityUser<Guid>` – adds `DisplayName`, `Role`, optional `TechnicianProfile`. Constructor sets `Id = Guid.NewGuid()`. Inherited: Email, UserName, PhoneNumber, PasswordHash, lockout fields, security stamp.
- `TechnicianProfile` – PK/FK `UserId` (1:1 with user). `IsAvailable` + skills collection.
- `ServiceCategory` – Name (unique), Description, IsActive; has requests + technician links.
- `TechnicianCategory` – **explicit join entity**; composite key (TechnicianId, CategoryId).
- `MaintenanceRequest` – ResidentId, TechnicianId?, CategoryId, Title, Description, Location, Priority, Status, SubmittedAtUtc, CompletedAtUtc?, CompletionSummary?, WorkUpdates.
- `WorkUpdate` – RequestId, AuthorId, Note, MinutesSpent, CreatedAtUtc.
- `RefreshToken` – UserId, **TokenHash**, ExpiresAtUtc, RevokedAtUtc?.
- `ProcessedOperation` – OperationId (PK), OwnerUserId, OperationType, ResultJson, ProcessedAtUtc.

**Rule:** `RequestRules.CanTransition(from,to)` – switch expression with tuple pattern; only Submitted→Assigned/Cancelled, Assigned→InProgress, InProgress→Completed are true.

**Why GUID keys?** Client can generate ids offline (OperationId), no collisions, hard to guess.
**Why `sealed`?** Not designed for inheritance; clarity.
**Why UTC dates?** No timezone ambiguity; convert to local only for display.
**Q: Why are rules in Domain?** Reusable, testable without DB/UI (`UnitTest1`).

## 3. Application layer (`FixItHub.Application`)
**`Contracts.cs`** contains:
- **Request/response DTOs** (records): `RegisterRequest`, `LoginRequest`, `TokenResponse`, `RefreshRequest`, `CategoryDto`, `TechnicianDto`, `RequestSummaryDto`, `RequestDetailDto`, `WorkUpdateDto`, `CreateRequest`, `AssignRequest`, `WorkNoteRequest`, `ReportDto`, `CategoryInput`, `TechnicianCreateRequest`, `TechnicianUpdateRequest`, `OperationEnvelope`, `QueuedWorkNote`, `ReplayOutcome`.
- **Use-case interfaces:** `IAuthService`, `IRequestReader` (queries), `IRequestWorkflow` (commands), `ICategoryService`, `ITechnicianService`, `IReportReader`, `ISyncService`.
- **Repository interfaces:** `IRequestRepository`, `ICategoryRepository`, `ITechnicianRepository`, `IRefreshTokenRepository`, `IProcessedOperationRepository`.
- **`IUnitOfWork`:** `SaveChangesAsync`, `ExecuteInTransactionAsync`.

**`ServiceErrors.cs`:** `AppException(message, statusCode=400)` – business errors carrying the HTTP status.

**Why records?** Immutable, value equality, concise. Some (`RegisterRequest`, `CreateRequest`, `LoginRequest`) have settable properties because Blazor forms/JSON binding need them.
**Why Application has no EF?** It describes *what* the system does; Infrastructure decides *how*.

## 4. Infrastructure layer

### 4.1 `FixItHubDbContext`
- `IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>` + implements `IUnitOfWork`.
- DbSets: TechnicianProfiles, Categories, TechnicianCategories, Requests, WorkUpdates, RefreshTokens, ProcessedOperations (Users/Roles from Identity).
- `OnModelCreating`: `base.OnModelCreating` (Identity tables); unique index on category Name; composite key on TechnicianCategory; 1:1 user↔profile; all FK `DeleteBehavior.Restrict`; ProcessedOperation PK = OperationId.
- `ExecuteInTransactionAsync(work)`: begins DB transaction, runs delegate, commits; exception ⇒ dispose ⇒ rollback.
- **Q: Why Restrict?** Prevent accidental cascade deletion of history.

### 4.2 Repositories (`Repositories/Repositories.cs`)
- **RequestRepository**: `ListAsync` (role filter + search/status/category/priority + projection to DTO, newest first), `GetDetailAsync` (Include/ThenInclude + split query, ownership check → null), `FindAsync` (tracked), `AddAsync`, `AddWorkUpdateAsync`, `BuildReportAsync` (GroupBy counts + SumAsync).
- **CategoryRepository**: list (activeOnly), find, `NameExistsAsync` (case-insensitive, optionally excluding an id), `HasRequestsAsync`, `ExistingIdsAsync`, add/remove.
- **TechnicianRepository**: `SearchAsync(search, categoryId, available)` projecting `TechnicianDto`; `FindAsync` (tracked, with user + skills); `IsEligibleAsync` (available + Technician role + has skill); `HasRequestsAsync`.
- **RefreshTokenRepository**, **ProcessedOperationRepository**.
- Rule: **repositories never call SaveChanges.**

### 4.3 Services
- **`RequestService`** (`IRequestReader`+`IRequestWorkflow`): list/get delegate to repo; `CreateAsync` (validate, active category, set server-side fields); `AssignAsync` (status 409, eligibility 400); `StartAsync`/`CancelAsync` via `TransitionAsync` (404 → 403 → 409); `AddWorkAsync` (400 → 404 → 403 → 409 → add update → optional completion → one save).
- **`ReportService`** → `IRequestRepository.BuildReportAsync`.
- **`CategoryService`**: create/update (unique, non-empty, case-insensitive), delete (409 if used).
- **`TechnicianService`**: search; create (UserManager.CreateAsync + role + profile + skills in one transaction); update (name, phone, availability, skills diff); delete (409 if history; removes tokens, skills, profile, user in one transaction).
- **`SyncService`**: see §12.

### 4.4 Seed (`SeedData.cs`)
Creates Identity roles, 6 users (Pass123!), 2 technician profiles, 3 categories, 5 skills, 10 requests across all statuses, 5 work updates. **Idempotent** (checks before inserting; requests only if table empty). Runs at API startup after `MigrateAsync`.

### 4.5 Migrations
- `InitialCreate` – original schema (Users, Categories, TechnicianCategories, Requests, WorkUpdates, RefreshTokens, ProcessedOperations).
- `AdoptIdentityAndTechnicianProfile` – renames Users→AspNetUsers, adds Identity columns/tables, creates TechnicianProfiles, **hand-written data steps** (normalized email/username, security stamps, roles, user-role links, copy IsAvailable → profiles), re-points TechnicianCategories FK to profiles.
- `DesignTimeDbContextFactory` – lets `dotnet ef` run without starting the API; env var `FIXITHUB_CONNECTION` overrides target.
- Commands: `dotnet ef migrations add Name --project FixItHub.Infrastructure`, `dotnet ef database update --project FixItHub.Infrastructure`.
- **Q: What is the model snapshot?** File EF uses to diff the model for the next migration.

## 5. API layer (`FixItHub.Api`)

### 5.1 `Program.cs` (composition root) – in order
1. Read `Jwt:Key`; refuse to start if missing or < 32 chars.
2. `AddDbContext` (SQL Server; connection string from config, default LocalDB).
3. Register `IUnitOfWork`, Identity core (+roles + EF stores, password/lockout options), repositories, services.
4. `AddAuthentication().AddJwtBearer(...)` validating signature + lifetime (30 s skew).
5. `AddAuthorization`, `AddControllers`, `AddOpenApi`.
6. Startup scope: `MigrateAsync()` then `SeedData.InitializeAsync`.
7. Pipeline: HTTPS redirect → Authentication → Authorization → **exception middleware** (`AppException` → status + `{error}`) → controllers.

### 5.2 Controllers (all thin: HTTP ↔ service call)
| Controller | Route | Access | Actions |
|---|---|---|---|
| `AuthController` | `api/auth` | anonymous (logout needs token) | register, login, refresh, logout |
| `RequestsController` | `api/requests` | authenticated; per-action roles | GET list (filters), GET {id}, POST create (Resident), POST {id}/assign (Coordinator), /start (Technician), /work (Technician), /cancel (Resident) |
| `CategoriesController` | `api/categories` | any signed-in | GET active categories |
| `ManagementController` | `api/management` | Coordinator | categories CRUD, technicians CRUD + search, reports |
| `SyncController` | `api/sync/operations` | authenticated | POST replay |

- User id and role come from the **JWT claims** (`ClaimTypes.NameIdentifier`, `ClaimTypes.Role`), never from the request body.
- `[ApiController]` gives automatic model validation + JSON binding.
- Status codes: 200/204 success, 400, 401, 403, 404, 409.

## 6. Authentication & authorization (server)
- **`AuthService`** (`UserManager`, `IRefreshTokenRepository`, `IUnitOfWork`, `IConfiguration`).
  - Register: unique email → create user as **Resident** → add Identity role → issue tokens.
  - Login: find by email → lockout check → `CheckPasswordAsync`; failure increments access-failed (if lockout enabled); same "Invalid credentials" for unknown email and wrong password (no user enumeration).
  - Refresh: hash input → find → reject missing/revoked/expired → revoke old → issue new (**rotation**).
  - Logout: revoke token.
  - `IssueAsync`: JWT HS256, 15 min, claims sub/NameIdentifier/Role/Name; refresh = 48 random bytes Base64, 14 days, **SHA-256 hash stored**.
- **Authorization layers:** (1) `[Authorize]`/roles on endpoints, (2) ownership checks in `RequestService`, (3) eligibility/transition rules.
- **Q: JWT vs session cookie?** Stateless, works for mobile/desktop clients, no server session store.
- **Q: Why short access token?** Limits damage if stolen; refresh token renews it.
- **Q: What is Role claim used for?** `[Authorize(Roles=…)]` reads `ClaimTypes.Role`.

## 7. Client startup & DI (`MauiProgram.cs`)
Registrations: `AddMauiBlazorWebView`, `AddAuthorizationCore`, singletons `OfflineStore`, `OfflineSyncService`, `CategoryCache`, `Uri apiBaseAddress` (env `FIXITHUB_API`, default `http://localhost:5219/`), `TokenStore`, `FixItHubAuthenticationStateProvider` (also as `AuthenticationStateProvider`), `IConnectivity`, `IPlatformInfoService`, `INativeNavigation`, transient `AboutPage`, and the **`HttpClient`** built with `ApiAuthenticationHandler` + `HttpClientHandler`.
- **Why singleton?** One user/device, shared state (tokens, SQLite connection, one HttpClient).
- `App.xaml.cs` → `Window(new AppShell())`; `AppShell` → `MainPage` (BlazorWebView hosting `Main.razor`) + route `about`.
- `wwwroot/index.html` host page (loads bootstrap + app.css + `blazor.webview.js`, `<div id="app">`).
- `Main.razor`: `CascadingAuthenticationState` + `Router` + `AuthorizeRouteView` (NotAuthorized: signed in → `Unauthorized` page, else `RedirectToLogin`); NotFound page.

## 8. Client auth pieces
- **`TokenStore`** (`ITokenStore`): saves access token, refresh token and user JSON in **`SecureStorage`**; `SemaphoreSlim` gate; `Changed` event; `GetAsync` clears on corrupt data.
- **`ApiAuthenticationHandler`** (DelegatingHandler) – full algorithm:
  1. Attach Bearer. 2. Send. 3. If 401 and not `/api/auth/*` and no `X-FixItHub-Retry` header → 4. wait on `refreshGate`. 5. If another call already refreshed (token changed) → just replay. 6. No refresh token → clear session. 7. POST `api/auth/refresh` with a **separate HttpClient**. 8. Fail → `ClearAsync` (user returns to login). 9. Success → save, **clone** request, add retry header, replay once.
- **`FixItHubAuthenticationStateProvider`**: claims from saved token; treats expired access token as signed in if a refresh token exists; `NotifyChanged` on `TokenStore.Changed`.
- **`RedirectToLogin`**: navigates to `/login?returnUrl=…`; **`Login`** only accepts return URLs starting with `/` and not `//` (open-redirect protection).
- **`ApiErrors`**: `DescribeAsync` (extract `error/detail/title` from body, else status text), `Describe(ex)` (friendly offline/JSON messages), `IsOffline(ex)` (HttpRequestException without status or TaskCanceled).

## 9. Client pages
| Page / route | Access | What it does |
|---|---|---|
| `Login` `/login` | public | `EditForm` + DataAnnotations; POST login; save tokens; refresh category cache; redirect (returnUrl or dashboard); demo-fill buttons; 401 → "Invalid email or password" |
| `Register` `/register` | public | validated form (≥8 chars + digit, confirm match); POST register; signs in as Resident |
| `Unauthorized` `/unauthorized` | any | access-denied card |
| `Dashboard` `/`, `/dashboard` | authenticated | greeting, role blurb, counts per status (one-way binding), pending sync count, recent requests; coordinator also loads report; error handling |
| `Requests` `/resident/requests`, `/technician/requests`, `/coordinator/requests` | authenticated (API filters by role) | search + status + priority → **API query params**, 300 ms debounce, cancel stale; caches list in SQLite; offline fallback with banner + last-synchronized; `RequestCard` list; empty/no-match states |
| `NewRequest` `/resident/requests/new` | Resident | validated form; loads categories (cached copy when offline); POST; **offline → queue `ResidentRequestDraft` as Pending** with warning text |
| `RequestDetails` `/requests/{id:guid}`, `/technician/requests/{id:guid}` | authenticated | detail + `WorkUpdateList`; Coordinator: `TechnicianPicker` (API-filtered eligible technicians) + Assign; Technician: Start, add note/minutes, "complete" checkbox + summary (validated); offline note → queue `TechnicianWorkNote`; Resident: Cancel with `ConfirmDialog` |
| `Categories` `/coordinator/categories` | Coordinator | list/add/edit/delete, active toggle, `ConfirmDialog` on delete, API errors shown (e.g. 409 in use) |
| `Technicians` `/coordinator/technicians` | Coordinator | list with debounced API search + skill + availability filters; add/edit (skills as chips, availability), quick availability toggle, delete with confirm (409 handled) |
| `Reports` `/coordinator/reports` | Coordinator | stat cards + `Bar` charts: by status, by category, completed per technician, total minutes |
| `Sync` `/sync` | authenticated | `SyncStatusBadge`, queue history table (status, retries, error, preserved text), Sync Now |

Common patterns in pages: `Loading` flag + `LoadingSpinner`; `Busy` flag disables buttons; `try/catch/finally`; errors via `AlertBox`; `ApiErrors` for messages; `[Authorize(Roles=…)]` attribute; `@inject` for services.

## 10. Client components (`Components/`)
| Component | Parameters / callbacks | Purpose |
|---|---|---|
| `AlertBox` | `Message`, `Type` (success/warning/danger/info), `OnDismiss` | feedback banner |
| `ConfirmDialog` | `Visible`, `Title`, `Message`, `ConfirmText`, `CancelText`, `Danger`, `OnConfirmed`, `OnCancelled` | delete/cancel confirmation (click outside = cancel) |
| `RequestCard` | `Request` (DTO), `OpenDetails` (`EventCallback<Guid>`) | summary card, keyboard accessible |
| `TechnicianPicker` | `Technicians`, `SelectedId`, `OnSelected` (`EventCallback<Guid>`) | eligible technician dropdown |
| `WorkUpdateList` | `Updates`, `TotalMinutes` | ordered history + total, reused |
| `SyncStatusBadge` | `PendingCount`, `LastSynchronized`, `Busy`, `OnSyncNow` | pending count, last sync, Sync Now |
| `LoadingSpinner` | `IsLoading`, `Rows` | skeleton placeholders |
| `EmptyState`, `StatusBadge`, `PriorityBadge`, `Bar`, `RedirectToLogin` | – | helpers |
| `UiHelpers` (static) | – | status/priority CSS classes, labels, "time ago" |
- **Parent→child:** `[Parameter]`. **Child→parent:** `EventCallback`. (Q: why EventCallback not Action? It triggers re-render of the parent automatically.)
- `Layout/MainLayout.razor`: `AuthorizeView`; role-based sidebar; burger menu for small widths (`fx-scrim`, responsive CSS in `app.css`); avatar initials; **Logout** = POST logout (revoke) + clear tokens + go to login; About link; refreshes category cache at start.

## 11. Offline storage & sync (client)
- **`OfflineStore`** (sqlite-net, file `fixithub.db3` in `FileSystem.AppDataDirectory`): tables `CachedRequest`, `SyncQueueItem`, `CachedCategory`. Methods: `RequestsAsync(user)`, `PendingAsync(user)` (Pending **+ Failed**), `HistoryAsync(user)`, `SaveRequestAsync`, `EnqueueAsync`, `MarkAsync`, `SaveCategoriesAsync`, `CategoriesAsync`, `LastCachedAsync`, `GetLastSync/MarkSynchronized` (Preferences per user), `ClearUserAsync`.
- **User isolation:** `OwnerUserId` on every row and in every query + per-user preference key.
- **`CategoryCache`**: after login/app start fetches categories into SQLite (silent on failure) so drafts work offline.
- **`OfflineSyncService.SyncAsync`**: gets session user → loads that user's pending/failed → oldest first → POST envelope. 2xx → Synced; 409 → Conflict (`RetryCount++`, `LastError` = server body, payload kept); other → Failed; network error → Failed + stop. Records last-sync time.
- **Statuses:** Pending (new) · Synced (server acknowledged) · Failed (retryable) · Conflict (needs human review; not retried).
- **Offline rules:** only drafts + technician notes queue; assignments/cancel/status/category edits need the server.
- **Debounce helper** `Debouncer`: cancel previous CTS, delay, run; swallows cancellation of superseded calls.
- **Q: How do you know you're offline?** HttpClient throws `HttpRequestException` (no status) / `TaskCanceledException`.
- **Q: Where's the "never show unsynced as confirmed" rule?** Drafts live only in the queue, UI says "saved on this device… not yet confirmed".

## 12. Sync endpoint (server) – `SyncController` → `SyncService`
Algorithm:
1. `owner` = user id from JWT.
2. Lookup `ProcessedOperation` by OperationId → same owner: return stored result (idempotent) · other owner: 409.
3. If `TechnicianWorkNote`: request must exist, belong to this technician and be `InProgress`; else **409 stale** (payload echoed back).
4. In **one transaction**: run the real workflow (`CreateAsync` / `AddWorkAsync` – all rules re-applied), save `ProcessedOperation` (PK = OperationId).
5. Return result JSON.
- `ReplayOutcome(Accepted, Body)`; controller maps to `Ok` / `Conflict`.
- Payload field `requestId` read case-insensitively (client sends both spellings).
- **Q: What if the response is lost?** Client retries same OperationId → step 2 returns the saved result; nothing duplicated.
- **Q: Why transaction?** Crash between change and record would allow a duplicate on retry.

## 13. Native MAUI integration
- `AboutPage.xaml(.cs)` – native `ContentPage`; `OnPlatform` for padding/title colour (WinUI/Android/iOS); shows app, version, platform, OS, device, **network** (from `IConnectivity`), API address, data folder; buttons: Check API, Refresh, **Back to app**.
- `IPlatformInfoService`/`PlatformInfoService` – wraps `IConnectivity`, `DeviceInfo`, `AppInfo`, `FileSystem` (injected, testable).
- `INativeNavigation`/`ShellNativeNavigation` – `Shell.Current.GoToAsync("about")` on the main thread; route registered in `AppShell`.
- Other native APIs used: `SecureStorage`, `FileSystem.AppDataDirectory`, `Preferences`.
- Platform folders (`Platforms/Windows|Android|iOS|MacCatalyst`): entry points per OS. Demo target = Windows.

## 14. EF Core concepts used (be able to define each)
Code-First · DbContext/DbSet · Migrations · Fluent API (`HasKey`, `HasIndex`, `HasOne/WithMany`, `OnDelete`) · explicit join entity · composite key · unique index · `AsNoTracking` · projection (`Select`) · `Include/ThenInclude` · `AsSplitQuery` · LINQ `GroupBy/Sum/Any/Contains` translated to SQL · change tracker · `SaveChangesAsync` = transaction · explicit transaction (`BeginTransactionAsync`) · design-time factory · `MigrateAsync` at startup · SQLite provider for tests · Identity stores.
- **N+1:** 1 query + N per-row queries; avoided via projection/Include.
- **Tracking vs no-tracking:** tracking needed when you modify entities (Find methods); not for read lists.

## 15. C# / .NET features used
`async/await` + `CancellationToken` · primary constructors (`class X(Dep d)`) · records · `sealed` · switch expressions/pattern matching (`is not (A or B)`) · nullable reference types · collection expressions `[]` · `required`/init-style DTOs · LINQ · `using` declarations · local `static` helpers · expression-bodied members · `Guid`/`DateTime.UtcNow` · generics (`ExecuteInTransactionAsync<T>`, `GetFromJsonAsync<T>`) · `System.Text.Json` (`JsonElement`, `JsonSerializerOptions.Web`) · `SemaphoreSlim` · events (`Changed`) · DelegatingHandler.

## 16. Blazor concepts used
Components & parameters · `EventCallback` · cascading auth state · `@page` + route constraints (`{Id:guid}`) · multiple `@page` per component · `[SupplyParameterFromQuery]` (returnUrl) · `@inject` · `@bind`, `@bind:event="oninput"`, `@oninput`/`@onchange` handlers · `EditForm`, `InputText`, `InputCheckbox`, `DataAnnotationsValidator`, `ValidationMessage` · custom validation attribute (`NotEmptyGuid`) + `IValidatableObject` · lifecycle (`OnInitializedAsync`, `OnParametersSetAsync`) · `IDisposable` (`Debouncer`) · `StateHasChanged` / `InvokeAsync` · `AuthorizeView`, `AuthorizeRouteView` · `RenderFragment` (`ChildContent`) · conditional rendering/`@foreach`.

## 17. SOLID mapping
- **SRP:** each service/repository/store has one reason to change (see §4, §8, §11).
- **OCP:** `RequestsController → IRequestReader`; add implementations without editing consumers.
- **LSP:** all implementations honour the interface contract (null for not-found/not-owned; same DTOs; `ITokenStore` fake in tests).
- **ISP:** reader vs workflow vs category/technician/sync/report interfaces; read-only consumers don't see write methods.
- **DIP:** high-level code depends on abstractions; DI container wires concretes in Program.cs/MauiProgram.cs.

## 18. Patterns used
Layered/Clean-style architecture · Repository · Unit of Work · DTO · Dependency Injection · Delegating handler (chain of responsibility) · Mediator-free service layer · Idempotent receiver (ProcessedOperation) · Outbox-style offline queue · Token rotation · Debounce · Cache-aside (SQLite cache) · Composition root.

## 19. Testing (`FixItHub.Tests`, 21 tests)
- `UnitTest1` – transition rules.
- `SeedDataTests` – counts, idempotent re-run.
- `TokenRefreshTests` – refresh once + replay; 10 concurrent calls → 1 refresh; failed refresh clears session; failed login not retried (fake `ITokenStore`, fake HTTP handlers).
- `SyncControllerTests` – real controller + real services + in-memory SQLite: duplicate replay, other-user id, valid note, stale note, wrong technician, replay of completing note, id spelling.
- `ServiceTests` – Identity seed, category delete rule, unique name, eligibility, technician search filters, skills update, debouncer.
- Run: `dotnet test FixItHub.Tests`.

## 20. Configuration, secrets, run
- Prereqs: .NET 10 SDK, MAUI workload, SQL Server (SQLEXPRESS/LocalDB), VS with MAUI.
- Secrets: `dotnet user-secrets set "Jwt:Key" "<32+ chars>" --project FixItHub.Api` (never committed; `.env.example` shows the shape).
- Connection string: `appsettings.json` (`Default`), overridable by env var `ConnectionStrings__Default`.
- Run order: migrate (automatic on API start) → start `FixItHub.Api` (`http://localhost:5219`) → run MAUI Windows target. Android emulator: use `http://10.0.2.2:5219` via `FIXITHUB_API`.
- Seed logins: `coordinator@`, `tech1@`, `tech2@`, `resident1-3@fixithub.local`, password `Pass123!`.

## 21. Security summary
Hashed passwords (PBKDF2) · hashed refresh tokens (SHA-256) · rotation + revocation · short JWT · SecureStorage · role + ownership checks server-side · registration can't pick role · lockout · no tokens/secrets in source or logs · JWT key from user-secrets · DTOs hide entities · return-URL validation · same error for unknown email/wrong password · 404 for others' records · parameterized queries (EF) → no SQL injection · HTML encoded by Razor → no XSS by default · per-user partitioned offline data.

## 22. Known limitations (say them yourself)
Identity core only (no SignInManager/2FA/e-mail confirm) · `Role` stored as enum and as Identity role · AuthService lives in API project · most client services are concrete classes · LIKE search (no full-text) · manual sync only, no back-off · `Categories.razor` still posts leftover empty `technicianCategories/requests` arrays (ignored by the API; harmless but unnecessary) · reports have no date range · no paging on lists · Android/iOS targets configured but demonstrated on Windows.

---
### How to use this
Read a section, close the file, explain it aloud in 30 seconds, then check yourself. Send me any section name and I'll quiz you on it.
