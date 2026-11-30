# v1 reuse map

Moved out of the root CLAUDE.md to keep it short. v1 is read-only (root CLAUDE.md).

## Map (v1, read-only; all under `C:\Users\ADMIN\Codebase\jarvis\`)

| v2 piece | v1 source to copy and adapt |
|---|---|
| Model router, failover, first-token deadline | `jarviswebapi\Services\Providers\LlmProviderRouter.cs`, `ILlmProvider.cs` |
| Backup providers | `jarviswebapi\Services\Providers\BackupProviders.cs` |
| Groq client, Whisper filter | `jarviswebapi\Services\Providers\GroqProvider.cs` |
| Claude streaming | `jarviswebapi\Services\Providers\ClaudeProvider.cs` |
| Usage and quota tracking | `jarviswebapi\Services\Providers\AiQuotaTracker.cs` |
| PII redaction | `jarviswebapi\Services\PersonalInfoRedactor.cs` |
| Auth, 2FA | `jarviswebapi\Services\AppAuthentication.cs`, `TwoFactorAuthService.cs` |
| SignalR streaming | `jarviswebapi\Hubs\InterviewHub.Audio.cs` |
| Voice capture | `jarviswebapp\src\audio.ts`, `src\lib\speechEngine.ts` |
| Cold start, theme, install | `jarviswebapp\src\lib\backendWake.ts`, `src\hooks\useTheme.ts`, `src\components\InstallAppButton.tsx` |
| Hosting config | `jarviswebapp\netlify.toml`, `vercel.json`, `public\sw.js` |

Exact v1 file names may have moved; search v1 with Grep/Glob (read-only) if one is missing.

