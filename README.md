# ECWatchdog: Endpoint Central SQL watchdog

A Windows service that runs on the Endpoint Central server. Every minute it loads the
Endpoint Central web console. If the page shows a SQL Server connection error several
times in a row, it restarts the **ManageEngine UEMS - Server** service. Endpoint Central's
other services stop and start along with that one.

## Install
1. Copy `ECWatchdog.exe`, `appsettings.json` and `install.ps1` to the EC server.
2. Edit `appsettings.json` (see below). At minimum, check `Url` and the patterns.
3. In an elevated PowerShell window, run: `powershell -ExecutionPolicy Bypass -File .\install.ps1`

The service is installed as **Endpoint Central SQL Watchdog** with delayed automatic start
and runs as LocalSystem.

## Test before you rely on it
- `ECWatchdog.exe --check` runs one probe and prints `Healthy`, `DatabaseError` or
  `Unreachable`, along with the text that matched.
- Set `"DryRun": true` to have the service log the restarts it *would* do without doing them.
- **Confirm the patterns match your real error page.** The next time the error appears, save the page
  (or copy its text) and make sure one of the `ErrorPatterns` matches it. Each pattern is a
  case-insensitive .NET regular expression. To be safe, add the exact phrase from your page.

## Settings (`appsettings.json` → `Watchdog`)
| Setting | Default | Meaning |
|---|---|---|
| `Url` | `https://localhost:8383/` | Console URL to probe (use `http://localhost:8020/` for HTTP) |
| `ErrorPatterns` | several | Regexes that identify the DB error page |
| `CheckIntervalSeconds` | 60 | Time between probes |
| `FailureThreshold` | 3 | Consecutive error pages needed before a restart |
| `ServiceNames` | UEMS / DesktopCentral | Service short or display names; the first one found is used |
| `CooldownAfterRestartSeconds` | 900 | No probing while EC starts back up |
| `MaxRestartsPerDay` | 6 | Prevents restart loops |
| `SqlHost` / `SqlPort` | blank / 1433 | If set, waits until SQL accepts TCP connections before restarting |
| `KillProcessOnStopTimeout` | true | Kills the wrapper/java process tree if the stop hangs |
| `RestartWhenUnreachable` | false | Also restart if the console doesn't respond at all |
| `DryRun` | false | Log only |

Restart the watchdog service after you change the config.

## Logs
- `%ProgramData%\ECWatchdog\watchdog.log` (rolls over at 5 MB)
- Windows Application event log, source `ECWatchdog` (warnings and restarts)

## Releases
Every push to `main` triggers GitHub Actions. It builds `ECWatchdog.exe` and publishes it as a release
tagged `v<Version>.<build number>`, where `Version` comes from `ECWatchdog.csproj`. Each release includes the .exe
and `ECWatchdog-win-x64.zip`, which also contains the config and install scripts.

## Build from source
```
dotnet publish -c Release
```
The output is a self-contained single-file `ECWatchdog.exe` (win-x64). The server doesn't need .NET installed.
