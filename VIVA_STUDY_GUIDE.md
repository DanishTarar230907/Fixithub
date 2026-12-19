# FixItHub – Viva Study Guide

Everything here is taken from YOUR actual code (not generic theory). File paths are relative to the solution folder `MauiApp3/`.
Send me the examiner-style questions afterwards and I'll quiz you / check your answers.

---

## 0. What changed since the first version of this guide (gaps now closed) + what is still honest-to-admit

**Closed (code now matches the brief):**

| Brief item | Now implemented as |
|---|---|
| ASP.NET Core Identity | `ApplicationUser : IdentityUser<Guid>`; `FixItHubDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>` (tables `AspNetUsers`, `AspNetRoles`, `AspNetUserRoles`...). `Program.cs` calls `AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<FixItHubDbContext>()`. `AuthService` uses `UserManager` (`CreateAsync`, `CheckPasswordAsync`, `AddToRoleAsync`, lockout: 5 failed attempts = 5 min). Password rules: min 8 + a digit. The `Role` enum is kept on the user too (used in the JWT claim + queries) and the Identity role row is also assigned. |
| `TechnicianProfile` | `TechnicianProfile` (PK = `UserId`, 1:1 with the technician user) holds `IsAvailable` and the skills; `TechnicianCategory` is the explicit join between `TechnicianProfile` and `ServiceCategory` (composite PK = unique pair). Display name/phone live on the Identity user. |
| Repository + Unit of Work | Interfaces in Application, implementations in `Infrastructure/Repositories/Repositories.cs`: `IRequestRepository`, `ICategoryRepository`, `ITechnicianRepository`, `IRefreshTokenRepository`, `IProcessedOperationRepository`. Repositories never call `SaveChanges`; `IUnitOfWork` (implemented by the DbContext) does, plus `ExecuteInTransactionAsync` for multi-step workflows. |
| Logic in controllers | `ManagementController`, `CategoriesController`, `SyncController` are now thin; rules moved to `CategoryService`, `TechnicianService`, `ReportService`, `SyncService` (in `Infrastructure`, behind interfaces in `Application`). Controllers no longer touch `DbContext`. |
| Initial + relationship migrations | `20261127013230_InitialCreate` and `20261202020748_AdoptIdentityAndTechnicianProfile` (hand-edited data migration: old users become Identity users/roles, availability moves to `TechnicianProfiles`, password hashes stay valid). Tested on a copy of the real DB. |
| API-side search + debounce | Requests page sends `search/status/priority` to the API; Technicians page sends `search/categoryId/available`. Both use `Services/Debouncer.cs`: 300 ms delay, a newer keystroke cancels the older request, and stale responses are ignored (`ct.IsCancellationRequested`). Offline cache is the only place filtering is done locally. |
| Native About page + connectivity | `AboutPage.xaml(.cs)` (native MAUI `ContentPage`, `OnPlatform` styling), `IPlatformInfoService` (wraps `IConnectivity`, `DeviceInfo`, `AppInfo`), `INativeNavigation` -> `Shell.Current.GoToAsync("about")`; "Back to app" returns to the Blazor view. Link in the sidebar ("About & diagnostics"). |
| Retry Failed items | `OfflineStore.PendingAsync` returns `Pending` **and** `Failed`, so Sync Now retries failures; `Conflict` items are intentionally not retried (kept for review). |
| Last synchronized persisted | `OfflineStore.GetLastSync/MarkSynchronized` use MAUI `Preferences`, key `fixithub.lastsync.{userId}` (per user, survives restart). Shown on the Sync page and in the offline banner of the Requests page. |
| Sync atomicity (bonus) | `SyncService` runs the business change **and** the `ProcessedOperation` insert inside `ExecuteInTransactionAsync`, so a crash can't leave a change applied without its idempotency record. |
| Template leftovers | `WeatherForecastController`/`WeatherForecast` deleted; duplicate `OperationEnvelope` on the client removed (shared one in Application). |

**Still honest-to-admit (examiners may probe):**
1. Identity is *core* only (`AddIdentityCore`): no `SignInManager`, cookies, 2FA, e-mail confirmation - JWT replaces cookie sign-in. Seeded accounts have `LockoutEnabled = false` so demos can't lock out.
2. `Role` is stored twice (enum column + Identity role row). Reason: simple queries/claims; trade-off: must be kept in sync (only set where users are created).
3. `AuthService` lives in the API project (needs `IConfiguration`/JWT) rather than Infrastructure.
4. Client services (`OfflineStore`, `OfflineSyncService`, `TokenStore`) are registered as concrete classes; only `ITokenStore`, `IPlatformInfoService`, `INativeNavigation` are interfaces.
5. Search is "contains" in SQL (`LIKE`), no full-text index. Case-insensitivity depends on the SQL Server collation.
6. `Include` + projection in the list is redundant by design - the projection alone avoids N+1; the detail query is the real `Include/ThenInclude` example.
7. Retry has no back-off/auto schedule (manual "Sync Now" only - background sync was not required).
8. Existing databases: start the API once (it runs `MigrateAsync`) or run `dotnet ef database update --project FixItHub.Infrastructure`. The migration was verified on a copy of the live data; back up first if the data matters.
9. 21 xUnit tests (was 14): added service/repository/debouncer/Identity-seed tests.

---

## 1. Big picture (30-second answer)

FixItHub = maintenance-request system. **Resident** reports a problem → **Coordinator** assigns an eligible **Technician** → Technician starts work, logs notes/minutes, completes. Coordinator sees reports. The client works offline (cached requests, drafts, notes) and syncs later.

**Solution = 5 projects (+ tests):**

