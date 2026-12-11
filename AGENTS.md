# AGENTS.md

This file provides guidance to every coding agent when working with code in this repository. CLAUDE.md points here; every coding agent reads this file first.

## Project overview

Sahulat Ghar Tak ("Convenience to your doorstep") — ASP.NET Core 8 backend for a home-services marketplace. A single app serves two audiences at once:

- **REST APIs** (`/api/*`) consumed by mobile/web clients, documented via Swagger at `/swagger`.
- **Admin/staff portal** — server-rendered MVC views (login at `/adminportal`) for managing providers, bookings, payments, categories, documents.
- **Public website + client/provider portal** — server-rendered MVC pages at `/` (marketing), `/login`, `/signup`, `/client/*` and `/provider/*`, which mirror the mobile app (login, requests, bookings, wallet, documents, notifications). The plan, decisions and status live in `docs/mobile-app/web-parity-*.md`. Notes for working on it:
  - Controllers are `PublicAccountController`, `PublicDashboardController`, `Client*Controller`, `Provider*Controller` and `NotificationsPortalController`. They call the same services as the REST API (never the HTTP API itself) and always take the client or provider id from the signed-in cookie, never from the form.
  - Cookie claims: `NameIdentifier` (login id), `UserType`/`Role` (the active role), `ProfileId` (the active profile), `ClientId` and `ProviderId` (both, for the dashboard switch).
  - Every `/provider/*` page except documents and pending sits behind `RequireVerifiedProviderFilter` (`Providers.IsVerified`).
  - Time display goes through `PktTimeHelper` / `TimeFormatPreference`; a visitor's own 12h/24h cookie overrides the admin default, except in the admin portal and the API.
  - Account deletion on the web is switched off (`DeleteAccountEnabled` flags); the public `/delete-account` page is unchanged.

## Commands

```bash
# Run the app (from repo root) — ensures SQL tunnel first if needed
./scripts/dev-run.ps1

# or directly
dotnet run --project HomeServicesPortal/HomeServicesPortal.csproj

# Build
dotnet build HomeServicesPortal/HomeServicesPortal.csproj

# EF Core migrations (target the relevant DbContext explicitly — see below)
dotnet ef migrations add <Name> --context AppDbContext --project HomeServicesPortal
dotnet ef database update --context AppDbContext --project HomeServicesPortal
```

There is no test project in this repo currently — `scripts/test-customer-service-requests-optional-preferred.ps1` is a manual smoke-test script (hits a running instance), not an automated test suite.

### Configuration setup (required before first run)

Config files with secrets are git-ignored; copy the examples and fill in values:

```bash
cd HomeServicesPortal
cp appsettings.example.json appsettings.json
cp appsettings.Development.example.json appsettings.Development.json
```

Minimum required: `ConnectionStrings:DefaultConnection` (SQL Server), `Jwt:Key` (32+ chars, plus `Issuer`/`Audience`), `FileStorage:ProviderDocuments`.

The app connects **directly** to the configured SQL Server — there is no local tunnel needed by default. `scripts/ensure-sql-tunnel.ps1` / `dev-sql-tunnel.ps1` are leftover from a prior Hostinger SSH-tunnel setup (`HomeServicesPortal/Infrastructure/DevSqlTunnelBootstrap.cs` is currently disabled/commented out in `Program.cs`); only touch these if reviving that setup.

### Admin portal login for testing

A git-ignored `.env` at the repo root holds the admin portal test login as `username=` and `password=` lines (under an "Admin Portal Login" heading). Agents need it to click through the admin pages (`/adminportal`, then `/Admin/...`) when verifying portal changes.

- Read the values from `.env` when needed (for example `grep '^username=' .env`). Use them only to log in to the portal while testing.
- Never copy the username or password into any tracked file, doc, commit message, log or chat reply, and never commit `.env` (it is already in `.gitignore`).
- Remember the DB is shared with production, so keep portal testing read-only unless the change under test needs a write, and restore anything you change.

