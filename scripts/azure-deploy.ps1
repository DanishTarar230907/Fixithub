<#
.SYNOPSIS  Provisions the FixItHub backend on Azure (UNTESTED template - review names/SKUs/costs before running).
.NOTES     Needs: az CLI logged in, env vars POSTGRES_ADMIN_PASSWORD, JWT_KEY, OPENAI_API_KEY. Secrets are read from the environment, never written to files.
           Redis: `az redis create` (Azure Cache for Redis) is used; Azure Managed Redis is the newer alternative with the same connection-string format.
#>
param(
  [Parameter(Mandatory)] [string] $Name,                 # globally unique prefix, lowercase letters/digits
  [string] $Location = 'westeurope',
  [string] $Tag = (Get-Date -Format 'yyyyMMddHHmm')
)
$ErrorActionPreference = 'Stop'
foreach ($v in 'POSTGRES_ADMIN_PASSWORD', 'JWT_KEY', 'OPENAI_API_KEY') { if (-not (Get-Item "env:$v" -ErrorAction SilentlyContinue)) { throw "Set environment variable $v first." } }
$rg = "rg-$Name"; $acr = "acr$Name"; $pg = "pg-$Name"; $redis = "redis-$Name"; $plan = "plan-$Name"; $app = $Name
Set-Location (Split-Path $PSScriptRoot -Parent)

az group create -n $rg -l $Location | Out-Null
az acr create -g $rg -n $acr --sku Basic | Out-Null
az acr build -r $acr -t "fixithub-api:$Tag" -f FixItHub.Api/Dockerfile .

az postgres flexible-server create -g $rg -n $pg -l $Location --version 17 --tier Burstable --sku-name Standard_B1ms --storage-size 32 `
  --admin-user fixithubadmin --admin-password $env:POSTGRES_ADMIN_PASSWORD --database-name fixithub --public-access 0.0.0.0 --yes   # 0.0.0.0 = allow Azure services
az redis create -g $rg -n $redis -l $Location --sku Basic --vm-size c0 | Out-Null
$redisKey = az redis list-keys -g $rg -n $redis --query primaryKey -o tsv

az appservice plan create -g $rg -n $plan --is-linux --sku B1 | Out-Null
az webapp create -g $rg -p $plan -n $app --deployment-container-image-name "$acr.azurecr.io/fixithub-api:$Tag" | Out-Null
az webapp identity assign -g $rg -n $app | Out-Null
$principal = az webapp identity show -g $rg -n $app --query principalId -o tsv
az role assignment create --assignee $principal --role AcrPull --scope (az acr show -n $acr --query id -o tsv) | Out-Null
az webapp config container set -g $rg -n $app --container-image-name "$acr.azurecr.io/fixithub-api:$Tag" --container-registry-url "https://$acr.azurecr.io"
az webapp update -g $rg -n $app --https-only true | Out-Null

$pgConn = "Host=$pg.postgres.database.azure.com;Port=5432;Database=fixithub;Username=fixithubadmin;Password=$($env:POSTGRES_ADMIN_PASSWORD);Ssl Mode=Require"
az webapp config appsettings set -g $rg -n $app --settings `
  ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_URLS=http://+:8080 WEBSITES_PORT=8080 Https__Redirect=false `
  "ConnectionStrings__Default=$pgConn" "ConnectionStrings__Redis=$redis.redis.cache.windows.net:6380,password=$redisKey,ssl=True,abortConnect=False" `
  "Jwt__Key=$($env:JWT_KEY)" "Assistant__OpenAI__ApiKey=$($env:OPENAI_API_KEY)" Database__MigrateOnStartup=true Database__Seed=true | Out-Null
az webapp config set -g $rg -n $app --generic-configurations '{"healthCheckPath":"/health/ready"}' | Out-Null

Write-Host "First start applies migrations + demo seed (Database__MigrateOnStartup=true). Afterwards run:"
Write-Host "  az webapp config appsettings set -g $rg -n $app --settings Database__MigrateOnStartup=false Database__Seed=false"
Write-Host "API: https://$app.azurewebsites.net   health: https://$app.azurewebsites.net/health/ready"
