# Updater end-to-end smoke test (v0.15 Task 11, local-first gate).
# Runs the REAL UpdateService code (linked into tests/UpdaterSmoke)
# against the LIVE GitHub release — no WPF app, so it runs on Linux:
#   1. check, direct, live GitHub API (latest 0.14, no update for 0.15)
#   2. check via the environment egress proxy (auth REQUIRED — a proxy
#      without WebProxy.Credentials would 407)
#   3. check via a DEAD proxy (127.0.0.1:9) — must fall back direct
#   4. download the REAL 0.14 installer — bytes + SHA256 verified by
#      the service, then re-verified independently
#   5. download with a WRONG hash (small CRX file, same release) —
#      must throw and DELETE the file
#   6. user cancel mid-download — must still propagate as cancel
#   7. download via a DEAD proxy — the fallback must EXECUTE (log line),
#      then succeed direct or fail as a network error
# SANDBOX LIMIT (this Linux box): dotnet's DIRECT TCP is blocked
# entirely, even loopback ("Other TCP connections is turned off"), so
# tests that need direct egress SKIP here instead of failing. Direct
# paths are then proven by check-updater.ps1 (static rules) and must
# be proven live on Shoaib's PC, where direct GitHub works. Flipping
# the Muse "other_tcp" permission would unlock them here — that is a
# user setting, not something this script changes.
# NOT testable here at all (Windows-only, PC-unproven): the helper .bat
# actually launching Setup.exe, the app closing itself, the in-place
# upgrade and the restart. Those are covered by check-updater.ps1
# static rules (bat waits for the PID + the file to be free, /SILENT,
# relaunch, self-delete) and must be proven on Shoaib's PC. The
# 15-minute HttpClient timeout path is likewise proven by
# check-updater.ps1 Rule 11 (static), not by waiting 15 minutes.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot)
)
$ErrorActionPreference = 'Stop'

# dotnet: on PATH on CI/Windows; on this Linux box it lives in ~/.dotnet.
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
  $dotnetDir = Join-Path $HOME '.dotnet'
  if (Test-Path (Join-Path $dotnetDir 'dotnet')) { $env:PATH = "$dotnetDir$([IO.Path]::PathSeparator)$env:PATH" }
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet not found on PATH or in ~/.dotnet' }

# Egress proxy from the environment (HTTPS_PROXY, else HTTP_PROXY):
# http://user:pass@host:port — split into the clean arg + credentials,
# exactly the shape UpdateService takes (credentials NEVER in the URI).
$proxyArg = ''; $proxyUser = ''; $proxyPass = ''
$envProxy = $env:HTTPS_PROXY
if (-not $envProxy) { $envProxy = $env:HTTP_PROXY }
if ($envProxy) {
  $u = [Uri]$envProxy
  $proxyArg = 'http://' + $u.Host + ':' + $u.Port
  if ($u.UserInfo) {
    $ui = $u.UserInfo.Split(':')
    $proxyUser = [Uri]::UnescapeDataString($ui[0])
    if ($ui.Length -gt 1) { $proxyPass = [Uri]::UnescapeDataString($ui[1]) }
  }
  Write-Host "Egress proxy from environment: $proxyArg (user: $proxyUser)"
} else {
  Write-Host 'No egress proxy in environment — tests run direct.'
}

dotnet build (Join-Path $Root 'tests\UpdaterSmoke\UpdaterSmoke.csproj') -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'UpdaterSmoke build failed' }
$dll = Join-Path $Root 'tests\UpdaterSmoke\bin\Release\net8.0\UpdaterSmoke.dll'
if (-not (Test-Path $dll)) { throw "UpdaterSmoke dll not found: $dll" }
& dotnet $dll $proxyArg $proxyUser $proxyPass
if ($LASTEXITCODE -ne 0) { throw 'UpdaterSmoke tests FAILED (see output above)' }
Write-Host 'test-updater OK (live GitHub check + proxy auth, real installer download + hash, bad-hash delete, user cancel, dead-proxy fallback).'
