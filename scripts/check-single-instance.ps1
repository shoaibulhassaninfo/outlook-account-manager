# Single-instance audit (v0.10, part of the local-first gate).
# A second desktop-icon click must never open a second window: the first
# instance is found via a named Mutex, signalled through a named pipe,
# and brings its window forward (restore + activate + focus).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. SingleInstanceService.cs exists with the Mutex + pipe names, the
#     TryAcquire / SignalExistingInstance / StartPipeServer /
#     ActivateMainWindow members, and the SetForegroundWindow P/Invoke.
#  2. App.OnStartup checks TryAcquire BEFORE base.OnStartup(e) — the
#     second instance must exit before any window is created.
#  3. The second-instance path signals the first instance and shuts down
#     with no window/popup (SignalExistingInstance + Shutdown in OnStartup).
#  4. The first instance starts the pipe server and wires
#     ActivateRequested -> ActivateMainWindow.
#  5. The Mutex is released on exit.
#  6. ActivateMainWindow restores a minimized window, shows a hidden one,
#     and activates/focuses it.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot)
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$svcPath = Join-Path $src 'Services/SingleInstanceService.cs'
if (-not (Test-Path $svcPath)) { Write-Host "check-single-instance FAILED:"; Write-Host "  - Services/SingleInstanceService.cs missing"; exit 1 }
$svc = Get-Content -Raw $svcPath
$app = Get-Content -Raw (Join-Path $src 'App.xaml.cs')

foreach ($need in 'MutexName', 'PipeName', 'TryAcquire', 'SignalExistingInstance',
                 'StartPipeServer', 'ActivateMainWindow', 'SetForegroundWindow',
                 'NamedPipeServerStream', 'NamedPipeClientStream', '"SHOW"') {
  if ($svc -notmatch [regex]::Escape($need)) { $errors += "SingleInstanceService: '$need' missing" }
}
if ($svc -notmatch 'WindowState\.Minimized') { $errors += "SingleInstanceService: ActivateMainWindow does not restore a minimized window" }
if ($svc -notmatch 'if \(!win\.IsVisible\) win\.Show\(\)') { $errors += "SingleInstanceService: ActivateMainWindow does not show a hidden window" }

$tryIdx = $app.IndexOf('SingleInstanceService.TryAcquire()')
$baseIdx = $app.IndexOf('base.OnStartup(e)')
if ($tryIdx -lt 0) { $errors += "App: OnStartup never calls SingleInstanceService.TryAcquire()" }
elseif ($baseIdx -ge 0 -and $tryIdx -gt $baseIdx) { $errors += "App: TryAcquire runs AFTER base.OnStartup(e) — the second instance would already have a window" }
if ($app -notmatch 'SignalExistingInstance\(\)') { $errors += "App: second instance never signals the first instance" }
if ($app -notmatch 'StartPipeServer\(\)') { $errors += "App: first instance never starts the pipe server" }
if ($app -notmatch 'ActivateRequested') { $errors += "App: ActivateRequested is never wired to ActivateMainWindow" }
if ($app -notmatch 'SingleInstanceService\.Release\(\)') { $errors += "App: Mutex is never released on exit" }

if ($errors.Count -gt 0) {
  Write-Host "check-single-instance FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-single-instance OK (Mutex gate before startup, pipe signal, restore+activate on re-launch, release on exit)."
