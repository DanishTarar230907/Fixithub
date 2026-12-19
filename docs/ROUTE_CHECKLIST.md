# FixItHub route checklist

Verification date: 2026-11-27. "Verified" means exercised in the running Windows app against the live API.

| Route | Implementation | Verification status |
|---|---|---|
| `/login` | Validated sign-in, specific error messages, return-URL redirect, token persistence | Verified (wrong password, validation, redirect after login) |
| `/register` | Resident-only registration, signs in on success | Verified (field validation, duplicate-email message, success signs in as Resident, re-login works) |
| `/unauthorized` | Access-denied page | Verified (`docs/screenshots/18-access-denied.png`) |
| `/dashboard` | Role-aware overview with live counters | Verified for all three roles |
| `/resident/requests` | Search + status/priority filters, cached fallback when offline | Verified |
| `/resident/requests/new` | Validated form, category list (cached for offline), offline draft queue | Verified online and offline (draft queued, synced once) |
| `/requests/{id:guid}` | Details, work history, assign / start / log work / cancel actions | Verified for resident, technician and coordinator |
| `/technician/requests` | Role-filtered job list | Verified |
| `/technician/requests/{id:guid}` | Shared detail route | Verified |
| `/coordinator/categories` | Category list with add, edit, delete | Verified (in-use category cannot be deleted) |
| `/coordinator/technicians` | Technician list with add, edit, delete, availability toggle, skill filter | Verified (delete blocked when history exists) |
| `/coordinator/requests` | Shared request list route | Verified |
| `/coordinator/reports` | Database-backed report with charts | Verified |
| `/sync` | User-partitioned queue and history, replay action | Verified (drafts replayed once, repeat sync creates no duplicates; stale technician note shown as Conflict with the saved text kept — `docs/screenshots/21-sync-conflict.png`) |

## Token refresh and offline conflict evidence

- **Expired / invalid access token (live):** after restarting the API with a different signing key, the app's next call returned 401, then `POST /api/auth/refresh` returned 200, then the retried call returned 200. No redirect or error was shown.
- **Concurrent refresh and rejected refresh (automated):** `FixItHub.Tests/TokenRefreshTests.cs` — ten parallel requests with an expired token cause exactly one refresh call; a rejected refresh token clears the session and surfaces the 401; failed logins are never retried.
- **Offline conflict (live):** a technician note written offline was queued, the request was completed on the server meanwhile, and syncing produced one `Conflict` row (HTTP 409) with the note text preserved and no retry loop.

## Automated tests

14 xUnit tests, all passing:

- `SeedDataTests` — idempotent seed counts.
- Request state-transition rules.
- `TokenRefreshTests` (4) — single refresh for concurrent expired-token calls, rejected refresh ends the session, failed logins are not retried.
- `SyncControllerTests` (7, real controller + real workflow + SQLite) — replaying an operation creates one request; an operation id used by another user is rejected with no side effects; a note is applied while the request is in progress; a stale note for a completed request, and a note from an unassigned technician, are conflicts and are not applied; replaying a note that completed the request returns the recorded result and applies it once; the request id is accepted in either spelling.

## Offline drafting

The category list is saved on the device after every sign-in and whenever the app starts with a valid session, so a resident can start a draft while offline. A device must have been signed in at least once, which sign-in already requires.

Screenshots are in `docs/screenshots/` (see its README).

## Assignment 2 additions
| Route | Access | Notes |
|---|---|---|
| `/assistant` | any signed-in user | New conversation starts on the first question |
| `/assistant/{ConversationId:guid}` | signed-in **owner** of the conversation | Others receive 404 from the API ("Conversation not found") |
| `/diagnostics` | any signed-in user | Read log (decorator entries) + *Simulate offline* switch |