### Headless CMS (Orchard Core): use the live CMS in dev

The `/about` and `/privacy-policy` pages, the public header nav (menu alias `main-menu`) and catch-all CMS pages come from the Sahulat CMS over GraphQL (`CmsContentService`, `CmsMenuService`; options in `Options/CmsOptions.cs`, config section `Cms`). Every CMS call fails soft: if the CMS is unreachable or returns nothing, the Razor fallback content in the views renders instead.

- Local dev points at the **live** CMS, not a local Orchard instance: `Cms:BaseUrl` = `https://cms.sahulatghartak.com`, `Cms:ClientId` = `sahulat-mvc-headless`, and `Cms:ClientSecret` = the OpenID client-credentials secret. These go in the git-ignored `HomeServicesPortal/appsettings.Development.json`.
- Where the secret is: on TAZ it is already set in `HomeServicesPortal/appsettings.Development.json` (`Cms:ClientSecret`). On another machine, copy it from TAZ's file or from the server (`/var/www/sahulatghartak/appsettings.Production.json`, key `Cms:ClientSecret`; the CMS side is `Sahulat__OpenIdClientSecret` in `/etc/sahulat-cms.env`), or ask Rayder.
- Never print the secret, paste it into chat or logs, or put it in a tracked file. The `*.example.json` files keep it blank.
- CMS pages, menus, and the catch-all negative (not-found) cache stay in memory for `Cms:CacheDurationMinutes` (1 minute on the server and in TAZ dev). The publish webhook below purges them right away, so the TTL is only a fallback if a webhook call fails. They share `CmsCacheSignal`, so one purge drops all of them. The OpenID access-token cache is not on that signal.
- The CMS calls `POST /cms-hooks/cache-purge` with header `X-Cms-Webhook-Secret` when content is published, unpublished, or deleted. The secret is `Cms:WebhookSecret` (environment `Cms__WebhookSecret`). Empty disables the endpoint (404). A missing or wrong secret returns 401 and does not purge. A match returns 204. The call is idempotent and does not write to the database. An optional JSON body (`contentType`, `contentItemId`, `event`) is logged only — never log the secret or the header. `cms-hooks` is a catch-all reserved prefix and the route is outside `/api`, so cookie-login redirects and the JWT challenge handlers do not apply. Example appsettings ship `WebhookSecret` blank; set the real value only on the server. On the server the CMS posts to `https://www.sahulatghartak.com/cms-hooks/cache-purge`, not `http://127.0.0.1:5003`, because `AllowedHosts` rejects (400) a request without a matching `Host` header.
- The live CMS holds production content, so treat it as read-only from dev. Change pages or menus only when the task is a content change, through the CMS admin at `https://cms.sahulatghartak.com/Admin`. Content lives in the CMS database, not in git.
- CMS code is a separate repo, `coditiumsolutions/CMS_Sahulat` (Orchard Core 3, net10.0, SQLite), deployed only by running its manual `Deploy Sahulat CMS to GCP` workflow. Locally it is at `..\Web CMS`.
- Leave `Cms:BaseUrl` empty to switch the CMS off; the site then serves only the Razor fallbacks.
## Architecture

### The two-DbContext situation (critical to understand before touching data access)

The app registers **two separate `DbContext`s side by side** in `Program.cs`, both pointed at the same SQL Server connection string:

- **`AppDbContext`** (`Data/AppDbContext.cs`) — the current, live-schema-aligned context. Auth, `Providers`, `ClientAddresses`, `CustomerServiceRequests`. All actively-documented mobile APIs (`api.txt`) use this.
- **`SahulatAppDbContext`** (`Data/SahulatAppDbContext.cs`, split with `SahulatAppDbContext.Auth.cs`) — the original/legacy context backing the admin MVC portal and an older booking workflow. Many of the tables it maps to are marked `[REMOVED]` in `db.txt` (the live schema doc) — querying through it can 500.

