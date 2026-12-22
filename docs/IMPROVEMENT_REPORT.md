# HelpDesk – Improvement Report

**Purpose:** list what genuinely needs to be added or fixed so the project stands out for implementation quality, working behaviour, performance and security.
**Basis:** a read of this repository, a run of the existing test suites, and a comparison with a competitor project from the same batch (`unironic-sujal/IT-Support--HelpDesk-System`). The competitor was read only, not run, and no code is copied from it.
**Status:** draft for review. Nothing has been implemented yet.

---

## 1. Verified baseline

| Check | Result |
|---|---|
| Backend build | 0 errors, 0 warnings |
| Backend tests (xUnit) | 208 of 208 pass |
| Frontend tests (Vitest) | 86 of 86 pass in 18 files |
| Frontend production build | Passes. Initial bundle 443 kB after lazy loading (was 615 kB, over the 500 kB budget) |
| .NET vulnerable packages | None reported |
| npm production vulnerabilities | 0 |
| Secrets in committed config | None |
| Hosting | API on MonsterASP (`helpdeskapp.runasp.net`); SPA on Vercel, with `/api/*` rewritten to the API |
| Controller authorization | Every controller requires auth. The only anonymous endpoint is `POST /api/auth/login` |
| Ticket visibility | Enforced in the query (`ApplyVisibilityFilter`), so requesters only see their own tickets |
| Rate limiting | Login, AI, uploads, writes and reports are all limited |
| Security headers | `nosniff`, `X-Frame-Options: DENY`, Referrer-Policy, Permissions-Policy, HSTS, no-store on auth responses |
| Account lockout | 5 failed attempts, 15-minute lockout |
| Password policy | Minimum 8 characters, digit required, uppercase and lowercase rules on temporary passwords |
| Logout | Rotates the user's security stamp, which invalidates all their existing JWTs. The token validator checks the stamp on each request |
| Attachments | Filename, MIME, file-signature, OOXML structure and safe-path checks in `AttachmentValidationHelper` |

**Correction to an earlier comparison:** logout does revoke sessions, through security-stamp rotation. Our gap is narrower than first stated. It is that logout revokes *all* of a user's sessions, not a single session, and there is no per-token revocation list.

---

## 2. Security gaps (priority order)

### S1 – No Content-Security-Policy (High)
- **Evidence:** the API sets several security headers (`Program.cs` ~line 520) but no `Content-Security-Policy`. `HelpDesk.Web/vercel.json` also sets no CSP.
- **Risk:** if an XSS bug appears in the Angular app, nothing limits where scripts can load from or send data.
- **Fix:** add a CSP to the SPA (via `vercel.json` headers or a `<meta>` tag): `default-src 'self'`, no inline scripts, `connect-src` limited to the API origin, `frame-ancestors 'none'`. Add the same to the API for its JSON responses.
- **Done when:** the header is present in the deployed site and the app still loads and works.

### S2 – JWT stored in `localStorage` (High)
- **Evidence:** `HelpDesk.Web/src/app/core/services/auth.service.ts` lines 41–42 store the access token in `localStorage`.
- **Risk:** any script running on the page (for example, through XSS or a compromised dependency) can read the token and use it from another machine until it expires.
- **Fix options:**
  - **Preferred:** move the token to an `HttpOnly`, `Secure`, `SameSite=Strict` cookie, and add anti-forgery protection for state-changing requests.
  - **Minimum:** keep `localStorage` but add S1 (CSP) and shorten the access-token lifetime, and document the trade-off.
- **Done when:** the chosen option is implemented, documented in `SECURITY.md`, and covered by a test.

### S3 – No forced password change for temporary passwords (High)
- **Evidence:** admins can create users with a `TemporaryPassword` (`CreateUserRequestDto.cs`), but nothing requires that password to be changed at first login.
- **Risk:** the admin's temporary password can stay in use indefinitely.
- **Fix:** add a `MustChangePassword` flag to the user. The API blocks everything except the change-password and logout endpoints until it is cleared. The web app shows a "Set a new password" screen that can't be skipped.
- **Done when:** a new user with a temporary password is forced to change it, and tests cover the blocked endpoints.

### S4 – No self-service change-password or reset flow (Medium)
- **Evidence:** no `change-password` or `forgot-password` endpoints exist.
- **Risk:** users can't change a password they already know, and locked-out users have no recovery path except an admin.
- **Fix:** add `POST /api/auth/change-password` (requires the current password, rotates the security stamp) and a forgot-password flow with single-use, expiring tokens sent by email. The email outbox already exists, so reuse it.
- **Done when:** both flows work end to end and are tested, including token expiry and reuse.

