# Screenshots

Real captures of the running FixItHub MAUI Windows app (Blazor WebView content), taken on 2026-11-27 at 1400×900, plus two at phone width (420×860). They were produced by driving the running app, not mocked up. The window frame is not included, only the page the app renders.

Test setup: API on LocalDB with the demo seed data; accounts `resident1@`, `tech1@` and `coordinator@fixithub.local` (password `Pass123!`).

| File | Route | Role | What it shows |
|---|---|---|---|
| `01-login.png` | `/login` | signed out | Sign-in form, demo account shortcuts |
| `02-register.png` | `/register` | signed out | Resident registration |
| `03-resident-dashboard.png` | `/dashboard` | Resident | Hero, status counters, recent requests |
| `04-resident-requests.png` | `/resident/requests` | Resident | Searchable, filterable request cards |
| `05-resident-new-request.png` | `/resident/requests/new` | Resident | New request form with category and priority |
| `06-request-details-resident.png` | `/requests/{id}` | Resident | Details, work history, cancel action |
| `07-sync-queue.png` | `/sync` | Resident | Offline queue and sync history |
| `08-technician-dashboard.png` | `/dashboard` | Technician | Assigned-work overview |
| `09-technician-jobs.png` | `/technician/requests` | Technician | Jobs assigned to the technician |
| `10-technician-job-details.png` | `/requests/{id}` | Technician | Start work / log work and complete |
| `11-coordinator-dashboard.png` | `/dashboard` | Coordinator | Totals and minutes logged |
| `12-coordinator-requests.png` | `/coordinator/requests` | Coordinator | All requests |
| `13-coordinator-assign-technician.png` | `/requests/{id}` | Coordinator | Skill-filtered technician assignment |
| `14-coordinator-categories.png` | `/coordinator/categories` | Coordinator | Category CRUD |
| `15-coordinator-technicians.png` | `/coordinator/technicians` | Coordinator | Technician cards, skill filter, availability toggle |
| `16-coordinator-add-technician.png` | `/coordinator/technicians` | Coordinator | Add-technician dialog |
| `17-coordinator-reports.png` | `/coordinator/reports` | Coordinator | Status, category and technician reports |
| `18-access-denied.png` | `/coordinator/reports` | Resident | Role-based access denial |
| `19-mobile-dashboard.png` | `/dashboard` | Coordinator/Resident | Narrow-width layout |
| `20-mobile-menu.png` | `/dashboard` | same | Slide-in navigation on a narrow window |
| `21-sync-conflict.png` | `/sync` | Technician | Offline note rejected as stale: Conflict row, server reason, saved text kept |

All screenshots were taken against the live API; the conflict capture was produced by queueing a note offline, completing the request on the server, then syncing.
