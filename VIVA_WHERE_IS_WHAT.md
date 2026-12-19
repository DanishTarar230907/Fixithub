# FixItHub – "Where is it?" Viva Sheet

Solution root: `C:\Users\LENOVO\source\repos\MauiApp3\` (open `MauiApp3.slnx` in Visual Studio).
In VS: **Solution Explorer** → you will see 6 projects. Everything below is a folder you can click.

## 0. The 20-second answer (memorise this)
> "The solution has six projects. **Controllers** are in `FixItHub.Api/Controllers`. The **database** is SQL Server Express, database name `FixItHub`, configured in `FixItHub.Api/appsettings.json`, accessed through EF Core `FixItHubDbContext` in `FixItHub.Infrastructure`. **Migrations** are in `FixItHub.Infrastructure/Migrations`. The mobile/desktop client keeps an offline **SQLite** file `fixithub.db3`."

## 1. Folder map

```
MauiApp3\                         <- solution root (MauiApp3.slnx)
├── FixItHub.Domain\              Entities  (Models.cs)
├── FixItHub.Application\         Interfaces + DTOs (Contracts.cs, ServiceErrors.cs)
├── FixItHub.Infrastructure\      DATABASE LAYER (EF Core)
│   ├── FixItHubDbContext.cs      <- the DbContext (tables + relationships)
│   ├── DesignTimeDbContextFactory.cs  <- used by `dotnet ef` commands
│   ├── Migrations\               <- MIGRATIONS
│   │   ├── 20261127013230_InitialCreate.cs (+ .Designer.cs)
│   │   ├── 20261202020748_AdoptIdentityAndTechnicianProfile.cs (+ .Designer.cs)
│   │   └── FixItHubDbContextModelSnapshot.cs
│   ├── Repositories\Repositories.cs   data queries
│   ├── WorkflowServices.cs, ManagementServices.cs, SyncService.cs  business logic
│   └── SeedData.cs               demo data
├── FixItHub.Api\                 WEB API (backend)
│   ├── Controllers\              <- CONTROLLERS
│   │   ├── AuthController.cs        api/auth
│   │   ├── RequestsController.cs    api/requests
│   │   ├── CategoriesController.cs  api/categories
│   │   ├── ManagementController.cs  api/management
│   │   └── SyncController.cs        api/sync
│   ├── Program.cs                startup, DI, JWT, Identity, auto-migrate
│   ├── AuthService.cs            login/register/refresh/JWT
│   └── appsettings.json          <- CONNECTION STRING
├── MauiApp3\                     CLIENT (MAUI Blazor Hybrid)
│   ├── Pages\  Components\  Layout\  (Razor UI)
│   ├── Services\                 OfflineStore.cs (SQLite), TokenStore, ApiAuthenticationHandler ...
│   └── MauiProgram.cs            client DI + API base URL
├── FixItHub.Tests\               xUnit tests
└── docs\                         diagrams (er-diagram.mmd, architecture.mmd), screenshots
```

## 2. The four questions the examiner asked

### Q1. Where is the Controllers folder?
`FixItHub.Api\Controllers\` – 5 controllers, all `[ApiController]`, thin (they only call services):

| File | Route | Access | Endpoints |
|---|---|---|---|
| `AuthController.cs` | `api/auth` | anonymous (logout needs login) | POST `register`, `login`, `refresh`, `logout` |
| `RequestsController.cs` | `api/requests` | `[Authorize]` | GET list (search/status/category/priority), GET `{id}`, POST create (Resident), POST `{id}/assign` (Coordinator), `{id}/start` + `{id}/work` (Technician), `{id}/cancel` (Resident) |
| `CategoriesController.cs` | `api/categories` | `[Authorize]` | GET |
| `ManagementController.cs` | `api/management` | **Coordinator only** | categories CRUD, technicians CRUD, GET `reports` |
| `SyncController.cs` | `api/sync` | `[Authorize]` | POST `operations` (offline sync) |

### Q2. Where is the database / data?
- **Server DB: SQL Server Express**, database **`FixItHub`**.
  - Connection string: `FixItHub.Api\appsettings.json` →
    `Server=.\SQLEXPRESS;Database=FixItHub;Trusted_Connection=True;TrustServerCertificate=True`
  - Read in `FixItHub.Api\Program.cs` line 15 (`UseSqlServer(...)`).
  - See it live: **VS → View → SQL Server Object Explorer → (localdb or .\SQLEXPRESS) → Databases → FixItHub → Tables** (or SSMS, server `.\SQLEXPRESS`).
- **DbContext (tables defined here):** `FixItHub.Infrastructure\FixItHubDbContext.cs`
  - Tables (DbSets): `TechnicianProfiles`, `Categories`, `TechnicianCategories`, `Requests`, `WorkUpdates`, `RefreshTokens`, `ProcessedOperations` + Identity tables (`AspNetUsers`, `AspNetRoles`, `AspNetUserRoles`, …).
- **Entity classes:** `FixItHub.Domain\Models.cs`.
- **Seed data:** `FixItHub.Infrastructure\SeedData.cs` (runs at API startup).
- **Client-side offline DB: SQLite**, file `fixithub.db3` in `FileSystem.AppDataDirectory`, created in `MauiApp3\Services\OfflineStore.cs` (tables `CachedRequest`, `SyncQueueItem`, `CachedCategory`).

### Q3. What are the migrations and where?
Folder: `FixItHub.Infrastructure\Migrations\`
1. **`20261127013230_InitialCreate`** – first schema: Users, Categories, TechnicianCategories, Requests, WorkUpdates, RefreshTokens, ProcessedOperations.
2. **`20261202020748_AdoptIdentityAndTechnicianProfile`** – moved the custom `Users` table to ASP.NET Core Identity (`AspNetUsers`, `AspNetRoles`, `AspNetUserRoles`, claims/logins/tokens tables), and created `TechnicianProfiles` (availability + skills moved out of the user).
3. **`FixItHubDbContextModelSnapshot.cs`** – EF's picture of the current model; used to compute the next migration.
- `.Designer.cs` files = metadata for each migration. `Up()` applies, `Down()` reverts.
- **Applied automatically** at API start: `Program.cs` line 49 `await database.Database.MigrateAsync();` then `SeedData.InitializeAsync`.

Commands (run from solution root):
```powershell
dotnet ef migrations add <Name> --project FixItHub.Infrastructure --startup-project FixItHub.Api
dotnet ef database update      --project FixItHub.Infrastructure --startup-project FixItHub.Api
dotnet ef migrations list      --project FixItHub.Infrastructure --startup-project FixItHub.Api
dotnet ef migrations remove    --project FixItHub.Infrastructure --startup-project FixItHub.Api
```
(`DesignTimeDbContextFactory.cs` lets these commands run without starting the API.)
Package-Manager-Console equivalents: `Add-Migration Name`, `Update-Database` (Default project = FixItHub.Infrastructure, Startup = FixItHub.Api).

### Q4. What technologies/packages did you use?
| Area | Tech (from the .csproj files) |
|---|---|
| Framework | **.NET 10** (`net10.0`) |
| Backend | ASP.NET Core Web API (controllers), OpenAPI |
| Auth | **ASP.NET Core Identity** (`AddIdentityCore`, roles, lockout) + **JWT Bearer** (`Microsoft.AspNetCore.Authentication.JwtBearer`) + refresh tokens (SHA-256 hashed) |
| ORM / DB | **EF Core 10 + SQL Server** (`Microsoft.EntityFrameworkCore.SqlServer`), Code-First migrations |
| Client | **.NET MAUI Blazor Hybrid** (`Microsoft.AspNetCore.Components.WebView.Maui`), Bootstrap CSS |
| Offline | **SQLite** via `sqlite-net-pcl` |
| Tests | **xUnit** (+ EF Core SQLite provider for in-memory style DB tests) |
| Patterns | Layered/Clean architecture, Repository, Unit of Work, DTOs, Dependency Injection, idempotent sync |

## 3. Layer rule (draw it if asked)
`Api → Infrastructure → Application → Domain` (everything depends toward Domain).
Request flow: **Razor page → HttpClient (+ApiAuthenticationHandler) → Controller → Service → Repository → DbContext → SQL Server**.

## 4. Roles & password
Roles: **Coordinator, Technician, Resident** (register always creates Resident). Seed password for demo users: `Pass123!` (see `SeedData.cs` for the emails).
JWT secret `Jwt:Key` is **not** in appsettings – it comes from user secrets / environment (Program.cs line 13–14 throws if missing). That is why the API won't start without it – mention this deliberately as good security practice.

## 5. Practice drill (do this out loud, with the solution open)
1. Open `FixItHub.Api\Controllers` → name every controller and its route.
2. Open `appsettings.json` → read the connection string and say which server and DB.
3. Open SQL Server Object Explorer → show the `FixItHub` DB and `__EFMigrationsHistory` table (it lists the 2 applied migrations).
4. Open `Migrations` → explain `Up`/`Down`/Snapshot.
5. Open `FixItHubDbContext.cs` → point at one relationship (e.g. `TechnicianCategory` composite key = many-to-many).
6. Open `Program.cs` → show DI registrations, JWT, `MigrateAsync`.
7. Open `MauiProgram.cs` → show API URL (`FIXITHUB_API`, default `http://localhost:5219`) and `OfflineStore` singleton.
8. Run the API, open the `.http` file `FixItHub.Api\FixItHub.Api.http` and send a login request.

## 6. If you blank on a question
Say the layer first ("that is in the Infrastructure project…"), then the file. Examiners reward knowing the *structure* even if you forget a detail. Honest limits are in `VIVA_NOTES.md` §10.
