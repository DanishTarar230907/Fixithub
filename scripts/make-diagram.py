"""Generates docs/diagrams/architecture.svg (the README embeds it). Run: python scripts/make-diagram.py"""
W, H = 1240, 820
out = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {W} {H}" width="{W}" height="{H}" font-family="Segoe UI, Arial, sans-serif" font-size="13">',
       '<defs><marker id="a" markerWidth="10" markerHeight="8" refX="9" refY="4" orient="auto"><path d="M0,0 L10,4 L0,8 z" fill="#475569"/></marker></defs>',
       f'<rect width="{W}" height="{H}" fill="#ffffff"/>']
def box(x, y, w, h, title, lines=(), fill="#eef2ff", stroke="#6366f1", dash=False, bold=True):
    d = ' stroke-dasharray="6 4"' if dash else ''
    out.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="8" fill="{fill}" stroke="{stroke}" stroke-width="1.5"{d}/>')
    out.append(f'<text x="{x+10}" y="{y+20}" font-weight="{"700" if bold else "400"}" fill="#1e293b">{title}</text>')
    for i, l in enumerate(lines): out.append(f'<text x="{x+10}" y="{y+40+i*17}" fill="#334155">{l}</text>')
def arrow(x1, y1, x2, y2, label="", dy=-6, dx=0):
    out.append(f'<line x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}" stroke="#475569" stroke-width="1.5" marker-end="url(#a)"/>')
    if label: out.append(f'<text x="{(x1+x2)/2+dx}" y="{(y1+y2)/2+dy}" fill="#475569" font-size="11" text-anchor="middle">{label}</text>')
def zone(x, y, w, h, title, stroke):
    out.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="12" fill="none" stroke="{stroke}" stroke-width="2" stroke-dasharray="3 3"/>')
    out.append(f'<text x="{x+12}" y="{y+22}" font-weight="700" fill="{stroke}" font-size="14">{title}</text>')

zone(10, 10, 400, 790, "Client device - .NET MAUI Blazor Hybrid (Windows / Android)", "#7c3aed")
box(30, 50, 360, 100, "Razor pages & components", ["RequestListView, DataSourceBadge, Refresh, Retry", "AssistantChat, ConversationList,", "ChatMessage (safe Markdown), SourceList", "Reused: LoadingSpinner, AlertBox, ConfirmDialog"])
box(30, 180, 360, 135, "Injected client services (FixItHub.Client)", ["IRequestReadService -> LoggingRequestReadService (Decorator)", "   -> RequestReadService (fresh-cache check, fallback)", "IRequestReadStrategySelector: online -> Remote, offline -> Local", "RemoteApiRequestStrategy | LocalSqliteRequestStrategy", "HttpAssistantClient, ReadCacheInvalidator"])
box(30, 345, 360, 100, "SQLite on device (fixithub.db3)", ["ReadCacheRow: OwnerUserId, CacheKey,", "   RetrievedAtUtc, ExpiresAtUtc  (expiring read cache)", "SyncQueueItem: drafts + pending ops (kept per owner)"], fill="#f5f3ff", stroke="#7c3aed")
box(30, 475, 360, 70, "HttpClient + JWT/refresh handler", ["HTTPS only; cert validation stays ON", "Config: appsettings.{Development|Docker|Production}.json"])
box(30, 575, 360, 60, "MAUI SecureStorage", ["access / refresh tokens, current user"], fill="#f5f3ff", stroke="#7c3aed")
arrow(210, 150, 210, 180); arrow(210, 315, 210, 345, "read / write cache"); arrow(210, 445, 210, 475); arrow(210, 545, 210, 575)

