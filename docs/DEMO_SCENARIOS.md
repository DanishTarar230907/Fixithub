# Demonstration scenarios – expected vs observed

Legend: ✅ observed in this repository's working system · 🧪 covered by automated tests (mocked) · ⬜ **to be recorded by the presenter** (needs your device/account; not observed here).
Environment of the observations: Windows 11 (26300), Docker 29.5.3, stack from `docker compose up -d --build`, `https://localhost:8443`, date 2026-12-13.

| # | Scenario | Expected | Observed |
|---|---|---|---|
| 1a | Read online, lose connectivity, read from SQLite, restore | Online: badge *Remote*. Offline (or **Read log → Simulate offline**): same page shows saved list, badge *Offline/Stale* + original timestamp. Restored: *Remote* again. Read log lists each read with source/outcome/ms | 🧪 `StrategyAndDecoratorTests`, `ClientCacheTests`, `RequestListViewTests.Labels_offline_data…`, `Decorator_*`. ⬜ Click-through in the MAUI window (toggle on `/diagnostics`, then open *My requests*) |
| 1b | Timeout shows labelled cached fallback; nothing cached → error + Retry | "The server did not respond in time. Showing the saved copy." / red alert + **Retry** | 🧪 `A_remote_timeout_falls_back…`, `A_failed_api_response_shows_an_error…`. ⬜ UI |
| 1c | 401/403 follow login / access-denied, never cached success | `/login` / `/unauthorized` | 🧪 `Authorization_failures_are_rethrown…`, `An_authorization_failure_is_reported_to_the_page…` ⬜ UI |
| 2a | Server cache hit/miss | 3 reads → miss 1, hit 2, DB calls 1 (categories and summary) | ✅ `GET /api/diagnostics/cache` after 3× `/api/categories` and 3× `/api/management/reports`: `categories.miss 1, hit 2, db 1; summary.miss 1, hit 2, db 1` |
| 2b | Mutation invalidation | After create/assign the Coordinator summary changes on the next read | ✅ Created a request as resident1 → `summary.invalidated 1`, Submitted count 3 → 4 on next read |
| 2c | Redis unavailable | Summary still served from DB, failure reported | ✅ `docker compose stop redis` → report returned (1.86 s first call), counters `redis.failure 1, summary.db 1`, `/health/ready` = `Degraded`; restart → hits resume |
| 2d | Client expiry, refresh, restart persistence, user scoping | See cache rules in README §5 | 🧪 `ClientCacheTests` (real SQLite file, fake clock; "restart" = new cache instance) ⬜ UI restart |
| 3a | Fresh Compose setup → migrations + seed → HTTPS | All 3 containers healthy; 6 users, 10 requests; `curl https://localhost:8443/health/ready` → `Healthy` with **no** `-k` | ✅ first `docker compose up -d --build` on empty volume: healthy in ≈30 s; coordinator and resident logins worked |
| 3b | Restart containers without data loss | Same records after `down`/`up` | ✅ 11 requests before and after `docker compose down` + `up -d`; assistant conversations also retained |
| 3c | MAUI over HTTPS | App signs in against `https://localhost:8443` | ✅ Release Windows build launches and stays responsive; HTTPS trust verified with curl (Windows trust store). ⬜ Sign-in click-through in the app window |
| 4 | Run automated suite | 109 tests pass; failed-API, recovered controls, permission-aware retrieval asserted | ✅ `./scripts/run-tests.ps1` → **109 passed, 0 failed** (`docs/TEST_REPORT.md`) |
| 5a | Real provider answer grounded in seeded data with citations | Answer cites `request:…`/`kb:…`, shown as numbered sources | ⬜ needs `OPENAI_API_KEY`. ✅ Adapter verified against a local OpenAI-compatible stand-in (not a real model): answer returned with 1 validated source *Leaking kitchen tap*, invented citation dropped |
| 5b | Denied cross-user question | "I can't find a request with that identifier among the records you are permitted to view." (provider not called) | ✅ resident1 asking about `a0000000-…-0005` (resident2's) via API; 🧪 `A_request_id_typed_by_the_user…` |
| 5c | Unsupported question | "The available records do not contain enough information to answer that question." | ✅ "What is the warranty on the roof tiles of the stadium?" via API; 🧪 |
| 5d | Provider failure recovery | HTTP 503, question saved, retry with same id gives one question + one answer | ✅ API with no key → 503 `{"error":"The assistant is temporarily unavailable. Your question was saved; please retry."}`; 🧪 `Provider_failure_keeps_the_saved_question…`, `A_failed_send_keeps_the_question…` |
| 5e | Markdown rendering | bold, lists, safe links; no raw HTML | 🧪 `Raw_html_and_unsafe_links…`, `SafeMarkdownTests`, `A_successful_exchange…`. ⬜ visual check |
| 5f | Reopen history after restart; ownership | Own conversations listed/reopened; other user → 404; delete works | ✅ other user's `GET conversations/{id}` → 404; history persisted across container restart. 🧪 ownership tests. ⬜ app restart UI |
| 5g | Prompt-injection record | Seeded note on request #6 is only evidence; cannot widen access | 🧪 `Retrieved_text_that_tries_to_override…`, `A_provider_that_obeys_the_injected_instruction…` |
| 6a | Main workflow through Azure | Health, login, read/update with invalidation, assistant | ⬜ **Not deployed** – see `docs/DEPLOYMENT_AZURE.md`. Endpoint: _(record here)_ |
| 6b | Two release builds, install/launch on one target | Windows + Android artifacts; launch one | ✅ Windows built **and launched**; ✅ Android APK built, ⬜ not installed (see `docs/PACKAGING.md` build record) |

## Suggested live-demo script (≈10 min)
1. `docker compose ps` (3× healthy) → open `https://localhost:8443/health/ready`.
2. Run the Windows build (`Docker` environment), sign in as `resident1@fixithub.local` / `Pass123!` → *My requests* (badge *Remote*).
3. **Read log → Simulate offline** → back to *My requests*: badge *Offline/Stale*, timestamp, notice; open a request you viewed earlier. Switch off → *Remote*; **Refresh**.
4. Assistant: "What is the status of my leaking kitchen tap request?" · "Can I cancel after a technician is assigned?" · "What is the warranty on the stadium roof?" · `What is the status of request a0000000-0000-0000-0000-000000000005?`
5. As coordinator: Reports → create a request as resident → Reports changes; `GET /api/diagnostics/cache` for counters; `docker compose stop redis` → Reports still loads.
6. `docker compose down && docker compose up -d` → data still there.
