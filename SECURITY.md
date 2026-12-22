
# Security

This document lists the security controls in HelpDesk, the test that covers each one, and the known limits.

## Reporting

If you find a security problem, do not open a public issue. Contact the project owner directly.

## Controls

### Authentication and sessions

| Control | Where | Covered by |
|---|---|---|
| Passwords: minimum 8 characters, uppercase, lowercase, digit and symbol required | `Program.cs` (Identity options) | Identity configuration; `ChangePassword_*` tests in `SecurityHardeningTests` |
| Account lockout after 5 failed sign-ins, 15-minute lockout | `Program.cs` | `RateLimitingTests`, `Phase103C2SecurityAndPaginationTests` |
| Login rate limit (10 per minute per IP), also applied to password change, forgot and reset | `Program.cs`, `AuthController` | `RateLimitingTests` |
| JWT validation: issuer, audience, signing key, algorithm (HS256 only), lifetime, 1-minute clock skew | `Program.cs` | `Phase103C3IntegratedHttpSmokeTests` |
| Every request re-checks the user is active and the security stamp matches | `Program.cs` (`OnTokenValidated`) | `Phase103C2SecurityAndPaginationTests` |
| Per-session logout: logging out revokes only that token (`jti`); the user's other sessions stay valid | `AuthService.LogoutAsync`, `RevokedToken` | `Logout_RevokesOnlyTheGivenSession_*`, `Http_Logout_EndsOnlyThisSession` |
| Changing or resetting a password rotates the security stamp, which signs out every session | `AuthService` | `ChangePassword_Success_*`, `Http_TemporaryPassword_*` |
| Admin-issued temporary passwords must be replaced at first sign-in. Until then, every endpoint except change-password, profile and sign-out returns `403 PASSWORD_CHANGE_REQUIRED` | `UserManagementService`, `Program.cs` middleware, `PasswordChangeRules` | `Http_TemporaryPassword_BlocksEverythingUntilPasswordIsChanged` |
| Self-service change password (requires the current password) | `POST /api/auth/change-password` | `ChangePassword_WrongCurrentPassword_IsRejected`, `Http_TemporaryPassword_*` |
| Forgot password: the response is the same for known and unknown emails; no mail is sent for unknown emails | `POST /api/auth/forgot-password` | `ForgotPassword_UnknownEmail_*`, `ForgotPassword_KnownEmail_*`, `Http_ForgotPassword_*` |
| Reset links are single-use and expire after 30 minutes | `DataProtectionTokenProviderOptions`, `ResetPassword` | `ResetPassword_WithEmailedToken_*`, `ResetPassword_TamperedOrWrongUserToken_*` |
| Reset emails are sent directly, not stored in the outbox, so the token is never written to a table | `PasswordResetMailer` | Code review; the link and token are never logged |

### Authorization

| Control | Where | Covered by |
|---|---|---|
| Every controller requires authentication. The only anonymous endpoints are login, forgot-password and reset-password | Controllers | `Phase103C3IntegratedHttpSmokeTests` |
| Admin-only endpoints (users, catalogue, settings, reports, audit) require the Admin role | `AuthorizationPolicies.AdminOnly` | `Http_AuditLog_IsAdminOnly`, `Phase103C3IntegratedHttpSmokeTests` |
| Ticket visibility is enforced in the database query, so requesters only see their own tickets | `TicketService.ApplyVisibilityFilter` | `DashboardSummaryAndAssignmentFilterTests` and others |
| The SPA's route guards also redirect users with a temporary password | `auth.guard.ts` | `security-flows.spec.ts` |

### Audit trail

| Control | Where | Covered by |
|---|---|---|
| Changes to accounts (create, profile, roles, status), categories, sub-categories and the reimbursement threshold write an audit entry in the same transaction | `AuditService`, `UserManagementService`, `CategoryService`, `SystemSettingsService` | `CreatingACategory_WritesAnAuditEntry_*` |
| Entries record the actor, time, IP address and a short summary. Passwords are never recorded | `AuditEntry` | `CreatingACategory_WritesAnAuditEntry_*` |
| Read-only, admin-only audit screen with filters and paging | `GET /api/admin/audit`, `admin-audit.component.ts` | `AuditLogQuery_FiltersByAreaAndPages_*`, `Http_AuditLog_IsAdminOnly` |
| A user's password change is audited as `PasswordChanged`. A reset through the emailed link is audited as `PasswordResetCompleted`. The two never share an action name | `AuthService.ChangePasswordAsync`, `AuthService.ResetPasswordAsync` | `ChangePassword_WritesPasswordChangedAudit_AndNeverThePasswordResetAction`, `PasswordReset_AuditsRequestAndCompletionWithoutSecrets_RotatesStamp_AndClearsLockout` |

