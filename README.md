# HelpDesk – Enterprise Finance & Payroll Support System

A full-stack HelpDesk ticketing, approval, reimbursement, AI assistance, and reporting platform built with **ASP.NET Core 10**, **Entity Framework Core 10 (SQL Server)**, and **Angular 22**.

## Architecture

- **`HelpDesk.API/`** – ASP.NET Core Web API (.NET 10)
  - ASP.NET Core Identity + JWT Bearer authentication (`OnTokenValidated` security stamp & active-user checks)
  - Fixed-window rate limiting on `POST /api/auth/login` + HTTP security response headers middleware
  - FluentValidation (`HelpDesk.API/Validators/`) + global `FluentValidationActionFilter`
  - Strict ticket status workflow (`New`, `InProgress`, `Blocked`, `WaitingForApproval`, `Resolved`, `Reopened`) with HTTP `409 Conflict` on disallowed transitions and owner-only Requester reopening (`Resolved -> Reopened -> InProgress`)
  - Finance & Payroll catalog seeding (`CatalogSeeder`) with approved default priorities (`Critical`, `High`, `Medium`, `Low`) that preserves Admin customizations
  - Expense reimbursement workflow with configurable `SystemSettings` approval threshold (default ₹10,000)
  - Comment-associated & ticket attachments with disk/DB atomicity
  - In-app notifications + post-commit SMTP email dispatch (`MailKitSmtpEmailSender`) + sanitized `EmailLogs`
  - AI priority recommendation & on-demand ticket summarization (`OpenAiCompatibleAiProvider` + `AiRedactionHelper`)
  - SQL-aggregated Admin reporting endpoints (`/api/admin/reports/*`)
- **`HelpDesk.Tests/`** – xUnit + Moq + EF Core InMemory test suite
- **`HelpDesk.Web/`** – Angular 22 standalone SPA (JWT interceptor, role guards, ticket workspace, AI panel, approvals, notifications, Admin reporting)

## Local Development

### Prerequisites

- .NET 10 SDK
- SQL Server (LocalDB / Express / Developer)
- Node.js 24+ & npm

### Backend Setup

Configure required secrets via .NET User Secrets inside `HelpDesk.API/`:

```bash
cd HelpDesk.API
dotnet user-secrets set "Jwt:Key" "<base64-or-32plus-char-secret>"
dotnet user-secrets set "BootstrapAdmin:Email" "admin@helpdesk.local"
dotnet user-secrets set "BootstrapAdmin:Password" "<ADMIN_PASSWORD>"
dotnet ef database update
dotnet run
```

> Never reuse example or placeholder credentials in any real or public deployment.

See [LOCAL_AI_SETUP.md](LOCAL_AI_SETUP.md) and [LOCAL_SMTP_SETUP.md](LOCAL_SMTP_SETUP.md) for configuring live AI and SMTP credentials.

### Frontend Setup

```bash
cd HelpDesk.Web
npm install
npm start
```

### Database and Migrations

- Connection string: `ConnectionStrings:DefaultConnection`. The committed default in `HelpDesk.API/appsettings.json` targets `Server=localhost;Database=HelpDeskDb` with Windows integrated authentication. Override it with user secrets or the environment variable `ConnectionStrings__DefaultConnection`; never commit a real connection string with credentials.
- Apply migrations with `dotnet ef database update --project HelpDesk.API` (the `dotnet-ef` version is pinned in `dotnet-tools.json`; run `dotnet tool restore` first).
- Check that the model matches the migrations with `dotnet ef migrations has-pending-model-changes --project HelpDesk.API`.
- Migrations are not applied automatically to hosted databases. Review the SQL first (for example `deployment/SecurityHardening_Migration.sql`) and take a verified backup before applying anything to a shared database.

### Configuration Reference

Set values with user secrets (`dotnet user-secrets set "<Key>" "<Value>"` inside `HelpDesk.API/`) or the environment (use `__` for nested keys, for example `Jwt__Key`). Key names only; never commit values.

