# FixItHub – Quick Viva Notes (revise the night before)

Long version: `VIVA_STUDY_GUIDE.md`. This sheet = what to say, fast.

## 1. One-line pitch
Residents report maintenance problems → Coordinator assigns an eligible Technician → Technician starts, logs work, completes. Works offline (cache, drafts, notes) and syncs later. .NET 10, MAUI Blazor Hybrid client + ASP.NET Core Web API + SQL Server (server) + SQLite (device).

## 2. Layers (dependency rule: everything points to Domain)
| Project | Holds | Key files |
|---|---|---|
| **Domain** | Entities, enums, rules. No UI/DB code. | `Models.cs` (`ApplicationUser : IdentityUser<Guid>`, `TechnicianProfile`, `ServiceCategory`, `TechnicianCategory`, `MaintenanceRequest`, `WorkUpdate`, `RefreshToken`, `ProcessedOperation`, `RequestRules.CanTransition`) |
| **Application** | DTOs + interfaces (the contract). No EF. | `Contracts.cs`: use cases (`IRequestReader`, `IRequestWorkflow`, `ICategoryService`, `ITechnicianService`, `ISyncService`, `IReportReader`, `IAuthService`), repositories, `IUnitOfWork`; `AppException` |
| **Infrastructure** | EF Core + implementations | `FixItHubDbContext` (Identity + UoW), `Repositories/Repositories.cs`, `WorkflowServices.cs`, `ManagementServices.cs`, `SyncService.cs`, `SeedData.cs`, `Migrations/` |
| **Api** | HTTP: controllers, JWT, DI | `Program.cs`, `AuthService.cs`, `Controllers/*` (thin) |
| **Client (MauiApp3)** | Razor pages/components, token + offline services, native About page | `MauiProgram.cs`, `Services/*`, `Pages/*`, `Components/*`, `AboutPage.xaml` |
| **Tests** | 21 xUnit tests | `FixItHub.Tests` |

Flow: Razor page → `HttpClient` (+ `ApiAuthenticationHandler`) → Controller → Service → Repository → DbContext → SQL Server.

## 3. Auth cheat sheet
- **Identity**: `UserManager`, roles, lockout (5 fails → 5 min), PBKDF2 hashing. `AddIdentityCore` + JWT (no cookies).
- **Register** → always `Resident` (DTO has no role). Password: ≥ 8 chars + digit. Duplicate email → 409.
- **Login** → access JWT **15 min** (claims: id, role, name) + refresh token (48 random bytes, **14 days**). DB stores only **SHA-256 hash**.
- **Refresh** → old token revoked, new pair issued (**rotation**). Expired/revoked → 401.
- **Logout** → revoke refresh token server-side + clear `SecureStorage`.
- **Handler (DelegatingHandler)**: attach Bearer → on 401 (not `/api/auth/*`, not already retried) → semaphore gate (one refresh for many calls) → refresh with a *separate* HttpClient → save → clone request → replay **once** → if refresh fails, clear session → login.
- **AuthenticationStateProvider** builds claims from stored token; `TokenStore.Changed` event refreshes UI; `AuthorizeRouteView` + `[Authorize(Roles=…)]` on pages.
- **Server enforces everything** (UI hiding isn't security). Ownership: resident own, technician assigned, coordinator all. Others get 404 (don't leak existence).
- Codes: **400** invalid · **401** not signed in · **403** not allowed · **404** missing/hidden · **409** state conflict.

## 4. Business rules
- Transitions: Submitted → Assigned | Cancelled; Assigned → InProgress; InProgress → Completed. Completed/Cancelled terminal. Reassign only while Assigned.
- Assign: technician must be Technician + **available** + have the **category skill**.
- Create request: title/description/location required; category must be **active**; server sets ResidentId, Submitted, GUID.
- Work update: note not empty, minutes ≥ 0, request **InProgress**, caller = assigned technician. Completion summary → same save completes it.
- **Atomic completion**: note + summary + timestamp + status in **one `SaveChangesAsync`** (one transaction).
- Category: unique name (ignore case); in use → **409**, deactivate instead. Technician with history → 409, mark unavailable.
- Reports: LINQ `GroupBy` in DB → by status, by category, completed per technician, total minutes.