### Input, data and AI

| Control | Where | Covered by |
|---|---|---|
| Attachments: filename, MIME type, file signature, OOXML structure and safe-path checks | `AttachmentValidationHelper` | `AttachmentValidation_*` in `Phase103C2SecurityAndPaginationTests` |
| AI prompts are redacted before leaving the server (emails, card and account numbers, PAN, IFSC, spaced 12-digit IDs, phone numbers, salary and payroll terms, employee codes, API keys) | `AiRedactionHelper` at every AI call site | `AiRedactionHelper_*` tests in `AiAndEmailTests`, `AiPriorityPrompt_NeverContainsRawSensitiveValues` |
| AI output is shown as text. The SPA does not use `innerHTML` or bypass sanitization | Angular templates | Code review: no `innerHTML` in `HelpDesk.Web/src` |
| Password payloads are length-limited (128 characters) so very long inputs are not hashed | Validators in `PasswordRequestValidators.cs` | `ChangePassword_*` |

### Transport and browser

| Control | Where | Covered by |
|---|---|---|
| API responses: `Content-Security-Policy: default-src 'none'; frame-ancestors 'none'`, `nosniff`, `X-Frame-Options: DENY`, Referrer-Policy, Permissions-Policy, HSTS | `Program.cs` | `Http_ApiResponses_CarryAContentSecurityPolicy` |
| Web app: Content-Security-Policy (`script-src 'self'`, no external origins, `frame-ancestors 'none'`), plus the same security headers | `HelpDesk.Web/vercel.json` | Not yet checked on the live site. After each deploy, confirm the headers on the Vercel URL and that the app still loads |
| Authentication responses are not cached | `Program.cs` | Code review |
| Password-reset links use `PublicApp:BaseUrl`. When `Email:Enabled` is true the API refuses to start unless it is set and is `https://`, or `http://` on localhost, with no credentials, query or fragment. The error names the setting but does not echo the value | `PublicAppOptions`, `PublicAppOptionsValidator`, `Program.cs` (`ValidateOnStart`) | `PublicAppOptionsValidationTests` |

### Supply chain and secrets

| Control | Where | Covered by |
|---|---|---|
| Dependabot opens update pull requests for NuGet, npm and GitHub Actions | `.github/dependabot.yml` | Configuration |
| CI fails on known-vulnerable NuGet packages, high-severity production npm advisories, or committed secrets | `.github/workflows/ci.yml` (`security` job) | CI run |
| Secrets are kept out of the repository (user secrets locally, host settings in production). Publish profiles are git-ignored | `.gitignore`, `deployment/` | Review |

## Known limits

These are known and deliberately left as they are, or cannot be closed in this codebase alone.

1. **JWT in browser storage.** The access token is stored in `localStorage`. A script that runs on the page could read it. The mitigations are the Content-Security-Policy above (which blocks third-party scripts) and a 30-minute token lifetime. The stronger fix is an `HttpOnly` cookie with anti-forgery protection. That was not done because it needs to be verified against the Vercel-to-MonsterASP proxy, which cannot be tested from the development machine.
2. **Reset-email timing.** For a known account the server sends the reset email before it replies, so response time is slightly longer than for an unknown address. The response body is identical. Rate limiting limits how far this can be exploited. Sending in the background would close it fully.
3. **Token lifetime has no refresh.** Sessions end after 30 minutes. Users sign in again. A refresh-token flow would need its own design. The lifetime is set by `Jwt:AccessTokenMinutes`. The committed default and `deployment/appsettings.Production.example.json` both use 30. The live hosted value must be checked in the hosting control panel, because it is not visible from the repository.
4. **Per-session revocation list grows until the token expires.** Expired rows are removed on each logout.
6. **Audit IP addresses depend on reverse-proxy configuration.** `ReverseProxy:Enabled` is `false` in the production example, which ignores forwarded headers. Behind the hosting proxy, audit entries then record the proxy's address. To record real client addresses, enable `ReverseProxy` and list the proxy's real address or network. The README explains the steps. The addresses must come from the hosting provider and are not set in this repository.
5. **Email must be enabled for password reset to work.** With email disabled, reset requests are logged and nothing is sent. When email is enabled, `PublicApp:BaseUrl` must be set to the web app's HTTPS origin, and startup fails otherwise. When email is disabled it may be empty.
7. **Requester reminders are not implemented.** The `Ticket.LastRequesterReminderAtUtc` column is reserved and unused. No ticket state requires a requester action, so no reminder is sent to requesters.