```
MauiApp3  (Presentation.Client – MAUI Blazor Hybrid)  ──HTTP/JSON──►  FixItHub.Api (Presentation.Api)
      │                                                                    │
      │ references                                                         │ references
      ▼                                                                    ▼
FixItHub.Application  ◄────────────────────────  FixItHub.Infrastructure
(DTOs + interfaces)                              (EF Core, services, seed, migrations)
      │                                                    │
      └──────────────►  FixItHub.Domain  ◄─────────────────┘
                    (entities, enums, rules)
```

Dependency direction: **everything points inward to Domain.** Domain depends on nothing. Application depends on Domain. Infrastructure depends on Application + Domain. Api depends on all three. Client depends on Application + Domain (for shared DTOs/enums) but NOT on Infrastructure/EF.

Tech: .NET 10, MAUI Blazor Hybrid (Windows target), ASP.NET Core Web API + ASP.NET Core Identity, EF Core + SQL Server (LocalDB/SQLEXPRESS), SQLite on the client (`sqlite-net-pcl`), JWT bearer, Bootstrap + custom CSS (`wwwroot/app.css`).

---

## 2. Layer-by-layer: what each does and WHERE it lives

### 2.1 Domain – `FixItHub.Domain/Models.cs`
Pure C#, **no framework dependencies**. Contains:
- `ApplicationUser : IdentityUser<Guid>` and `TechnicianProfile` (see section 0). Enums: `UserRole {Coordinator, Technician, Resident}`, `RequestStatus {Submitted, Assigned, InProgress, Completed, Cancelled}`, `Priority {Low, Normal, High}`, `SyncStatus`.
- Entities: `ApplicationUser`, `ServiceCategory`, `TechnicianCategory` (join), `MaintenanceRequest`, `WorkUpdate`, `RefreshToken`, `ProcessedOperation`.
- **Business rule:** `RequestRules.CanTransition(from, to)` – a switch expression encoding: Submitted→Assigned|Cancelled, Assigned→InProgress, InProgress→Completed; everything else false (so Completed/Cancelled are terminal).

Why Domain: rules and entities must not know about UI, EF, or HTTP. They are reusable and testable (`UnitTest1.AllowsOnlyRequiredForwardTransitions`).

### 2.2 Application – `FixItHub.Application/`
- `Contracts.cs`: **DTOs** (`RequestSummaryDto`, `RequestDetailDto`, `CategoryDto`, `TechnicianDto`, `TokenResponse`, `ReportDto`, `CategoryInput`, `TechnicianCreateRequest/UpdateRequest`, `OperationEnvelope`, `ReplayOutcome`...), **use-case interfaces** (`IAuthService`, `IRequestReader`, `IRequestWorkflow`, `ICategoryService`, `ITechnicianService`, `IReportReader`, `ISyncService`) and **repository interfaces + `IUnitOfWork`**.
- `ServiceErrors.cs`: `AppException(message, statusCode)` – business errors carrying an HTTP status (404/403/409/400).
- No EF, no ASP.NET. It's the **contract layer**: what the use-cases are, not how they run. DTOs are shared by API and client so entities never reach the UI.