## 5. Data / EF
- Code-First, migrations: `InitialCreate` + `AdoptIdentityAndTechnicianProfile` (data migration to Identity).
- Relationships: Resident 1–* Requests · Technician 1–* Requests · Category 1–* Requests · Request 1–* WorkUpdates · **Technician ↔ Category many-to-many via `TechnicianCategory`** (composite key = unique pair).
- `DeleteBehavior.Restrict` → history can't be cascade-deleted.
- `AsNoTracking` + DTO projection for lists; `Include/ThenInclude` for detail; list = **one SQL** (no N+1).
- **Repository** = queries/adds, never saves. **Unit of Work** (`IUnitOfWork` ← DbContext) = commit; `ExecuteInTransactionAsync` = multi-step transaction.
- Seed: 1 coordinator, 2 technicians, 3 residents (`Pass123!`), 3 categories, 10 requests (all statuses), 5 updates; idempotent.

## 6. Offline & sync
- SQLite on device: `CachedRequest`, `SyncQueueItem`, `CachedCategory`; every row has **OwnerUserId** (user isolation).
- Allowed offline: view cache, resident **draft**, technician **work note**. Everything else online.
- Queue item: OperationId (GUID), OwnerUserId, Type, Payload, CreatedAt, RetryCount, SyncStatus (**Pending / Synced / Failed / Conflict**), LastError.
- **Sync Now**: only current user; sends Pending **+ Failed** (retry); 2xx → Synced; **409 → Conflict** (text kept, not retried); other → Failed.
- **Idempotency**: `ProcessedOperation.OperationId` = PK. Same id + same user → return stored result (no duplicate). Other user → 409. Lost response → retry safe.
- Stale note (request completed/reassigned) → server revalidates → 409 Conflict.
- Change + processed-operation record saved in **one transaction**.
- "Last synchronized" saved per user in `Preferences` (survives restart). Offline banner marks cached data.
- Login/refresh need the API (offline login impossible).

## 7. Client / MAUI
- Hybrid = native MAUI shell hosting `BlazorWebView`; Razor runs in-process (not WASM).
- Binding: one-way (dashboard), two-way `@bind`/`@bind-Value` (forms); search = `@oninput` + **300 ms debounce + cancel stale** (`Debouncer`), filters sent as API query params.
- Components: AlertBox, ConfirmDialog, RequestCard (`EventCallback<Guid>`), TechnicianPicker, WorkUpdateList, SyncStatusBadge, LoadingSpinner (+ EmptyState, badges).
- Loading / empty / error states; `Busy` flag prevents double-click; `finally` always stops spinner.
- Native: `AboutPage.xaml` (OnPlatform styling), `IPlatformInfoService` (wraps `IConnectivity`/`DeviceInfo`), `INativeNavigation` → `Shell.GoToAsync("about")`, Back button returns.
- API base URL: env var `FIXITHUB_API` (default `http://localhost:5219`). Target: Windows.

## 8. SOLID – one line each
- **SRP**: AuthService / RequestService / CategoryService / SyncService / OfflineStore each do one job; controllers only map HTTP.
- **OCP**: `RequestsController` depends on `IRequestReader` → add a new reader without editing it.
- **LSP**: any `IRequestReader` / `ITokenStore` implementation honours the same contract (fake token store in tests).
- **ISP**: `IRequestReader` (read) ≠ `IRequestWorkflow` (write); small focused interfaces.
- **DIP**: depend on interfaces; wired in `Program.cs` / `MauiProgram.cs`; Razor uses `@inject`.

## 9. DI lifetimes
Scoped (API: per request, DbContext) · Singleton (client: one device/session) · Transient (new each time, e.g. `AboutPage`).

## 10. Honest limits (say them before they ask)
Identity **core** only (JWT, no SignInManager/2FA) · `Role` stored as enum **and** Identity role · AuthService is in the API project · client services mostly concrete classes · LIKE search, no full-text · manual sync only (no background) · no back-off on retry.

## 11. 60-second demo order
Register resident → login → other resident blocked → coordinator category/skills → assign OK / invalid rejected → technician start, note, complete → reports match → token refresh / failed refresh → stop API, create draft, restart app, sync (no duplicates) → stale note = Conflict → log in as another user: empty queue.

## 12. Likely "why?" answers
- *Why hash refresh tokens?* DB leak can't be used.  *Why rotate?* stolen old token fails.
- *Why separate HttpClient for refresh?* avoid recursion.  *Why clone request?* content can only be sent once.
- *Why DTOs?* hide entities/hashes, stable contract.  *Why Restrict deletes?* keep history.
- *Why GUID OperationId?* client-generated, unique, makes retries safe.
- *Why 404 not 403 for others' requests?* don't reveal existence.
- *Why SQLite on device?* embedded, no server, survives restart.
