# Help Desk

A full-stack enterprise support ticketing, approval, reimbursement, AI assistance, and reporting platform built with **ASP.NET Core 10**, **Entity Framework Core 10 (SQL Server)**, and **Angular 22**.

Designed around the **Modern Ledger** (light) and **Dark Editorial** (dark) visual system — *precision in every request, clarity in every resolution*.

---

## Table of Contents

- [Features](#features)
- [Technology Stack](#technology-stack)
- [Architecture](#architecture)
- [Screenshots](#screenshots)
- [Prerequisites](#prerequisites)
- [Local Setup](#local-setup)
- [Configuration & Environment Variables](#configuration--environment-variables)
- [Database & Migrations](#database--migrations)
- [Testing](#testing)
- [Deployment](#deployment)
- [Security](#security)
- [Project Status](#project-status)
- [Future Improvements](#future-improvements)
- [License & Contribution](#license--contribution)

---

## Features

### Authentication & Access Control
- JWT Bearer authentication with server-side active-user, security-stamp, and per-session revocation (`RevokedTokens`) checks on every request.
- Role-based access control for **Requester**, **Assignee**, and **Admin**.
- Forced password change on first login (`MustChangePassword`) for Admin-provisioned accounts.
- Account lockout (5 failed attempts / 15 minutes) and endpoint-specific rate limiting.
- Self-service **Forgot Password** / **Reset Password** flow using single-use, 30-minute ASP.NET Core Identity tokens sent via HTML email.
- Consistent authentication pages (`/login`, `/account/forgot-password`, `/account/reset-password`, `/account/password`).

### Requester Workflow
- Role-specific dashboard with server-side ticket metrics and status donut chart.
- **My Tickets** with compact search, status, and priority filtering, pagination, and ticket creation.
- Ticket creation with category/subcategory selection and document attachments.
- Ticket details with comments, attachments, chronological status/priority/assignment history, and owner-only reopening (`Resolved → Reopened → InProgress`).
- **AI Knowledge Assistant** (`/assistant`) grounded in curated Help Desk documentation with safe fallback for unsupported personal-record/policy questions.
- In-app notifications and profile/theme controls.

### Assignee Workflow
- Role-specific dashboard with workload analytics, status/priority charts, and prioritized work queue.
- **Assigned Tickets** with compact horizontal search, status, and priority filtering.
- Ticket detail triage: status transitions, priority updates, comments, attachments, approval requests, AI priority recommendations, and on-demand ticket summaries.
- Presence/availability control integrated into the global profile dropdown.

### Admin Workflow
- Executive dashboard with reporting date-range filters, ticket trends, category/status/priority analytics, and pending approvals.
- **All Tickets** with structured two-row search, status, priority, requester, assignee, and created-date filters.
- **User Management**: create accounts, assign roles, activate/deactivate users.
- **Categories & Subcategories** management with unique name constraints.
- **Ticket Assignments**: manual, automatic, AI smart assignment recommendations (advisory), reassignment, and unassignment (including Resolved tickets).
- **Assignee Availability** overview and management.
- **Reimbursement Approvals** & **Reimbursements** tracking with configurable approval threshold (`SystemSettings`).
- **Audit Log** (`/admin/audit`) with UTC date filtering for account, role, category, settings, and password-reset events.
- **Email Logs** and background outbox monitoring.

### Background Processing
- **Email Outbox** (`EmailOutboxHostedService`): SQL Server application-lock claiming, lease expiry, exponential backoff retries, and sanitized error logging.
- **AI Priority Work Outbox** (`AiPriorityRecommendationHostedService`): durable background priority recommendation generation.
- **Ticket Reminders** (`TicketReminderHostedService`): notifies assignees of stale actionable tickets and Admins of long-pending approvals.

### UI & UX
- Dual themes: **Modern Ledger** (warm ivory, editorial serif headings, terracotta accent) and **Dark Editorial** (charcoal surfaces, copper accent).
- Stationary full-height sidebar with collapsible icon rail and mobile drawer overlay.
- Independent main-content scrolling, viewport-safe header tooltips/dropdowns, and accessible ARIA labeling.
- Responsive compact CSS Grid filter bars across all 10 filtering views.

---

## Technology Stack

| Layer | Technology |
|---|---|
| **Backend API** | ASP.NET Core 10 (`net10.0`), C# |
| **ORM & Database** | Entity Framework Core 10.0.16, SQL Server |
| **Auth & Security** | ASP.NET Core Identity, JWT Bearer (`10.0.16`), Rate Limiting, Security Headers |
| **Validation** | FluentValidation (`12.2.0`) |
| **Email** | MailKit (`5.0.0`), SMTP outbox + HTML password-reset mailer |
| **API Docs (Dev only)** | Swashbuckle / OpenAPI (`11.0.1`) |
| **Frontend SPA** | Angular `22.3.0` (standalone components, signals, lazy-loaded routes), TypeScript `~6.0.2` |
| **AI Integration** | OpenAI-compatible HTTP provider (configured for Gemini) with PII redaction (`AiRedactionHelper`) |
| **Testing** | xUnit, Moq, EF Core InMemory & SQL Server tests, Vitest (`5.0.0`), Playwright (`1.66.1`), k6 (local load script) |
| **Deployment** | Vercel (Angular frontend), RunASP / MonsterASP (ASP.NET Core API), DatabaseASP (SQL Server) |

---

## Architecture

```mermaid
flowchart LR
  User["Browser (Requester / Assignee / Admin)"]
  Vercel["HelpDesk.Web (Angular 22 / Vercel)"]
  API["HelpDesk.API (.NET 10 / RunASP)"]
  DB["SQL Server (HelpDeskDb)"]
  Workers["Background Hosted Services\n(Email Outbox, AI Work Outbox, Reminders)"]
  SMTP["SMTP Provider"]
  AI["OpenAI-Compatible AI Provider\n(Gemini)"]

  User --> Vercel
  Vercel -->|"/api/* proxy/rewrite"| API
  API --> DB
  API --> Workers
  Workers --> DB
  Workers --> SMTP
  Workers --> AI
  API --> SMTP
  API --> AI
```

### Repository Layout

```text
HelpDesk_1/
├── HelpDesk.API/          # ASP.NET Core 10 Web API, EF Core models, migrations, services, workers
├── HelpDesk.Web/          # Angular 22 standalone SPA, Modern Ledger & Dark Editorial styles, Playwright E2E
├── HelpDesk.Tests/        # xUnit unit, security, authorization matrix, and SQL integration tests
├── deployment/            # Production config template, Web Deploy script, idempotent SQL migration scripts
├── k6/                    # Local-only k6 performance test script
├── docs/                  # Project documentation and improvement report
├── .github/               # CI workflow and Dependabot configuration
├── HelpDesk.slnx          # .NET solution file
├── LOCAL_AI_SETUP.md      # Guide for configuring local AI provider secrets
├── LOCAL_SMTP_SETUP.md    # Guide for configuring local SMTP secrets
└── SECURITY.md            # Security reporting policy
```

---

## Screenshots

No committed screenshot assets are currently included in this repository. Recommended captures to add under `docs/screenshots/` later:
- Login & Password Reset (Modern Ledger & Dark Editorial)
- Requester Dashboard & My Tickets
- Assignee Dashboard & Assigned Tickets
- Admin Dashboard, All Tickets, Audit Log & Reimbursements
- Ticket Details & AI Knowledge Assistant
- Mobile responsive drawer (`390×844`)

---

## Prerequisites

- **.NET 10 SDK**
- **Node.js 24+** & **npm**
- **SQL Server** (LocalDB, Express, or Developer Edition)
- **Git**
- Optional: **k6** (for local load testing), **Playwright Chromium** (installed via `npx playwright install chromium`)

---

## Local Setup

### 1. Clone the repository

```bash
git clone https://github.com/dixitaBalapuriya19/HelpDesk.git
cd HelpDesk
```

### 2. Backend setup (`HelpDesk.API`)

Configure required local secrets with .NET User Secrets inside `HelpDesk.API/`:

```bash
cd HelpDesk.API
dotnet restore
dotnet user-secrets set "Jwt:Key" "<base64-or-32plus-char-secret>"
dotnet user-secrets set "BootstrapAdmin:Email" "admin@helpdesk.local"
dotnet user-secrets set "BootstrapAdmin:Password" "<STRONG_ADMIN_PASSWORD>"
dotnet user-secrets set "BootstrapAdmin:FirstName" "System"
dotnet user-secrets set "BootstrapAdmin:LastName" "Admin"
dotnet user-secrets set "PublicApp:BaseUrl" "http://localhost:4200"
```

Restore the pinned `dotnet-ef` tool, apply migrations, and start the API:

```bash
cd ..
dotnet tool restore
dotnet ef database update --project HelpDesk.API --startup-project HelpDesk.API --context HelpDeskDbContext
dotnet run --project HelpDesk.API
```

The API listens on `http://localhost:5129` (`GET /health` returns `Healthy`).

For optional SMTP and AI setup, see [LOCAL_SMTP_SETUP.md](LOCAL_SMTP_SETUP.md) and [LOCAL_AI_SETUP.md](LOCAL_AI_SETUP.md).

### 3. Frontend setup (`HelpDesk.Web`)

```bash
cd HelpDesk.Web
npm ci
npm start
```

Open `http://localhost:4200`. API calls to `/api/*` are proxied to `http://localhost:5129` via `HelpDesk.Web/proxy.conf.json`.

---

## Configuration & Environment Variables

Set secrets via `.NET User Secrets` locally or environment variables in hosting (use `__` for nested keys, e.g. `Jwt__Key`). Never commit real values.

| Section | Key Names | Required? | Notes |
|---|---|---|---|
| **Database** | `ConnectionStrings:DefaultConnection` | Yes | Local default targets `Server=localhost;Database=HelpDeskDb` (Windows auth) |
| **JWT** | `Jwt:Key`, `Jwt:Issuer`, `Jwt:Audience`, `Jwt:AccessTokenMinutes` | `Jwt:Key` required | Minimum 32-byte key; keep stable across deploys |
| **Bootstrap Admin** | `BootstrapAdmin:Email`, `BootstrapAdmin:Password`, `BootstrapAdmin:FirstName`, `BootstrapAdmin:LastName` | Initial setup only | All four must be set together; skips safely if Admin already exists |
| **Public App URL** | `PublicApp:BaseUrl` | Required when `Email:Enabled=true` | HTTPS required except for `localhost` / `127.0.0.1` / `[::1]` |
| **CORS** | `Cors:AllowedOrigins` | Production | Exact origins only (no wildcards) |
| **Email (SMTP)** | `Email:Enabled`, `Email:Host`, `Email:Port`, `Email:SecureSocketOptions`, `Email:FromAddress`, `Email:FromName`, `Email:Username`, `Email:Password`, `Email:TimeoutMs`, `Email:MaxRetries`, `Email:RetryDelayMs` | Optional | Disabled by default (`false`) |
| **AI Provider** | `Ai:Enabled`, `Ai:Provider`, `Ai:BaseUrl`, `Ai:Model`, `Ai:ApiKey`, `Ai:TimeoutMs`, `Ai:MaxRetries` | Optional | Disabled by default (`false`) |
| **Reminders** | `TicketReminders:Enabled`, `TicketReminders:CheckIntervalMinutes`, `TicketReminders:AssigneeInactivityHours`, `TicketReminders:ApprovalPendingHours`, `TicketReminders:BatchSize` | Optional | Safe numeric defaults in `appsettings.json` |
| **Attachments** | `AttachmentStorage:RootPath`, `AttachmentStorage:MaxFileSizeBytes`, `AttachmentStorage:AllowedExtensions` | Optional | Defaults to `App_Data/Attachments` |
| **Rate Limiting** | `AuthRateLimiting:LoginPermitLimit`, `RateLimiting:*PermitLimit` | Optional | Per-client / per-user limits |
| **Reverse Proxy** | `ReverseProxy:Enabled`, `ReverseProxy:KnownProxies`, `ReverseProxy:KnownNetworks`, `ReverseProxy:EnableHsts` | Optional | Enable only with exact proxy IPs/ranges |

---

## Database & Migrations

EF Core migrations live in `HelpDesk.API/Migrations/` (8 migrations ending with `20261218112931_AddReminderTrackingAndIndex`).

- **Fresh developer database**: Run `dotnet ef database update --project HelpDesk.API --startup-project HelpDesk.API --context HelpDeskDbContext`.
- **Check model drift**: `dotnet ef migrations has-pending-model-changes --project HelpDesk.API`.
- **Production databases**: Migrations are **not** auto-applied on startup. Always take a verified backup first, inspect the idempotent SQL scripts in `deployment/` (such as `deployment/HelpDesk_Production_Migrations_20261222.sql`), and apply only unapplied migrations.

---

## Testing

```bash
# Full solution Release build (use -m:1 if running in a restricted multi-node environment)
dotnet build HelpDesk.slnx -c Release

# Backend Release test suite (unit, security, authorization matrix & SQL integration tests)
dotnet test HelpDesk.Tests/HelpDesk.Tests.csproj -c Release

# Frontend unit tests (Vitest)
cd HelpDesk.Web
npm test -- --watch=false

# Frontend production build
npm run build

# Playwright E2E smoke tests (anonymous; no credentials needed)
npx playwright test e2e/unauthenticated.spec.ts

# Playwright role-based E2E tests (see HelpDesk.Web/e2e/README.md for env vars)
npx playwright test e2e/roles.spec.ts
```

Local load testing with k6 (`k6/helpdesk-local.js`) is localhost-only and requires `K6_REQUESTER_*` / `K6_ADMIN_*` environment variables for authenticated scenarios.

---

## Deployment

- **Frontend (Vercel)**: Root directory `HelpDesk.Web`. Configured via `HelpDesk.Web/vercel.json`, which rewrites `/api/:path*` to the hosted API, falls back SPA routes to `/index.html`, and applies strict security headers (`CSP`, `HSTS`, `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`).
- **Backend (RunASP / MonsterASP)**: ASP.NET Core 10 Web API deployed via `deployment/deploy-api.ps1` (Web Deploy) or ZIP upload. `appsettings*.json` files are excluded from packages so server-side environment variables are never overwritten.
- **Database (DatabaseASP SQL Server)**: Schema managed manually via reviewed idempotent SQL scripts.
- **Note**: Free-tier hosting availability, sleep/idle timeouts, and resource limits are controlled by the hosting providers and may change over time.

See `deployment/appsettings.Production.example.json` for a secret-free production configuration template.

---

## Security

- Backend enforces all authorization (`AdminOnly` policy, role checks, and service-layer visibility filters returning `404` for inaccessible tickets). Angular route guards are a UX layer only.
- JWTs are validated for issuer, audience, key, algorithm, expiry, active user status, security stamp, and session revocation (`RevokedTokens`).
- Passwords use ASP.NET Core Identity hashing with forced first-login change for Admin-created accounts, 5-attempt / 15-minute lockout, and rate limiting.
- Reset tokens are single-use (30 minutes) and never logged or stored in `EmailOutboxItems`.
- AI prompts are sanitized via `AiRedactionHelper` before reaching external providers.
- Swagger is enabled only in Development.
- CI runs dependency vulnerability audits and secret scanning (`.gitleaks.toml`).
- See [SECURITY.md](SECURITY.md) for vulnerability reporting guidance.

---

## Project Status

Last verified locally on branch `redesign/modern-ledger-dark-editorial` (commit `469d12d`):
- **Backend Release build**: `0` warnings, `0` errors
- **Backend Release tests**: `328` passed, `0` failed, `0` skipped
- **Angular unit tests**: `26` test files, `137` passed, `0` failed, `0` skipped
- **Angular production build**: succeeded (`0` errors)
- **Playwright anonymous E2E smoke tests**: `8` passed, `0` failed

*(Last verified snapshot; re-run tests after any changes.)*

---

## Future Improvements

- Self-hosted `.woff2` files for `Fraunces`, `Inter`, and `JetBrains Mono` under `HelpDesk.Web/public/fonts/` so exact typography loads under Vercel's `font-src 'self'` CSP.
- Committed UI screenshots in `docs/screenshots/` for both Modern Ledger and Dark Editorial themes.
- Automated multi-viewport visual regression tests in CI.

---

## License & Contribution

No open-source license file is currently specified for this repository.

To contribute, create a feature branch from `main`, keep changes focused with corresponding unit/integration tests, verify both backend and frontend builds pass without introducing secrets, and open a pull request.
