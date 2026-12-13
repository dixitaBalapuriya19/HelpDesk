# HelpDesk Local & Live AI Provider Configuration

By default, external AI integration in `HelpDesk.API` is **disabled** (`"Ai:Enabled": false` in `HelpDesk.API/appsettings.json`). No API keys or secrets are stored in source control, `appsettings.json`, or `SystemSettings`.

## Configuration Keys (`Ai` Section)

| Key | Description | Default / Example |
|---|---|---|
| `Ai:Enabled` | Master switch for AI calls | `false` (set `true` via User Secrets / env vars) |
| `Ai:Provider` | Provider identifier label | `OpenAI` (or `Gemini`, `Groq`, `Ollama`) |
| `Ai:BaseUrl` | OpenAI-compatible chat-completions URL (HTTPS or loopback HTTP) | `https://api.openai.com/v1/chat/completions` |
| `Ai:Model` | Model name sent to provider | `gpt-4o-mini` |
| `Ai:ApiKey` | Secret API key (required when `Enabled = true`) | Supplied via User Secrets / env vars only |
| `Ai:TimeoutMs` | Per-attempt timeout (`1000`–`60000` ms) | `15000` |
| `Ai:MaxRetries` | Retries on HTTP `429`/`5xx`/timeout (`0`–`3`) | `1` |

## Option 1: OpenAI

From `E:\Atmiya\Training_TGC\TGC_PROJECT_PHASE_1\HelpDesk_1\HelpDesk.API`:
```powershell
dotnet user-secrets set "Ai:Enabled" "true"
dotnet user-secrets set "Ai:Provider" "OpenAI"
dotnet user-secrets set "Ai:BaseUrl" "https://api.openai.com/v1/chat/completions"
dotnet user-secrets set "Ai:Model" "gpt-4o-mini"
dotnet user-secrets set "Ai:ApiKey" "<YOUR_OPENAI_API_KEY>"
```

## Option 2: Google Gemini (OpenAI-Compatible Endpoint)

```powershell
dotnet user-secrets set "Ai:Enabled" "true"
dotnet user-secrets set "Ai:Provider" "Gemini"
dotnet user-secrets set "Ai:BaseUrl" "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions"
dotnet user-secrets set "Ai:Model" "gemini-2.5-flash"
dotnet user-secrets set "Ai:ApiKey" "<YOUR_GEMINI_API_KEY>"
```

## Option 3: Local Ollama (No External Key Required, Loopback HTTP)

```powershell
dotnet user-secrets set "Ai:Enabled" "true"
dotnet user-secrets set "Ai:Provider" "Ollama"
dotnet user-secrets set "Ai:BaseUrl" "http://127.0.0.1:11434/v1/chat/completions"
dotnet user-secrets set "Ai:Model" "llama3.1"
dotnet user-secrets set "Ai:ApiKey" "ollama-local"
```

When finished testing, disable AI in User Secrets:
```powershell
dotnet user-secrets remove "Ai:Enabled"
dotnet user-secrets remove "Ai:ApiKey"
```