| Area | Keys |
|---|---|
| Database | `ConnectionStrings:DefaultConnection` |
| JWT | `Jwt:Key` (required, 32+ characters), `Jwt:Issuer`, `Jwt:Audience`, `Jwt:AccessTokenMinutes` |
| Bootstrap admin | `BootstrapAdmin:Email`, `BootstrapAdmin:Password`, `BootstrapAdmin:FirstName`, `BootstrapAdmin:LastName` |
| Email (SMTP) | `Email:Enabled`, `Email:Host`, `Email:Port`, `Email:SecureSocketOptions`, `Email:FromAddress`, `Email:FromName`, `Email:Username`, `Email:Password`, `Email:TimeoutMs`, `Email:MaxRetries`, `Email:RetryDelayMs` |
| AI (optional) | `Ai:Enabled`, `Ai:Provider`, `Ai:BaseUrl`, `Ai:Model`, `Ai:ApiKey`, `Ai:TimeoutMs`, `Ai:MaxRetries` |
| Public links | `PublicApp:BaseUrl` (base for password-reset links; required when `Email:Enabled` is true; `https://` required, `http://` only for `localhost`, `127.0.0.1` or `[::1]`; checked at startup, and may be empty when email is disabled) |
| Attachments | `AttachmentStorage:RootPath` (default `App_Data/Attachments`), `Attachments:*` quota keys |
| CORS | `Cors:AllowedOrigins` (exact origins; wildcards are ignored) |
| Reverse proxy | `ReverseProxy:Enabled`, `ReverseProxy:KnownProxies`, `ReverseProxy:KnownNetworks`, `ReverseProxy:EnableHsts` |
| Reminders | `TicketReminders:Enabled`, `TicketReminders:CheckIntervalMinutes`, `TicketReminders:AssigneeInactivityHours`, `TicketReminders:ApprovalPendingHours`, `TicketReminders:BatchSize` |
| Rate limits | `RateLimiting:*PermitLimit`, `AuthRateLimiting:LoginPermitLimit` |

Live AI and SMTP setup: [LOCAL_AI_SETUP.md](LOCAL_AI_SETUP.md) and [LOCAL_SMTP_SETUP.md](LOCAL_SMTP_SETUP.md).

### Authentication and Authorization

- Login issues a short-lived JWT (`POST /api/auth/login`). Tokens are validated for issuer, audience, signing key, HMAC-SHA256 algorithm, lifetime (1-minute clock skew) and a required expiry.
- Every request re-checks the user on the server: the account must be active, and the token's security stamp must match the database. Changing a password or deactivating an account invalidates existing tokens.
- Logout revokes only the current session (`RevokedTokens`, keyed by token id).
- Accounts lock out for 15 minutes after 5 failed sign-ins; login is rate-limited per client.
- Roles: `Requester`, `Assignee`, `Admin`. Controllers declare role or policy requirements (`AdminOnly`). Ticket-scoped resources (comments, attachments, approvals, reimbursements) also apply visibility rules in the service layer, so a Requester who is not the owner receives `404`, not the ticket.
- The Angular route guards are a usability layer only. The backend enforces every boundary; the HTTP authorization matrix in `HelpDesk.Tests/AuthorizationMatrixHttpTests.cs` checks it.

### Background Workers

All workers run as hosted services in the API process:

- **Ticket reminders** (`TicketReminderHostedService` → `TicketReminderProcessor`): notifies assignees of stale actionable tickets and Admins of long-pending approvals. Uses `LastAssigneeReminderAtUtc` / `LastReminderAtUtc` so each item is reminded at most once per interval.
- **Email outbox** (`EmailOutboxHostedService` → `EmailOutboxProcessor`): sends queued email. Claims rows under an SQL Server application lock, leases them with `LockedUntilUtc`, retries with exponential backoff up to `Email:MaxRetries`, and records sanitized error text only.
- **AI priority outbox** (`AiPriorityRecommendationHostedService` → `AiPriorityWorkProcessor`): same claim, lease, retry and backoff pattern for AI priority recommendations.

The outbox claim step is serialized across instances by an SQL Server application lock. Before running several API instances against one database, review the reminder processor's claim logic and the load it adds; this has not been load-tested.

Prompts and persisted payloads contain no passwords, tokens, API keys or SMTP credentials; the audit and logging code paths are covered by tests.

### Email

- Sending is disabled unless `Email:Enabled` is `true`. Messages are written to the `EmailOutboxItems` table and delivered by the email outbox worker.
- Delivery is logged in `EmailLogs` with sanitized error text.
- Password-reset emails link to `PublicApp:BaseUrl`. Reset tokens are never written to logs or audit records.

### Running Tests

```bash
# Backend: full xUnit suite (SQL tests use temporary databases; see HELPDESK_TEST_SQL_SERVER below)
dotnet test HelpDesk.slnx -c Release

# Backend authorization and reminder/approval integration tests only
dotnet test HelpDesk.Tests/HelpDesk.Tests.csproj -c Release --filter "FullyQualifiedName~AuthorizationMatrixHttpTests|FullyQualifiedName~TicketReminder|FullyQualifiedName~Approval"

# Frontend: Angular unit tests and production build (the build enforces bundle budgets)
cd HelpDesk.Web
npm ci
npx ng test --watch=false
npm run build

# Dependency audits
dotnet list HelpDesk.slnx package --vulnerable --include-transitive
npm audit --omit=dev --audit-level=high
```