This is an **in-progress consolidation, not a stable pattern to imitate**. When adding new features:
- New REST API work → use `AppDbContext` and its entities (`Entities/*.cs` — `Client`, `Provider`, `ServiceBooking`, `CustomerServiceRequest`, etc.), not `Models/Entities/*.cs` (the older `SahulatAppDbContext`-side entities).
- Read `docs/audits/api-audit-report.md` before modifying or extending any existing endpoint — it tracks which endpoints are functional, non-functional, or redundant against the live DB, and which tables are dead.
- `api.txt` (mobile/client API reference) and `db.txt` (live DB schema) are the source of truth for what's actually deployed/working — prefer them over assumptions from reading controller code alone, since some controllers query removed tables.

### Layering

`Controllers` (MVC, admin portal) / `Controllers/Api` (REST, mobile clients) → `Services` (interface + implementation pairs, business logic) → `Repositories` (`IRepository<T>` generic + specialized repos like `IUserRepository`, `IProviderDocumentRepository`) → `Data` (the two DbContexts).

Cross-cutting:
- `Mappings/AuthMappingProfile.cs` — AutoMapper profile (DTO ↔ entity).
- `Middleware/ExceptionHandlingMiddleware.cs` — wraps the pipeline; non-dev unhandled exceptions on `/api/*` return a JSON `ApiResponse` instead of an HTML error page/redirect.
- `Options/` — strongly-typed config (`OtpOptions`, `FileStorageOptions`), bound in `Program.cs`.
- `Helpers/` — `PasswordHasher` (BCrypt), `PortalRoleConstants`, `UserTypeConstants`, `OtpTypeConstants`, `MobileNumberHelper`.

### Auth model (two schemes, split by request path)

- **APIs** (`/api/*`): JWT Bearer. `Program.cs` wires custom `OnChallenge`/`OnForbidden` handlers so failures return JSON `ApiResponse` with proper status codes instead of redirects.
- **Admin portal** (everything else): cookie auth, 8-hour sliding expiration, login path `/adminportal`. Backed by `UsersLogin` + `Staff` — **no ASP.NET Identity tables/migrations** are used.
- Both schemes are registered together; the `OnRedirectToLogin`/`OnRedirectToAccessDenied` cookie events branch on whether the request path starts with `/api` to decide JSON-vs-redirect, so any new auth-adjacent middleware needs to preserve that branching.

### Response conventions

API controllers return `ApiResponse<T>` (`Models/Api/ApiResponse.cs`) wrapping success/failure + message, not bare data or ASP.NET's default `ValidationProblem`. Model-validation failures are intercepted in `Program.cs` (`ApiBehaviorOptions.InvalidModelStateResponseFactory`) and reshaped into the same `ApiResponse` envelope — follow this convention for any new API controller rather than returning raw `BadRequest(ModelState)`.

### Idempotency

Mobile networks retry. Any endpoint that mutates state and could plausibly be retried (client-side timeout/retry logic, a double-tap, a race between two callers) must be safe to call twice with the same effect as calling it once — this applies whether the retry is a deliberate client retry or two legitimate callers racing (e.g. two providers accepting the same fanned-out job).