zone(450, 10, 780, 520, "ASP.NET Core API (Clean Architecture) - same image locally and on Azure", "#0f766e")
box(470, 50, 360, 100, "Controllers (Api)", ["Auth, Requests, Categories, Management, Sync", "Assistant (/api/assistant/*), Diagnostics", "/health/live  /health/ready"], fill="#ecfdf5", stroke="#0f766e")
box(470, 180, 360, 90, "Application (interfaces, DTOs)", ["IRequestReader/Workflow, ICategoryService, IReportReader", "IAssistantService, IChatCompletionProvider", "IAssistantContextProvider, IServerCacheInvalidator"], fill="#ecfdf5", stroke="#0f766e")
box(470, 300, 360, 215, "Infrastructure (adapters)", ["EF Core repositories + Unit of Work (DbContext)", "Decorators: CachedCategoryService (IMemoryCache),", "   CachedReportReader (Redis), InvalidatingRequestWorkflow", "AssistantService: retrieve -> bound prompt -> provider", "   -> validate citations -> persist (owner-scoped)", "AssistantContextProvider: keyword retrieval, role-scoped", "OpenAiChatProvider (official OpenAI client)", "SeedData: users, 10 requests, notes, 10 KB entries"], fill="#ecfdf5", stroke="#0f766e")
arrow(650, 150, 650, 180); arrow(650, 270, 650, 300)
box(870, 50, 340, 70, "IMemoryCache (in API process)", ["category catalogue - TTL 600 s"], fill="#fff7ed", stroke="#c2410c")
box(870, 150, 340, 90, "Redis 7", ["Coordinator summary - TTL 60 s", "if unreachable -> database fallback + diagnostics"], fill="#fef2f2", stroke="#b91c1c")
box(870, 270, 340, 90, "PostgreSQL 17 (authoritative)", ["Identity, requests, work updates, categories,", "Conversation, ChatMessage, KnowledgeEntry"], fill="#eff6ff", stroke="#1d4ed8")
box(870, 390, 340, 125, "AI provider (OpenAI-compatible)", ["Key + model + endpoint live ONLY in server", "configuration (env / Key Vault).", "Receives bounded, permission-checked context;", "never called when no permitted evidence exists."], fill="#fdf4ff", stroke="#a21caf")
arrow(830, 380, 870, 90, "", 0); arrow(830, 400, 870, 190); arrow(830, 420, 870, 320); arrow(830, 460, 870, 450)

arrow(390, 505, 470, 100, "HTTPS + JWT", dy=-90, dx=-20)

zone(450, 560, 385, 240, "Local: Docker Compose", "#475569")
box(465, 595, 170, 45, "api  :8443 (HTTPS)", [], fill="#f8fafc", stroke="#475569", bold=True)
box(645, 595, 175, 45, "postgres  + named volume", [], fill="#f8fafc", stroke="#475569")
box(465, 655, 170, 45, "redis  (password)", [], fill="#f8fafc", stroke="#475569")
box(645, 655, 175, 45, "pgdata volume", [], fill="#f8fafc", stroke="#475569")
out.append(f'<text x="465" y="725" fill="#334155" font-size="12">Service names (postgres, redis) resolve inside the Compose network.</text>')
out.append(f'<text x="465" y="745" fill="#334155" font-size="12">Device/emulator -> https://localhost:8443 | https://10.0.2.2:8443</text>')
out.append(f'<text x="465" y="765" fill="#334155" font-size="12">Cert: scripts/new-dev-cert.ps1 (kept out of the repo)</text>')
zone(855, 560, 375, 240, "Azure (deployment)", "#0369a1")
box(870, 595, 345, 45, "App Service (Linux container) - HTTPS, /health/ready", [], fill="#f0f9ff", stroke="#0369a1")
box(870, 655, 165, 45, "Azure DB for PostgreSQL", [], fill="#f0f9ff", stroke="#0369a1")
box(1050, 655, 165, 45, "Azure Cache for Redis", [], fill="#f0f9ff", stroke="#0369a1")
out.append(f'<text x="870" y="725" fill="#334155" font-size="12">Secrets as App Service settings / Key Vault references.</text>')
out.append(f'<text x="870" y="745" fill="#334155" font-size="12">Client picks the endpoint via Config/appsettings.Production.json.</text>')
out.append('</svg>')
open('docs/diagrams/architecture.svg', 'w', encoding='utf-8').write('\n'.join(out).replace('&', '&amp;'))
print("ok")
