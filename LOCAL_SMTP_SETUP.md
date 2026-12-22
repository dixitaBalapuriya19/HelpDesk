
# HelpDesk Local SMTP Testing Configuration

By default, outbound email delivery in `HelpDesk.API` is **disabled** (`"Email:Enabled": false` in `HelpDesk.API/appsettings.json`). No SMTP host, username, or password is stored in `appsettings.json`, `appsettings.Development.json`, or `SystemSettings`.

## Configuration Keys (`Email` Section)

| Key | Description | Local Testing Example |
|---|---|---|
| `Email:Enabled` | Master switch for SMTP delivery | `true` (only in local User Secrets / env vars) |
| `Email:Host` | Local SMTP server hostname | `localhost` |
| `Email:Port` | Local SMTP port | `1025` (Mailpit) or `2525` (smtp4dev) |
| `Email:SecureSocketOptions` | `None`, `Auto`, `SslOnConnect`, `StartTls`, `StartTlsWhenAvailable` | `None` (for unencrypted local dev relays) |
| `Email:FromAddress` | Sender email address | `noreply@helpdesk.local` |
| `Email:FromName` | Sender display name | `HelpDesk Support` |
| `Email:Username` | SMTP username (required when `Enabled = true`) | `local-dev-user` |
| `Email:Password` | SMTP password (required when `Enabled = true`) | `local-dev-pass` |
| `Email:TimeoutMs` | Per-attempt timeout (1000–60000 ms) | `10000` |
| `Email:MaxRetries` | Retry attempts after failure (0–5) | `2` |
| `Email:RetryDelayMs` | Delay between retries (0–10000 ms) | `500` |
| `PublicApp:BaseUrl` | Web app origin used in password-reset links; required while `Email:Enabled` is `true` | `http://localhost:4200` |

> Never commit SMTP credentials to `appsettings.json` or `appsettings.Development.json`, and never store them in `SystemSettings`.

## Option 1: Mailpit (Docker or Standalone Binary)

**With Docker:**
```powershell
docker run -d --name helpdesk-mailpit -p 8025:8025 -p 1025:1025 axllent/mailpit --smtp-auth-accept-any --smtp-auth-allow-insecure
```

**Without Docker (Standalone Windows Binary):**
1. Download `mailpit-windows-amd64.zip` from the official Mailpit releases (`https://github.com/axllent/mailpit/releases`).
2. Extract `mailpit.exe` and run:
```powershell
.\mailpit.exe --smtp-auth-accept-any --smtp-auth-allow-insecure
```
- SMTP listener: `localhost:1025`
- Web inbox UI: `http://localhost:8025`

## Option 2: smtp4dev (.NET Global Tool, No Docker Required)

```powershell
dotnet tool install -g Rnwood.Smtp4dev
smtp4dev --smtpport 2525 --urls http://localhost:5005 --allowremoteconnections false
```
- SMTP listener: `localhost:2525`
- Web inbox UI: `http://localhost:5005`

## Configure HelpDesk.API via User Secrets (Recommended)

From `E:\Atmiya\Training_TGC\TGC_PROJECT_PHASE_1\HelpDesk_1\HelpDesk.API`:

```powershell
dotnet user-secrets set "Email:Enabled" "true"
dotnet user-secrets set "Email:Host" "localhost"
dotnet user-secrets set "Email:Port" "1025"
dotnet user-secrets set "Email:SecureSocketOptions" "None"
dotnet user-secrets set "Email:FromAddress" "noreply@helpdesk.local"
dotnet user-secrets set "Email:FromName" "HelpDesk Support"
dotnet user-secrets set "Email:Username" "local-dev-user"
dotnet user-secrets set "Email:Password" "local-dev-pass"
dotnet user-secrets set "PublicApp:BaseUrl" "http://localhost:4200"
```

Alternatively, pass environment variables in the shell before `dotnet run`:
```powershell
$env:Email__Enabled = "true"
$env:PublicApp__BaseUrl = "http://localhost:4200"
$env:Email__Host = "localhost"
$env:Email__Port = "1025"
$env:Email__SecureSocketOptions = "None"
$env:Email__FromAddress = "noreply@helpdesk.local"
$env:Email__Username = "local-dev-user"
$env:Email__Password = "local-dev-pass"
```

When finished testing, disable or clear the local override:
```powershell
dotnet user-secrets remove "Email:Enabled"
```