The SQL integration tests use `HELPDESK_TEST_SQL_SERVER` when set (CI sets it from a secret). Without it they use `Server=localhost;Trusted_Connection=True`.

### End-to-End Tests (Playwright)

```bash
cd HelpDesk.Web
npm ci
npx playwright install chromium
npm run e2e
```

- Starts the Angular dev server on `http://localhost:4200` (or reuses one already running). The API must be running on the port `proxy.conf.json` targets (5129 by default).
- Anonymous tests need no accounts.
- Role tests need dedicated test accounts that you create in the **local** database. Set them through environment variables; they are skipped when unset: `E2E_REQUESTER_EMAIL`, `E2E_REQUESTER_PASSWORD`, `E2E_OTHER_TICKET_ID` (a ticket owned by another requester), `E2E_ASSIGNEE_EMAIL`, `E2E_ASSIGNEE_PASSWORD`, `E2E_ADMIN_EMAIL`, `E2E_ADMIN_PASSWORD`. Optional: `E2E_BASE_URL`.
- The suite does not create, edit or delete users. Do not point it at a hosted environment.

### Performance Tests (k6, local only)

Install k6 once (`winget install GrafanaLabs.k6`), start the API locally, then from the repository root:

```bash
k6 run -e BASE_URL=http://localhost:5129 -e DURATION=30s -e VUS=10 k6/helpdesk-local.js
```

- The script refuses any non-localhost `BASE_URL`.
- Anonymous scenarios (health, 401 gate) always run.
- Authenticated scenarios (ticket list and detail, filters, notifications, admin analytics) run only with `K6_REQUESTER_EMAIL` / `K6_REQUESTER_PASSWORD` and `K6_ADMIN_EMAIL` / `K6_ADMIN_PASSWORD`.
- Rate limits apply to a single client IP. For a load run on your own machine, you can raise them for that API process only, using environment variables such as `RateLimiting__GlobalPermitLimit`, `RateLimiting__ReportsPermitLimit` and `AuthRateLimiting__LoginPermitLimit`. Restore the defaults afterwards and never apply these settings to a shared or hosted environment.

### Security Considerations

- Secrets belong in user secrets, environment variables or the CI secret store. The CI SQL Server SA password is the repository secret `CI_SQL_SA_PASSWORD`; it is never written in workflow files.
- Swagger is enabled only in the Development environment.
- Responses carry a Content-Security-Policy and standard security headers. Unhandled exceptions return a generic error; details go to the server log only.
- Dependabot opens weekly dependency updates for NuGet, npm and GitHub Actions. CI runs `dotnet list package --vulnerable`, `npm audit` and gitleaks.
- See [SECURITY.md](SECURITY.md) for the reporting process.

### Deployment Prerequisites and Warnings

- Set every secret above in the target environment. Options are validated at startup (`ValidateOnStart`), so a missing or invalid required value stops the API from starting.
- Run `dotnet ef migrations list` and review pending migrations before deploying. Apply SQL scripts in `deployment/` manually after review, with a verified backup.
- Confirm `Cors:AllowedOrigins` lists only the deployed front-end origin.
- When `Email:Enabled` is `true`, `PublicApp:BaseUrl` must be set to the web app's `https://` origin. Plain `http://` is accepted only for localhost development. If it is missing or fails this rule, the API stops at startup. When email is disabled, the value may be empty.
- `AllowedHosts` must list the API hostname (the production example uses `helpdeskapp.runasp.net`). Do not leave it as `*` in production.

#### Reverse proxy and client IP addresses

The API is reached through a hosting proxy in production, so the client address the API sees is normally the proxy's address. Audit entries record that address in `IpAddress`.

- `ReverseProxy:Enabled` is `false` in the production example. While it is `false`, the API ignores `X-Forwarded-For` and `X-Forwarded-Proto` entirely, so audit IP addresses will be the proxy's address.
- To record the original client address, set `ReverseProxy:Enabled` to `true` and list the proxy's real address in `ReverseProxy:KnownProxies`, or its address range in `ReverseProxy:KnownNetworks`. Get these values from the hosting provider's documentation or control panel. Do not guess them.
- Only addresses listed there are trusted to set forwarded headers. A header from any other client is ignored, so a caller cannot choose the IP address that appears in the audit log.
- An incorrect list gives the wrong result in one of two ways. A missing proxy address leaves the proxy's address in the audit log. An overly broad network range lets clients spoof their address.
- Invalid addresses or networks stop the API at startup.
- The reminder and outbox workers start with the API; confirm they are healthy after deployment (`GET /api/health`).