- Prefer a **conditional state transition** over check-then-act: guard the mutation on the row's *current* state (`WHERE Status = 'Pending'`, `AnyAsync` guard before inserting ledger rows, etc.) so a second call either no-ops or fails cleanly instead of double-applying an effect (double-charging a ledger, double-decrementing a counter, re-sending a notification).
- Where two callers can race for the same resource (e.g. first-accept-wins on a fanned-out booking), an atomic conditional update (`ExecuteUpdateAsync` with a `WHERE` on current state, checking the affected row count) is often simpler than a transaction and is `BookingService.cs`'s preferred pattern. A `BeginTransactionAsync` transaction works too (see `AuthService.ExecuteInTransactionAsync`, `PaymentService.RecordBookingCompletionAsync`) but **must** be wrapped in `_db.Database.CreateExecutionStrategy().ExecuteAsync(...)` — `EnableRetryOnFailure` is on in Development (`Program.cs`), and a bare `BeginTransactionAsync` throws `SqlServerRetryingExecutionStrategy does not support user-initiated transactions` there. This is easy to miss since it only surfaces in Development, not Production — verify by actually running the app locally, not just building.
- A retried call should return the *same successful response* (or a clearly-labeled "already done" response) rather than a generic error — see `POST /api/service-bookings/{id}/respond`'s accept path in `api.txt` for the pattern: same-provider re-accept returns 200 idempotent-success, a losing provider gets a distinct, well-defined 400 rather than a 500 or a silent double-effect.
- Endpoints that post financial ledger entries (`PaymentService.RecordBookingCompletionAsync` and similar) must guard against being invoked twice for the same source row (e.g. `AnyAsync` check for existing ledger rows before inserting) — a retry must never create a second set of ledger entries for the same booking/transaction.
- Document the idempotency behavior in `api.txt` next to the endpoint (what a retry does, what a race between two callers does) whenever it isn't the obvious default — don't leave it to be discovered by reading controller code.

## Deployment

GitHub Actions (`.github/workflows/deploy.yml`): push to `main` → `dotnet publish -c Release` → rsync to a GCP VM → restart the `sahulatghartak` systemd service. Production `appsettings*.json` are excluded from the rsync (preserved on the server). Manual/alternative scripts live under `deploy/gcp/` and `deploy/hostinger/`.

## WSL environment notes

This repo lives on the Windows filesystem (`D:\Ry Work [D]\...`) and is normally edited/built from Windows tooling (Visual Studio, etc.) with `core.autocrlf=true`. WSL's own git previously didn't see that setting, so WSL-side `git diff`/`git status` used to show every tracked file as modified (a CRLF-vs-LF false alarm). **Fixed** by setting `core.autocrlf=true` globally in WSL's own git config too, so both sides agree on line-ending handling — plain `git status`/`git diff`/`git add`/`git commit` from WSL Bash are safe to use directly now.

WSL still can't run the app or tests directly (only .NET 10 is installed there vs the app's net8.0 target) — for builds, running, or testing the app, use `powershell.exe` from WSL Bash, which reaches the Windows .NET 8 runtime:

```bash
powershell.exe -NoProfile -Command "Set-Location -LiteralPath 'D:\Ry Work [D]\Bahria Town\SahulatGharTak App\Web App'; dotnet build HomeServicesPortal/HomeServicesPortal.csproj"
```

- **Always use `-LiteralPath`, never plain `cd`/`Set-Location <path>`** — the `[D]` in the folder name is treated as a wildcard glob by PowerShell's path resolution and fails to resolve with a bare path argument.
- For commit messages with a body (or any `$`/backtick-containing text) when running git through PowerShell, don't pass it inline via `-Command` from bash — bash's own `$()`/backtick expansion mangles it before PowerShell ever sees it. Write a `.ps1` file under `/mnt/c/Windows/Temp/` (using a single-quoted `@'...'@` here-string for the message) and run it with `-File`, e.g. `powershell.exe -NoProfile -File 'C:\Windows\Temp\commit.ps1'`.
- Windows PowerShell 5.1 is what's installed (no `pwsh.exe`/PS7) — e.g. `Invoke-WebRequest -SkipCertificateCheck` isn't available; use the classic `ICertificatePolicy` bypass for self-signed HTTPS instead.
- A detached long-running process (e.g. `dotnet run` in the background) must use `Start-Process -PassThru -WindowStyle Hidden`, not `Start-Job` — jobs die when the launching `powershell.exe -File` process exits after each Bash tool call.