### S5 – No admin audit trail (Medium)
- **Evidence:** history tables exist for ticket status, priority and assignment only. User, role, category and settings changes are not recorded.
- **Risk:** no way to show who changed a user's role, a catalog item or a threshold, which matters for a finance system.
- **Fix:** add an `AuditEntry` table (actor, action, target, before/after summary, timestamp, IP). Write entries in the same transaction as the change. Never store passwords. Add a read-only admin screen with filters.
- **Done when:** changes to users, roles, categories and reimbursement settings each produce an audit row, and the admin screen lists them.

### S6 – Logout revokes all sessions, not one (Low)
- **Evidence:** `AuthService.LogoutAsync` rotates the security stamp, which ends every session for that user.
- **Risk:** a user who logs out on one device also logs out everywhere. Also, there is no way to end a single session.
- **Fix:** optional. Add a revoked-token table keyed by token ID (`jti`) for per-session logout. Keep the stamp rotation for password changes and account deactivation.
- **Done when:** logging out on one device leaves another device signed in, and tests cover both.

### S7 – AI prompt and output hardening needs proof (Medium)
- **Evidence (corrected):** redaction tests already existed in `AiAndEmailTests`. They did not check what reaches the provider. **Status: implemented.** `AiPriorityPrompt_NeverContainsRawSensitiveValues` captures the outbound prompt and asserts that no sensitive values are in it. `SECURITY.md` lists the controls.
- **Risk:** sensitive finance data could reach the external AI provider without anyone noticing.
- **Fix:** add a test suite with sample sensitive inputs and assert that none reach the outbound prompt. Also check that AI output is treated as text and never rendered as HTML.
- **Done when:** the redaction tests pass and an outbound prompt capture in a test shows no sensitive values.

### S8 – Dependency and secret scanning not automated (Medium)
- **Evidence:** the scans were run by hand today. Nothing runs them on each change.
- **Fix:** add Dependabot (or equivalent) and a secret-scanning step to the CI pipeline (see Section 3).
- **Done when:** a pull request that adds a vulnerable package or a secret fails the pipeline.

---

## 3. Engineering and delivery gaps

### E1 – No CI pipeline (High – judges check this first)
- **Evidence:** no `.github/workflows/` folder exists.
- **Fix:** add a GitHub Actions workflow with these jobs:
  1. **backend:** restore, `dotnet format --verify-no-changes`, build in Release, test with coverage, upload the coverage report.
  2. **frontend:** `npm ci`, lint, `ng test`, `npm run build` (the build fails if the bundle budget is exceeded).
  3. **security:** `dotnet list package --vulnerable`, `npm audit --omit=dev`, secret scan.
- **Done when:** the workflow runs green on a clean checkout and the badge is in the README.

### E2 – Deployment is live but not documented (Medium)
- **Evidence:** the app is already hosted. The API runs on MonsterASP (`helpdeskapp.runasp.net`), deployed with `deployment/deploy-api.ps1`, and the SPA runs on Vercel, which proxies `/api/*` to the API (`HelpDesk.Web/vercel.json`). The repo has no Dockerfile or docker-compose file. That is deliberate for this hosting setup and is not itself a gap.
- **Gap:** the deployment steps, environment settings, and the database migration process are not written down in one place a reviewer can follow. `deployment/HelpDesk_Production_Migrations.sql` and `appsettings.Production.example.json` exist, but nothing ties them together.
- **Fix:**
  1. Write `docs/DEPLOYMENT.md` covering the MonsterASP and Vercel setup, required settings, the migration step, and the rollback steps.
  2. Keep a local setup path that works from a clean machine: the README already covers this, so verify it by following it once.
  3. Optional, lower priority: add a Dockerfile and docker-compose for a one-command local run. This is useful for reproducibility but not required for the hosted app.
- **Done when:** a reviewer can deploy or run the app from the docs alone, and the README links to `DEPLOYMENT.md`.

### E3 – No end-to-end tests (High)
- **Evidence:** all tests are unit or integration tests. No browser-level test covers a real flow.
- **Fix:** add Playwright tests for three flows: requester raises a ticket, admin approves a reimbursement, and an unauthorized user is blocked from an admin page. Run them in CI against a local start of the API and web app (or against the hosted site, if the test account is safe to use there).
- **Done when:** the three flows pass in CI.

### E4 – Performance is not measured (Medium)
- **Evidence:** no load test or benchmark results exist.
- **Fix:** run a simple load test (k6 or similar) against the ticket list, the reports endpoint and ticket detail. Record p50 and p95 latency and throughput before and after any optimization. Put the table in the README.
- **Done when:** the README has a measured table with the test setup described.

