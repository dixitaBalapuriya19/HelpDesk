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

### Running Tests

```bash
# Backend xUnit suite with coverage
dotnet test HelpDesk.Tests/HelpDesk.Tests.csproj --collect:"XPlat Code Coverage"

# Frontend Vitest suite & production build
cd HelpDesk.Web
npx ng test --watch=false
npm run build
```