### 2.3 Infrastructure – `FixItHub.Infrastructure/`
- `FixItHubDbContext.cs` – Identity-based EF Core context; **also implements `IUnitOfWork`** (`SaveChangesAsync`). `OnModelCreating` configures: unique index on `Email`, unique index on category `Name`, composite key `(TechnicianId, CategoryId)` on `TechnicianCategory`, all FKs with `DeleteBehavior.Restrict` (history can't be cascaded away), `ProcessedOperation` PK = `OperationId`.
- `Repositories/Repositories.cs` – repository implementations (LINQ queries, projections, `Include/ThenInclude`).
- `WorkflowServices.cs` – `RequestService : IRequestReader, IRequestWorkflow` (uses repositories + `IUnitOfWork`, no DbContext) and `ReportService`. `ManagementServices.cs` – `CategoryService`, `TechnicianService`. `SyncService.cs` – idempotent replay.
- `DesignTimeDbContextFactory.cs` – lets `dotnet ef` run without starting the API.
- `SeedData.cs` – idempotent seeding: 1 coordinator, 2 technicians, 3 residents (password `Pass123!`), 3 categories, skills, **10 requests covering all 5 statuses**, **5 work updates**.
- `Migrations/` – `InitialCreate` (+ designer + snapshot).

### 2.4 Presentation.Api – `FixItHub.Api/`
- `Program.cs` – composition root: DbContext (SQL Server), DI registrations, JWT config, runs `MigrateAsync()` + `SeedData.InitializeAsync()` at startup, global `AppException` middleware that converts to `{error: "..."}` + status code.
- `AuthService.cs` – register/login/refresh/logout, JWT creation, refresh-token hashing/rotation.
- Controllers:
  - `AuthController` `/api/auth/*` (register, login, refresh, logout)
  - `RequestsController` `/api/requests` (list, get, create, assign, start, work, cancel) – thin, delegates to `IRequestReader/IRequestWorkflow`
  - `CategoriesController` `/api/categories` – read-only active categories for any signed-in user
  - `ManagementController` `/api/management` – Coordinator only: category CRUD, technician CRUD/search, reports (thin: calls `ICategoryService`/`ITechnicianService`/`IReportReader`)
  - `SyncController` `/api/sync/operations` – calls `ISyncService`

### 2.5 Presentation.Client – `MauiApp3/`
- `MauiProgram.cs` – client DI container + HttpClient with auth handler; API base URL from env var `FIXITHUB_API` (default `http://localhost:5219`).
- `Main.razor` – Router + `CascadingAuthenticationState` + `AuthorizeRouteView` (NotAuthorized → `Unauthorized` page if logged in, else `RedirectToLogin`).
- `Layout/MainLayout.razor` – role-aware sidebar, responsive burger menu, logout (revokes refresh token).
- `Pages/` – Login, Register, Dashboard, Requests, NewRequest, RequestDetails, Categories, Technicians, Reports, Sync, Unauthorized.
- `Components/` – AlertBox, ConfirmDialog, RequestCard, TechnicianPicker, WorkUpdateList, SyncStatusBadge, LoadingSpinner (+ EmptyState, StatusBadge, PriorityBadge, Bar, RedirectToLogin, UiHelpers).
- `Services/` – `TokenStore` (SecureStorage), `ITokenStore`, `ApiAuthenticationHandler` (DelegatingHandler), `FixItHubAuthenticationStateProvider`, `OfflineStore` (SQLite), `OfflineSyncService`, `CategoryCache`, `ApiErrors`.

### 2.6 Tests – `FixItHub.Tests/` (xUnit, 14 tests)
Seed counts; transition rules; token refresh (single refresh for 10 concurrent calls, failed refresh clears session, login failures aren't retried); sync controller (idempotent replay, cross-user op id rejected, stale note conflict, wrong technician conflict, replay of completing note applies once).

---

## 3. Dependency Injection – where things are registered

**API (`FixItHub.Api/Program.cs`)**
```csharp
AddDbContext<FixItHubDbContext>(UseSqlServer ...)          // scoped
AddScoped<IUnitOfWork>(s => s.GetRequiredService<FixItHubDbContext>())
AddIdentityCore<ApplicationUser>(...).AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<FixItHubDbContext>()
AddScoped<IRequestRepository, RequestRepository>() (+ Category/Technician/RefreshToken/ProcessedOperation repositories)
AddScoped<IAuthService, AuthService>()
AddScoped<RequestService>()
AddScoped<IRequestReader>(s => s.GetRequiredService<RequestService>())
AddScoped<IRequestWorkflow>(s => s.GetRequiredService<RequestService>())
AddScoped<ICategoryService, CategoryService>(); ITechnicianService; IReportReader; ISyncService
```
Same `RequestService` instance is exposed through two narrow interfaces (ISP) per HTTP request (scoped = one DbContext per request).

**Client (`MauiApp3/MauiProgram.cs`)**
```csharp
AddMauiBlazorWebView(); AddAuthorizationCore();
AddSingleton<OfflineStore>(); AddSingleton<OfflineSyncService>(); AddSingleton<CategoryCache>();
AddSingleton(apiBaseAddress); AddSingleton<TokenStore>();
AddSingleton<FixItHubAuthenticationStateProvider>() + as AuthenticationStateProvider
AddSingleton(sp => new HttpClient(new ApiAuthenticationHandler(tokenStore, baseAddress){InnerHandler=new HttpClientHandler()}){BaseAddress=...})
```
Razor components get them with `@inject` – they never `new` a dependency. (Weakness: client services are registered as concrete classes, not interfaces – except `ITokenStore`.)

Lifetimes: **Singleton** on client (one device, one user session, must share state); **Scoped** on API (per request, because DbContext is not thread-safe).

---

## 4. Authentication & authorization (Module 1) – the part examiners love

### 4.1 Registration
`POST /api/auth/register` → `AuthController` validates (email, name, password ≥ 8) → `AuthService.RegisterAsync`:
- lowercases email; duplicate → returns null → controller returns **409 Conflict**.
- **Role is hard-coded `UserRole.Resident`** – `RegisterRequest` has no role field, so a user cannot pick a privileged role (mass-assignment safe).
- `UserManager.CreateAsync(user, password)`: Identity validates the password policy and hashes it (PBKDF2 + salt + iterations, versioned format); then `AddToRoleAsync(Resident)`.
- Returns tokens immediately (auto sign-in).

### 4.2 Login
`LoginAsync` finds the user via `UserManager.FindByEmailAsync`, checks lockout, `CheckPasswordAsync`; failures call `AccessFailedAsync` (lockout after 5); fail → `null` → **401 "Invalid credentials."** (same message for unknown email vs wrong password → no user enumeration).

### 4.3 Tokens
`IssueAsync`:
- **Access token**: JWT, HMAC-SHA256, **15 minutes**, claims: `sub`, `NameIdentifier`(user Id), `Role`, `Name`.
- **Refresh token**: 48 random bytes (`RandomNumberGenerator`) → Base64, valid **14 days**. Server stores **only the SHA-256 hash** (`RefreshToken.TokenHash`) with `UserId`, `ExpiresAtUtc`, `RevokedAtUtc`. The raw value goes to the client once.
- Why hash? If DB leaks, attackers can't use the tokens (same logic as passwords).
- JWT key: `Jwt:Key` must be ≥ 32 chars from **user-secrets/config** – app refuses to start otherwise (`Program.cs`). Not in source.

### 4.4 Refresh with rotation
`RefreshAsync(token)`: hash it → look up → reject if missing / `RevokedAtUtc != null` / expired → set `RevokedAtUtc = now` on the old one → issue a brand-new pair. **Rotation = each refresh token is single-use.** Reusing an old one fails.

### 4.5 Logout
Client calls `POST /api/auth/logout` with refresh token → server sets `RevokedAtUtc`. Client then `TokenStore.ClearAsync()` and navigates to `/login`. (`MainLayout.Logout`.)

### 4.6 JWT validation (Program.cs)
`ValidateIssuerSigningKey`, `ValidateLifetime=true`, `ClockSkew=30s`; issuer/audience validation off (single-app). `UseAuthentication()` then `UseAuthorization()`.

### 4.7 Client-side storage – `TokenStore`
Uses **MAUI `SecureStorage`** (DPAPI on Windows, Keystore on Android, Keychain on iOS) for access token, refresh token and the user JSON. Has a `SemaphoreSlim` gate and a `Changed` event that tells the auth-state provider to re-evaluate.

### 4.8 The DelegatingHandler – `Services/ApiAuthenticationHandler.cs` (explain step by step!)
1. Attach `Authorization: Bearer <access>` to every outgoing request.
2. Send. If status ≠ 401, **or** URL contains `/api/auth/` (login/refresh/register/logout excluded), **or** request already has header `X-FixItHub-Retry` → return response as is.
3. Otherwise enter a **SemaphoreSlim gate** (`refreshGate`) so concurrent 401s refresh only **once**.
4. Inside the gate: if another thread already refreshed (stored access ≠ the one I used) → just replay with the new token.
5. Else read refresh token; if none → clear session, return the 401.
6. Call `POST api/auth/refresh` using a **separate HttpClient** (not the pipeline itself → no infinite recursion).
7. Refresh failed → `tokens.ClearAsync()` (fires `Changed` → auth state becomes anonymous → router sends user to login) and return the 401.
8. Success → save new tokens, **clone** the original request (HttpContent can be sent once), add retry header, replay **once**.

Proven by tests: 10 concurrent requests → exactly 1 refresh call.

### 4.9 Client auth state – `FixItHubAuthenticationStateProvider`
Builds a `ClaimsPrincipal` from the saved `TokenResponse` (user id, name, role). Treats an expired access token as still signed-in **if a refresh token exists** (the handler renews it on next call). Subscribes to `TokenStore.Changed` → `NotifyAuthenticationStateChanged`.
`Main.razor` cascades it; `<AuthorizeView>` in the layout renders menus by role; pages use `@attribute [Authorize(Roles="Coordinator")]`.

### 4.10 Authorization on the SERVER (UI hiding is not security)
- `[Authorize]` on controllers; `[Authorize(Roles="Resident"|"Technician"|"Coordinator")]` on specific actions.
- **Ownership** is enforced inside `RequestService` using the user id from the JWT (never from the request body):
  - `ListAsync`: Resident → `ResidentId == userId`; Technician → `TechnicianId == userId`; Coordinator → all.
  - `GetAsync`: returns `null` (→ **404**) for someone else's request. (Design choice: 404 instead of 403 so existence isn't leaked.)
  - `AddWorkAsync`: `request.TechnicianId != technicianId` → **403**.
  - `TransitionAsync` (start/cancel): actor must be the assigned technician / owning resident → **403**.
- Status codes: **401** no/invalid token; **403** wrong role or not owner of action; **404** missing/not visible; **400** invalid input; **409** invalid state transition/conflict.

### 4.11 Error mapping
`AppException(message, status)` thrown from services; inline middleware in `Program.cs` catches and writes `{ "error": message }` with that status. Client `ApiErrors.DescribeAsync` extracts `error/detail/title`, else maps status → friendly text. `ApiErrors.IsOffline(ex)` = `HttpRequestException` with no status, or `TaskCanceledException` → triggers offline fallbacks.

---

## 5. Module 2 – Categories & technicians
- `ManagementController` (`[Authorize(Roles="Coordinator")]`):
  - Category GET/POST/PUT/DELETE. Uniqueness ignoring case: `Name.ToLower()` comparison + unique DB index. **Delete rule:** `Include(Requests)`; if any → **409 Conflict** "deactivate instead". Deactivate = `PUT` with `IsActive=false` (history intact; `CategoriesController` hides inactive ones from new requests; `CreateAsync` rejects inactive).
  - Technicians: GET with `search` (name), `categoryId`, `available` query params → built as an `IQueryable` then projected (**API-side filtering**). PUT updates name/phone/availability and **replaces skills** (`RemoveRange` + `AddRange` of `TechnicianCategory`; only valid category ids). POST creates technician (hashed password, role Technician – only coordinator can). DELETE blocked (409) if technician has any request history → "mark unavailable instead".
- **Many-to-many:** `ApplicationUser` ←`TechnicianCategory`→ `ServiceCategory`, with composite PK `(TechnicianId, CategoryId)` → guarantees one pair only (the unique constraint). Created in `InitialCreate` migration.
- Client: `Categories.razor`, `Technicians.razor` – `@bind:event="oninput"` search, filters, `ConfirmDialog` for delete, `AlertBox` for API errors, `LoadingSpinner`/`EmptyState`.

## 6. Module 3 – Requests & assignment (`RequestService`)
- **Create**: validates non-empty title/description/location (400), category must exist **and** be active (400); GUID generated by entity default (`Guid.NewGuid()`); `ResidentId` = authenticated user; `Status = Submitted` set server-side (client can't set it – `CreateRequest` DTO has no status/resident).
- **List**: `AsNoTracking` + `Include(Category)+Include(Technician)` + role filter + search/status/category/priority filters + `OrderByDescending` + `Select` into `RequestSummaryDto`.
- **Assign** (Coordinator only): request must exist (404); status must be Submitted or Assigned (**409**) → so reassignment is only while Assigned; technician must satisfy `Role==Technician && IsAvailable && has TechnicianCategory for request.CategoryId` else 400; sets `TechnicianId`, `Status=Assigned`.
- **Start** (assigned technician): `TransitionAsync(Assigned→InProgress)`.
- **Cancel** (owning resident): `TransitionAsync(Submitted→Cancelled)`; record preserved.
- `TransitionAsync`: 404 if missing → 403 if actor isn't owner/assignee → 409 if current status ≠ expected or `RequestRules.CanTransition` false.
- Terminal states: Completed/Cancelled – no rule allows leaving them.
- Persistence: all changes via `SaveChangesAsync` to SQL Server; refreshing the page re-reads from DB.

## 7. Module 4 – Work updates & reports
- `AddWorkAsync(requestId, technicianId, WorkNoteRequest)`:
  1. Note non-empty & minutes ≥ 0 else 400.
  2. Request exists (404). Must be assigned technician (403). Must be `InProgress` (409).
  3. Adds `WorkUpdate` (`AuthorId` = technician from JWT).
  4. If `CompletionSummary` non-empty → set summary, `Status=Completed`, `CompletedAtUtc=UtcNow`.
  5. **One `SaveChangesAsync`** → EF wraps all pending changes in a **single DB transaction** → note + summary + timestamp + status are atomic (this is the "Unit of Work" requirement).
- Detail view (`GetAsync`): `Include(Category).Include(Resident).Include(Technician).Include(WorkUpdates).ThenInclude(Author)` – the **eager-loading** example; updates ordered by `CreatedAtUtc`, `TotalMinutes = Sum`.
- **N+1 evidence:** list uses one query with `Include` + projection (`Select`) → one SQL JOIN statement for N rows, not 1+N. (Without Include/projection, accessing `x.Category.Name` per row with lazy loading would issue N extra queries.)
- Residents can read updates on their own requests (via `GetAsync`) but only `[Authorize(Roles="Technician")]` can POST `/work`.
- **Reports** (`ManagementController.Reports`): LINQ `GroupBy` → counts by status, by category, completed per technician (`Status==Completed`), and `SumAsync` of `MinutesSpent` (null-safe `(int?)`). Executed in the DB.

## 8. Module 5 – Offline & sync (client SQLite + server idempotency)

### 8.1 Client SQLite – `Services/OfflineStore.cs` (`fixithub.db3` in `FileSystem.AppDataDirectory`)
Tables: `CachedRequest` (Id, **OwnerUserId** indexed, Title, Payload JSON, CachedAtUtc), `SyncQueueItem` (**OperationId** GUID PK, **OwnerUserId**, OperationType, Payload, CreatedAtUtc, RetryCount, SyncStatus string, LastError), `CachedCategory`.
All queries filter by `OwnerUserId` → **user isolation** (user B never sees user A's rows). `ClearUserAsync` exists to delete a user's data.

### 8.2 Caching reads
`Requests.razor` after a successful `api/requests` GET stores each summary in `CachedRequest`. On offline exception (`ApiErrors.IsOffline`) loads cached rows for the current user, sets `FromCache=true` and shows "You are offline. Showing the last information saved on this device." Categories are cached by `CategoryCache`/`OfflineStore.SaveCategoriesAsync` after login so a resident can draft offline.

### 8.3 Offline writes (only two allowed)
- Resident draft: `NewRequest.Save` – POST fails offline → enqueue `SyncQueueItem(OperationType="ResidentRequestDraft", Payload=JSON of CreateRequest, Status="Pending")` and show a warning "saved as draft, not yet confirmed by the server".
- Technician note: `RequestDetails.SubmitWork` – offline → enqueue `"TechnicianWorkNote"` with payload containing `requestId`/`RequestId`, Note, MinutesSpent, CompletionSummary.
- Category edits, assignments, cancel, start remain online-only (they just show errors).
- Because the queue lives in SQLite (a file), items **survive app restart**.

### 8.4 Sync Now – `OfflineSyncService.SyncAsync`
- Reads session → `ownerId`; loads **only that user's Pending** items; processes in `CreatedAtUtc` order.
- For each: `POST api/sync/operations` with `OperationEnvelope(OperationId, Type, Payload)`.
  - 2xx → `Synced` (after server acknowledgement).
  - 409 → `Conflict` (+ `RetryCount++`, `LastError` = server body). **Local payload is kept** (shown on the Sync page as "Your saved text (kept on this device)").
  - other non-success → `Failed` (+ error).
  - `HttpRequestException` (server unreachable) → mark Failed and `break` (stop; retry later).
- Note: only `Pending` are replayed by `PendingAsync`; the UI "retry" for Failed means … see Q&A (be careful: `Failed` items are not re-selected by `PendingAsync`; honest answer is they'd need re-marking to Pending – a known limitation).

### 8.5 Server idempotency – `SyncController.Replay`
1. Compute `owner` from JWT.
2. Look up `ProcessedOperations` by `OperationId`. If found:
   - same owner → **return the stored `ResultJson`** (no re-execution → no duplicate request/note);
   - different owner → 409 (an id can't be hijacked).
3. If `TechnicianWorkNote`: **revalidate** – request must exist, be assigned to this user, and be `InProgress`; otherwise **409 Conflict** "stale note" (completed/reassigned while offline).
4. Execute through the same `IRequestWorkflow` (so all business rules re-apply: category active, non-empty fields …).
5. Save a `ProcessedOperation` row (`OperationId` is the **primary key** → DB-level unique constraint).
6. Lost-response scenario: client never saw success, retries same `OperationId` → step 2 returns the recorded result → no duplicate.
- Client `OperationEnvelope` and server `OperationEnvelope` are separate records with the same shape (duplication is a small smell).

### 8.6 Where does "Last synchronized" come from?
`Sync.razor` keeps `LastSync` in memory (set after a sync; resets on restart). Shown through `SyncStatusBadge`. (Honest: not persisted.)

---

## 9. SOLID – your 5 examples (say file + class + why)

| Principle | Example | Explanation |
|---|---|---|
| **SRP** | `AuthService` (tokens/passwords only), `RequestService` (request rules only), `OfflineStore` (SQLite only), `OfflineSyncService` (replay only), `ApiAuthenticationHandler` (token attach/refresh only), Razor components (presentation) | One reason to change each. |
| **OCP** | `IRequestReader` – `RequestsController` depends on the interface. A new read implementation (e.g. cached/Redis/read-replica reader) can be registered in `Program.cs` without editing the controller. Also `ITokenStore` lets tests swap the store. | Extend by adding, not modifying. |
| **LSP** | Any `IRequestReader` must return `RequestDetailDto?` (null = not found/not allowed) and honour role filtering. `TokenStore` and the test fake token store both fulfil `ITokenStore`'s contract (`TokenRefreshTests` substitutes it). | Substitutable for the *same entity type*. |
| **ISP** | `IRequestReader` (read) vs `IRequestWorkflow` (commands) vs `IAuthService` vs `IUnitOfWork`. A read-only consumer doesn't depend on assign/cancel. | Small, role-focused interfaces. `RequestService` implements two, DI exposes each separately. |
| **DIP** | Controllers/services take abstractions through constructors (primary constructors); registration in `Program.cs` / `MauiProgram.cs`; Razor uses `@inject`. High-level `RequestsController` depends on `IRequestReader`, not on EF. | Depend on abstractions, composition root wires concretes. |

Controllers now depend only on service interfaces; services depend on repository + `IUnitOfWork` interfaces (DbContext is only referenced in Infrastructure and `AuthService`-free code). Remaining weak spot: client services registered as concrete classes.

---

## 10. EF Core & data access – concepts you must be able to explain
- **Code-First:** C# classes → migration → database. `Migrations/InitialCreate` created tables. Applied at API startup with `Database.MigrateAsync()` and via `dotnet ef database update --project FixItHub.Infrastructure --startup-project FixItHub.Api`.
- **Relationships:** Resident 1–* Requests (FK `ResidentId`); Technician 1–* Requests (nullable FK `TechnicianId`); Category 1–* Requests; Request 1–* WorkUpdates; User *–* Category via `TechnicianCategory`; User 1–* RefreshTokens.
- **DeleteBehavior.Restrict** on request FKs → database refuses to delete a user/category that has requests (protects history).
- **AsNoTracking**: no change-tracker overhead for read-only queries. **Projection** (`Select` to DTO): only needed columns; also keeps entities out of the UI.
- **Include / ThenInclude**: eager loading of related data in the same SQL query.
- **N+1 problem**: 1 query for the list + N queries for each row's related data. Avoided by Include/projection.
- **SaveChangesAsync = transaction**: all tracked changes commit or none do.
- **Seed**: `SeedData.InitializeAsync` – idempotent (`SingleOrDefault` checks; requests only if table empty). Reproducible: 6 users, 3 categories, 5 skills, 10 requests (Submitted×3, Assigned×2, InProgress×2, Completed×2, Cancelled×1), 5 updates.
- **Repository vs UoW:** Repository abstracts queries/adds per aggregate and never saves; Unit of Work (`IUnitOfWork` implemented by `DbContext`) commits all tracked changes at once, and `ExecuteInTransactionAsync` groups several saves. Services call `unitOfWork.SaveChangesAsync`.
- **Sync vs async:** all I/O is `async/await` with `CancellationToken` passed from controller actions.
- DB: SQL Server on the API; **SQLite on the client**. Tests run the real services against in-memory SQLite.

---

## 11. Blazor / MAUI concepts you may be asked
- **MAUI Blazor Hybrid**: native MAUI shell (`App` → `AppShell` → `MainPage.xaml` hosting a `BlazorWebView`) rendering Razor components in an embedded WebView (WebView2 on Windows). UI is HTML/CSS/C#, but runs **in-process with .NET** (not WASM, not a server) and has access to native APIs like `SecureStorage`, `FileSystem`.
- **One-way binding**: `@value` (dashboard numbers). **Two-way**: `@bind` / `@bind-Value` (forms). `@bind:event="oninput"` updates per keystroke.
- **Component parameters + EventCallback**: parent→child via `[Parameter]`; child→parent via `EventCallback<T>` (`RequestCard.OpenDetails`, `TechnicianPicker.OnSelected`, `ConfirmDialog.OnConfirmed/OnCancelled`, `SyncStatusBadge.OnSyncNow`).
- **Required components:** AlertBox(Message,Type) ✔, ConfirmDialog ✔, RequestCard(RequestSummaryDto, EventCallback<Guid>) ✔, TechnicianPicker ✔, WorkUpdateList(updates, total minutes) ✔, SyncStatusBadge ✔, LoadingSpinner(IsLoading) ✔ (skeleton loader).
- **Routing:** `@page` directives; `{Id:guid}` route constraint. `Requests.razor` serves three routes (resident/technician/coordinator); `RequestDetails.razor` serves `/requests/{id}` and `/technician/requests/{id}`.
- **AuthorizeRouteView + CascadingAuthenticationState**: route-level role checks; NotAuthorized → `/unauthorized` content or redirect to login with `returnUrl` (with open-redirect protection: must start with `/` and not `//`).
- **Form validation:** `DataAnnotations` + `EditForm` (`[Required]`, `[StringLength]`, custom `NotEmptyGuid`).
- **Preventing double-click:** `Busy` flag disables buttons while saving. **No spinner stuck:** `finally { Loading=false; }`.
- **Debounce:** not implemented (client-side filtering is cheap, so stale-response race doesn't occur there). For API search you'd use a `CancellationTokenSource` per keystroke or a `Timer` delay.
- **HttpClient base address:** env var `FIXITHUB_API`, default `http://localhost:5219`; on an Android emulator use `10.0.2.2`.
- **Target demonstrated:** Windows (Android configured).
- **UI shell:** sidebar + top bar, `fx-scrim` & burger for small widths (responsive), Bootstrap grid.

---

## 12. Key end-to-end flows (draw these on paper in the viva)

**A. Login:** Login.razor → `HttpClient` (handler skips refresh for `/api/auth/`) → `AuthController.Login` → `AuthService.LoginAsync` (verify hash → `IssueAsync`: JWT + random refresh, store hash) → `TokenResponse` → `TokenStore.SaveAsync` (SecureStorage) → `Changed` event → auth state provider notifies → navigate `/dashboard`; also `CategoryCache.RefreshAsync`.

**B. Expired token:** call → 401 → handler gate → `POST /api/auth/refresh` → old token revoked, new pair → save → replay once (`X-FixItHub-Retry`) → 200. If refresh fails → `ClearAsync` → provider anonymous → `RedirectToLogin`.

**C. Assign:** Coordinator opens detail → client loads `GET api/management/technicians?categoryId=..&available=true` → picker → `POST /api/requests/{id}/assign` → `[Authorize(Roles=Coordinator)]` → `AssignAsync` checks status + eligibility → save → page reloads.

**D. Complete:** Technician Start → (Assigned→InProgress) → submit note (+tick complete & summary) → `AddWorkAsync` → one SaveChanges → Completed.

**E. Offline note → sync:** offline `PostAsJsonAsync` throws `HttpRequestException` → enqueue Pending → later Sync Now → `/api/sync/operations` → idempotency check → revalidate → `AddWorkAsync` → `ProcessedOperation` saved → client marks Synced. Request completed meanwhile → 409 → Conflict, text kept.

---

## 13. Likely viva Q&A (practice out loud)

**Architecture**
1. *Why multi-tier?* Separation of concerns, testability, replaceable infrastructure, dependency rule (inward). UI never touches EF.
2. *What does the Domain layer contain and why no dependencies?* Entities/enums/rules; so rules are reusable and unit-testable without frameworks.
3. *What's in Application?* DTOs + interfaces (use-case contracts) + `AppException`.
4. *Who implements the interfaces?* `RequestService`/`FixItHubDbContext` in Infrastructure, `AuthService` in Api.
5. *Why share DTOs between client and API?* One contract; entities (with password hashes, tokens) never exposed. Client project references Application/Domain only.
6. *Why is the `AuthService` in the API project, not Infrastructure?* It needs `IConfiguration` and JWT; pragmatic choice – it could move to Infrastructure.
7. *Dependency direction?* Api → Infrastructure → Application → Domain; Client → Application/Domain.

**Auth**
8. *Access vs refresh token?* Short-lived (15 min) bearer proof vs long-lived (14 d) single-use credential used only to get new access tokens.
9. *Why store only a hash of the refresh token?* DB leak protection. SHA-256 is fine because token is 384 bits random (no need for slow hash).
10. *What is rotation?* New refresh token each refresh; the old one is revoked so replay fails.
11. *What if refresh token is stolen and used twice?* Second use fails (revoked). (I don't implement token-family revocation – a possible improvement.)
12. *Why SecureStorage not Preferences?* Encrypted by the OS.
13. *Why a separate HttpClient for refresh?* Avoid recursion through the same handler.
14. *Why the semaphore?* Many parallel 401s → one refresh; others replay with the new token. Test proves it.
15. *Why clone the request?* `HttpRequestMessage`/content can't be re-sent.
16. *Why exclude `/api/auth/`?* A failed login 401 isn't an expired token; retrying/refreshing would be wrong/loop.
17. *How do you stop a resident choosing role Coordinator?* DTO has no role field; server sets Resident.
18. *How is password stored?* `PasswordHasher` PBKDF2 with salt; never plain.
19. *Is JWT secret in source?* No – user-secrets/config; app throws if missing/short. `.env.example` provided.
20. *401 vs 403?* 401 unauthenticated/invalid token; 403 authenticated but not allowed.
21. *Why return 404 for someone else's request?* Don't reveal existence.
22. *What is AuthenticationStateProvider?* Blazor's source of current-user info; mine reads SecureStorage and builds claims.
23. *Can a user just edit the UI to see a coordinator page?* Page shows Unauthorized, and even if forced, API returns 403.

**Data/EF**
24. *Explain many-to-many here.* `TechnicianCategory` explicit join entity, composite PK = uniqueness.
25. *Why Restrict deletes?* Preserve history; DB blocks cascading deletes.
26. *Category delete rule?* 409 if referenced; deactivate instead.
27. *AsNoTracking?* No tracking for read-only → faster, less memory.
28. *Include vs projection?* Include loads whole related entities; Select loads exactly needed columns. List uses both (Include is redundant when projecting – be honest).
29. *N+1?* Explained above; avoided.
30. *How is completion atomic?* Single `SaveChangesAsync` = single transaction.
31. *Is there a Repository?* Yes - `Infrastructure/Repositories`; interfaces in Application; UoW = `IUnitOfWork`.
32. *What does a migration do?* Version-controls schema; `Up`/`Down`; snapshot tracks model.
33. *How do you seed?* `SeedData` at startup, idempotent.
34. *Why SQL Server on API, SQLite on client?* Server = multi-user relational DB; device = embedded single-file DB, no server needed.

**Requests/workflow**
35. *List legal transitions.* Submitted→Assigned/Cancelled; Assigned→InProgress; InProgress→Completed. Reassignment allowed while Assigned.
36. *Where enforced?* `RequestRules.CanTransition` (domain) + `RequestService` (409).
37. *Eligible technician?* Technician role + available + has category skill.
38. *Why not trust client for status/resident id?* Server sets them from JWT/defaults.
39. *Rules on work updates?* Non-empty note, minutes ≥ 0, InProgress only, assigned tech only.
40. *Where is the "at least one update" rule?* Completion is only possible via `AddWorkAsync` which always creates the note.

**Offline**
41. *How is offline detected?* Exception from HttpClient (`IsOffline`).
42. *How are users isolated?* `OwnerUserId` on every local row and in every query; sync uses the logged-in session's id.
43. *How do you prevent duplicates?* GUID `OperationId` generated at queue time + server `ProcessedOperation` PK; replay returns stored result.
44. *What if the response is lost?* Client still has Pending → retry with same id → recorded result returned.
45. *Conflict handling?* Server revalidates; stale → 409 → client status Conflict, payload preserved, shown to user.
46. *Why must login be online?* Needs server to verify credentials and issue tokens.
47. *Can an offline user see "confirmed" data they didn't sync?* No – drafts are in queue marked Pending, warning text says not confirmed.
48. *Difference Failed vs Conflict?* Failed = transient/other error (retry can help); Conflict = business state changed (needs human decision).
49. *Another user signs in on the same device?* Queries filter by their id; previous user's rows stay hidden (logout currently clears tokens, not local rows – isolation is by filtering).
50. *Is there background sync?* No (not required) – manual Sync Now.

**General C#/.NET**
51. *What is `async/await`?* Non-blocking continuation; frees thread during I/O.
52. *Primary constructors?* `class X(Dep d)` captures `d` – used for DI.
53. *Records?* Immutable DTOs with value equality.
54. *`sealed`?* Prevents inheritance; clarity/perf.
55. *Scoped vs Singleton vs Transient?* Per-request / one for app / new each time.
56. *What is middleware?* Pipeline component; my inline one maps `AppException`. Order matters: auth → authorization → exception mapper → controllers.
57. *What is a DelegatingHandler?* Chain-of-responsibility around HttpClient's handler – cross-cutting concerns (auth headers/retry).
58. *Why DTOs?* Security, decoupling, stable contract, smaller payloads.
59. *Tests you wrote?* 21 xUnit tests (see section 2.6) – run `dotnet test`.
60. *How to run?* Set `Jwt:Key` user-secret → `dotnet ef database update` → run `FixItHub.Api` → run MAUI Windows target; seed accounts `coordinator@fixithub.local`, `tech1@…`, `tech2@…`, `resident1-3@fixithub.local`, password `Pass123!`.

---

## 14. Trap questions - prepared answers
- "Show me your repository classes." -> `FixItHub.Infrastructure/Repositories/Repositories.cs`; interfaces in `Contracts.cs`; they never save, `IUnitOfWork` commits.
- "Is this ASP.NET Core Identity?" -> Yes: `IdentityUser<Guid>`, `IdentityDbContext`, `UserManager`, roles, lockout. It is *Identity core* + JWT (no cookie sign-in/SignInManager).
- "Where is TechnicianProfile?" -> Domain `Models.cs`; 1:1 with the user, holds availability + skills (join `TechnicianCategory`).
- "Where is the native About page / IConnectivity?" -> `AboutPage.xaml`, `Services/PlatformServices.cs` (`IPlatformInfoService` wraps `IConnectivity`), opened via `INativeNavigation`.
- "Search sends API params?" -> yes for requests and technicians, debounced 300 ms with cancellation (`Debouncer`); only the offline cache filters locally.
- "Does Retry work for Failed items?" -> yes, `PendingAsync` returns Pending + Failed; Conflict is kept for review on purpose.
- "Is Last synchronized persisted?" -> yes, per user in `Preferences`.
- "Show N+1 evidence." -> `RequestRepository.ListAsync` is one SQL statement (projection joins); turn on EF logging (`LogTo(Console.WriteLine)`) or SQL Profiler to show a single SELECT with JOINs for the whole list.
- "Why one transaction in sync?" -> change + `ProcessedOperation` commit together, so a retry can never duplicate.
- "What happens to existing users when migrating to Identity?" -> data migration SQL fills normalized fields, creates roles, links users to roles, moves `IsAvailable` into `TechnicianProfiles`; password hashes already PasswordHasher format, so logins keep working.

---

## 15. 10-minute demo script (matches Section 4.4 of the brief)
1. Register new resident → logs in (Resident only).
2. Resident2 opens Resident1's request id → "not found" (ownership).
3. Coordinator: add/deactivate category; try deleting one with requests → 409 message; edit technician skills.
4. Assign eligible technician ✔; try technician lacking skill/unavailable ✘ (400).
5. Technician: Start → add note → complete with summary; check history + total minutes.
6. Coordinator Reports numbers match.
7. Tokens: show refresh (restart API with new key / wait 15 min) and failed refresh → login.
8. Stop API → resident creates draft → close/reopen app → Sync page shows Pending → start API → Sync Now → Synced; press again → no duplicate.
9. Technician offline note; complete request elsewhere; Sync → Conflict with preserved text.
10. Log in as another user → their Sync page is empty.

---

## 16. One-page cheat sheet
- **Layers:** Domain (entities+rules) ← Application (DTOs+interfaces) ← Infrastructure (EF, RequestService, Seed) ← Api (controllers, AuthService, Program) ; Client (MAUI Blazor) uses DTOs + HTTP.
- **Tokens:** JWT 15 min; refresh 48B random, 14 d, SHA-256 hashed in DB, rotated, revoked on logout; SecureStorage on device.
- **Handler:** attach → 401 → (not auth URL, not already retried) → gate → refresh via separate client → save → clone → replay once → else clear session.
- **Status codes:** 400 invalid, 401 unauth, 403 forbidden, 404 missing/hidden, 409 state conflict.
- **Transitions:** Sub→Assigned|Cancelled; Assigned→InProgress; InProgress→Completed.
- **Offline:** SQLite `CachedRequest`, `SyncQueueItem`, `CachedCategory`; all by `OwnerUserId`; ops = `ResidentRequestDraft`, `TechnicianWorkNote`.
- **Idempotency:** `ProcessedOperation.OperationId` PK; same owner → stored result; other owner → 409; stale note → 409 Conflict.
- **EF:** AsNoTracking, projections, Include/ThenInclude, Restrict deletes, composite key join, one SaveChanges = atomic.
- **Tests:** 21 xUnit.
