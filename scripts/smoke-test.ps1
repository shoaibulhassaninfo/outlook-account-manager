# Smoke test, run on the Windows CI runner. Gates the release.
# Starts the built exe, checks it runs and reports the expected version,
# then silent-installs the installer and starts the installed exe the same way.
# Uses Start-Process -Wait with ExitCode (never a shell operator that can
# return a blank exit code) and retries once for slow runners.
# NOTE: the param block must be the first statement in the script (PowerShell
# rule) — do not put assignments above it, or the parser rejects the block.
param(
  [string]$BuiltExe = 'src\OutlookAccountManager\bin\Release\net8.0-windows\publish\OutlookAccountManager.exe',
  [string]$Installer = 'out\OutlookAccountManager-Setup-1.1.0.exe',
  [string]$ExpectedVersion = '1.1.0'
)
$ErrorActionPreference = 'Stop'

function Test-AppStart([string]$ExePath, [string]$Label) {
  if (-not (Test-Path $ExePath)) { throw "Smoke test ($Label): exe not found: $ExePath" }
  $ver = (Get-Item $ExePath).VersionInfo.FileVersion
  if ($ver -notlike "$ExpectedVersion*") { throw "Smoke test ($Label): version $ver does not match expected $ExpectedVersion" }
  # Fresh-crash detection: the app writes %LocalAppData%\OutlookAccountManager\
  # crash.log on any unhandled exception. Remove any stale one first, so a
  # crash in THIS run is unmistakable.
  $crashLog = Join-Path $env:LOCALAPPDATA 'OutlookAccountManager\crash.log'
  if (Test-Path $crashLog) { Remove-Item $crashLog -Force }
  $proc = $null
  $tries = 0
  while ($tries -lt 2) {
    $tries++
    $proc = Start-Process -FilePath $ExePath -PassThru
    Start-Sleep -Seconds 15
    $proc.Refresh()
    if (-not $proc.HasExited) { break }
    if ($tries -lt 2) { Start-Sleep -Seconds 10 }
  }
  if ($proc.HasExited) {
    $detail = "Smoke test ($Label): app exited during startup (ExitCode $($proc.ExitCode))"
    if (Test-Path $crashLog) { $detail += "`n--- crash.log ---`n" + (Get-Content $crashLog -Raw) }
    throw $detail
  }
  # HasExited alone is BLIND: a crash dialog keeps the process alive, so a
  # crashed app used to pass this test. Two extra proofs are required:
  # (1) the main window must actually be open (non-empty title), and
  # (2) no crash.log may have appeared during startup.
  $proc.Refresh()
  if ([string]::IsNullOrWhiteSpace($proc.MainWindowTitle)) {
    $detail = "Smoke test ($Label): process is running but the main window did not open (MainWindowTitle is empty) - the app likely crashed behind a dialog."
    if (Test-Path $crashLog) { $detail += "`n--- crash.log ---`n" + (Get-Content $crashLog -Raw) }
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    throw $detail
  }
  if (Test-Path $crashLog) {
    $detail = "Smoke test ($Label): crash.log was written during startup - the app crashed (window title: '$($proc.MainWindowTitle)').`n--- crash.log ---`n" + (Get-Content $crashLog -Raw)
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    throw $detail
  }
  Write-Host "Smoke test ($Label): running, version $ver, PID $($proc.Id), window: '$($proc.MainWindowTitle)'"
  Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
  Start-Sleep -Seconds 3
}

Test-AppStart $BuiltExe 'built exe'

if (-not (Test-Path $Installer)) { throw "Smoke test: installer not found: $Installer" }
$install = Start-Process -FilePath $Installer -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -Wait -PassThru
if ($install.ExitCode -ne 0) { throw "Smoke test: silent install failed with ExitCode $($install.ExitCode)" }
$installed = Join-Path ${env:ProgramFiles} 'Outlook Account Manager\OutlookAccountManager.exe'
if (-not (Test-Path $installed)) { $installed = Join-Path ${env:ProgramFiles(x86)} 'Outlook Account Manager\OutlookAccountManager.exe' }
Test-AppStart $installed 'installed exe'
Write-Host 'Smoke test PASSED: built exe + silent install + installed exe all started and reported the expected version.'
