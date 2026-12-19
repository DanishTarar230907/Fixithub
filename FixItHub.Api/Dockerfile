# Build context is the repository root:  docker compose build   (see docker-compose.yml)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Restore first (layer cache): only the four backend projects are needed; the MAUI app and tests are excluded by .dockerignore.
COPY FixItHub.Domain/FixItHub.Domain.csproj FixItHub.Domain/
COPY FixItHub.Application/FixItHub.Application.csproj FixItHub.Application/
COPY FixItHub.Infrastructure/FixItHub.Infrastructure.csproj FixItHub.Infrastructure/
COPY FixItHub.Api/FixItHub.Api.csproj FixItHub.Api/
RUN dotnet restore FixItHub.Api/FixItHub.Api.csproj
COPY FixItHub.Domain/ FixItHub.Domain/
COPY FixItHub.Application/ FixItHub.Application/
COPY FixItHub.Infrastructure/ FixItHub.Infrastructure/
COPY FixItHub.Api/ FixItHub.Api/
RUN dotnet publish FixItHub.Api/FixItHub.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_ENVIRONMENT=Docker \
    ASPNETCORE_URLS=https://+:8443 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8443
USER $APP_UID
ENTRYPOINT ["dotnet", "FixItHub.Api.dll"]
