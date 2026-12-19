# Azure deployment runbook (Module 6)

> ⚠️ **Status: documented and scripted, NOT executed.** This session had no Azure subscription. The same container image, health endpoints, settings names and migrate/seed flow were verified locally with Docker Compose. Fill in the placeholders, run the script, then record the real URL in `docs/DEMO_SCENARIOS.md`.

## Target topology
Azure Container Registry → **App Service for Containers (Linux)** running `FixItHub.Api/Dockerfile` → **Azure Database for PostgreSQL – Flexible Server** + **Azure Cache for Redis** + an **OpenAI-compatible provider** (OpenAI, or an Azure OpenAI v1 endpoint). TLS terminates at App Service (public CA certificate, `httpsOnly`), so the container listens on plain HTTP port 8080 behind it; forwarded headers are honoured.

## One-shot script
```powershell
az login
$env:POSTGRES_ADMIN_PASSWORD = '<strong password>'   # never committed
$env:JWT_KEY                 = '<32+ random characters>'
$env:OPENAI_API_KEY          = '<your provider key>'
./scripts/azure-deploy.ps1 -Name fixithub-<unique> -Location westeurope
```
It creates: resource group, ACR (image built in the cloud with `az acr build`), PostgreSQL flexible server + database `fixithub`, Redis, App Service plan (B1) + web app, and sets the settings below.

## Application settings (production configuration & secrets – set in the environment, not in files)
| Setting | Value |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` (loads `appsettings.Production.json`: `MigrateOnStartup=false`, `Seed=false`) |
| `ASPNETCORE_URLS` / `WEBSITES_PORT` | `http://+:8080` / `8080` |
| `Https__Redirect` | `false` (App Service terminates TLS; `httpsOnly=true` redirects at the edge) |
| `ConnectionStrings__Default` | `Host=<server>.postgres.database.azure.com;Port=5432;Database=fixithub;Username=fixithubadmin;Password=<…>;Ssl Mode=Require` |
| `ConnectionStrings__Redis` | `<cache>.redis.cache.windows.net:6380,password=<primary key>,ssl=True,abortConnect=False` |
| `Jwt__Key` | 32+ random characters (use a Key Vault reference: `@Microsoft.KeyVault(SecretUri=…)`) |
| `Assistant__OpenAI__ApiKey` / `__Model` / `__Endpoint` | provider key (Key Vault), model name, optional endpoint |
| `Cache__CategoryCatalogueSeconds` / `Cache__CoordinatorSummarySeconds` | `600` / `60` |
Health probe: App Service *Health check* path `/health/ready` (`az webapp config set … --generic-configurations '{"healthCheckPath":"/health/ready"}'`).

## Migrations and seed
Production start-up does **not** migrate. Do it once (and after each release with a new migration):
```powershell
# A) from your machine (add your IP to the PostgreSQL firewall first)
$env:FIXITHUB_CONNECTION = "Host=<server>.postgres.database.azure.com;Database=fixithub;Username=fixithubadmin;Password=$env:POSTGRES_ADMIN_PASSWORD;Ssl Mode=Require"
dotnet ef database update -p FixItHub.Infrastructure -s FixItHub.Infrastructure
# B) migrations + the synthetic demo seed using the published image
docker run --rm -e ConnectionStrings__Default="$env:FIXITHUB_CONNECTION" -e Jwt__Key=x-----------------------------------x -e Database__Seed=true <acr>.azurecr.io/fixithub-api:<tag> --migrate-only
```
Only seed non-production demo environments – the seed creates `Pass123!` accounts. For the assessment demo this is intended; change/delete them afterwards.

## Update / restart / roll back
```powershell
az acr build -r <acr> -t fixithub-api:<new-tag> -f FixItHub.Api/Dockerfile .
az webapp config container set -g <rg> -n <app> --container-image-name <acr>.azurecr.io/fixithub-api:<new-tag>
az webapp restart -g <rg> -n <app>        # roll back = set the previous tag again
az webapp log tail -g <rg> -n <app>
```

## Demonstration checklist against Azure (record results in `DEMO_SCENARIOS.md`)
1. `curl https://<app>.azurewebsites.net/health/ready` → `Healthy`.
2. Build the client with `-p:FixItHubEnvironment=Production` (after editing `Config/appsettings.Production.json`), sign in as `resident1@fixithub.local`.
3. Open *My requests* (Remote badge) → create a request → list refreshes (cache invalidated) → as `coordinator@…` assign it → Reports summary changes within a refresh.
4. Ask the assistant a seeded question (e.g. "What is the status of my leaking kitchen tap request?") and a policy question ("Can I cancel after a technician is assigned?").