### E5 – No API documentation (Low)
- **Evidence:** `HelpDesk.API.http` exists, but there is no OpenAPI page for judges to browse.
- **Fix:** enable Swagger/OpenAPI in development and document the security scheme (JWT bearer).
- **Done when:** the Swagger page loads in development and shows every endpoint.

### E6 – Documentation is split and incomplete (Medium)
- **Evidence:** the README links to two setup guides. There is no architecture overview, no security document and no list of endpoints.
- **Fix:** add `docs/ARCHITECTURE.md` (layers, outbox pattern, redaction, ticket visibility), `SECURITY.md` (each control, its test, and known limits) and a feature list in the README.
- **Done when:** a reviewer can answer "how is this secured?" from `SECURITY.md` alone.

---

## 4. Feature gaps (from the comparison)

Ordered by how much they matter for a helpdesk judge.

### F1 – SLA clock on tickets (High)
- **Why:** core helpdesk behaviour. Our project has priority but no response or resolution targets.
- **Fix:** add per-priority targets (for example, Critical: 4 hours to resolve). Pause the clock while a ticket is on hold. Show a countdown and an "at risk" or "breached" state. Add an SLA compliance figure to the admin dashboard.
- **Reuses:** the status and priority history tables already record the times needed.

### F2 – Ticket ratings (Medium)
- **Why:** closes the feedback loop and gives the admin a satisfaction number.
- **Fix:** the requester rates a resolved ticket (1–5, optional comment). One rating per resolution. Show the average on the admin dashboard.

### F3 – Reminders for overdue approvals and unanswered questions (Medium)
- **Why:** approvals that sit unanswered are a real problem in a finance workflow.
- **Fix:** a background job (the existing hosted-service pattern) sends one reminder to the approver after a set period. Make the period configurable in `SystemSettings`.

### F4 – Reimbursement enhancements (Medium – this is the differentiator)
- **Why:** it is our main advantage over the competitor. Make it stand out.
- **Fix options, pick one or two:**
  - Receipt upload with AI extraction of vendor, date and amount, checked against what the user typed.
  - Threshold rules shown on the form before submission, so users see why approval is needed.
  - A reimbursement report by category and month on the admin dashboard.
- **Done when:** the chosen feature has backend and frontend tests.

### F5 – Admin "All tickets" view with quick filters (Low)
- **Why:** the competitor has this, and admins use it daily.
- **Fix:** a page listing all tickets with filters for status, priority, assignee, and dates, plus quick views for unassigned and overdue.

---

## 5. What we already do well (keep and show these)

- Strict status workflow with HTTP 409 on invalid transitions and concurrent-edit protection.
- Email outbox with retry and exponential backoff, sent after the database commit.
- SQL-aggregated admin reports.
- Ticket visibility enforced in the database query, with tests for cross-user access.
- Attachment validation that goes beyond file extension checks.
- Rate limiting across sensitive endpoints.
- Lazy-loaded frontend, now under its bundle budget.
- Reimbursement workflow with a configurable threshold, which the competitor lacks.

---

## 6. Suggested order of work

| Step | Items | Why this order |
|---|---|---|
| 1 | E1 (CI), S8 (scans in CI) | Cheap, visible, and it protects every later change |
| 2 | S1 (CSP), S3 (forced password change), S4 (change password) | Closes the clearest security gaps |
| 3 | S2 (token storage) | Larger change; needs a design decision |
| 4 | F1 (SLA clock) | Biggest feature gap |
| 5 | S5 (audit trail), E3 (end-to-end tests), E2 (deployment docs) | Finance-grade evidence and demo readiness |
| 6 | F4 (reimbursement enhancements), E4 (measured performance), E6 (docs) | Makes the differentiator stand out and proves it |
| 7 | F2, F3, F5, S6, S7, E5 | Polish, as time allows |

---

## 7. Definition of done for the whole report

- Every item above has a test or a verifiable check, not only a code change.
- `SECURITY.md` lists each security control with the test that covers it.
- CI is green on a clean checkout.
- A reviewer can set up the app locally from the README, and deploy it from `docs/DEPLOYMENT.md`.
- The README shows measured performance and links to the architecture and security documents.

## 8. Open decisions for the team

1. **Token storage (S2):** cookie-based auth with anti-forgery, or keep `localStorage` with a CSP and shorter token lifetime?
2. **Reimbursement enhancement (F4):** receipt extraction, threshold transparency, or category reporting?
3. **Per-session logout (S6):** worth the extra table, or is stamp rotation enough for the scope?

