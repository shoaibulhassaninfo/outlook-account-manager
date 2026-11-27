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
  # Version scheme is Major.Minor (0.01, 0.02, ...) but the Windows file
  # version is 4-part (0.01 -> 0.1.0.0), so compare as [Version] parts
  # instead of a string prefix.
  $expected = [System.Version]$ExpectedVersion
  $actual = [System.Version]$ver
  if ($actual.Major -ne $expected.Major -or $actual.Minor -ne $expected.Minor -or ($expected.Build -ge 0 -and $actual.Build -ne $expected.Build)) { throw "Smoke test ($Label): version $ver does not match expected $ExpectedVersion" }
  # Fresh-crash detection: the app writes %LocalAppData%\OutlookAccountManager\
  # crash.log on any unhandled exception. Remove any stale one first, so a
  # crash in THIS run is unmistakable. Same for startup.log (slow-step
  # timings) — a stale one would blame the wrong run.
  $crashLog = Join-Path $env:LOCALAPPDATA 'OutlookAccountManager\crash.log'
  if (Test-Path $crashLog) { Remove-Item $crashLog -Force }
  $startupLog = Join-Path $env:LOCALAPPDATA 'OutlookAccountManager\startup.log'
  if (Test-Path $startupLog) { Remove-Item $startupLog -Force }
  # Slow start is real on a cold runner (first-run JIT, PerformanceCounter
  # init, browser/emulator scans): one 15s wait cannot tell a slow start
  # from a stuck app. Poll the main-window title for up to 60s, every 5s;
  # the moment the title appears, the window is open. Retry once only if
  # the process EXITED during startup (as before).
  $proc = $null
  $openedSeconds = $null
  $tries = 0
  while ($tries -lt 2) {
    $tries++
    $proc = Start-Process -FilePath $ExePath -PassThru
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalSeconds -lt 60) {
      Start-Sleep -Seconds 5
      $proc.Refresh()
      if ($proc.HasExited) { break }
      if (-not [string]::IsNullOrWhiteSpace($proc.MainWindowTitle)) { $openedSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 1); break }
    }
    $sw.Stop()
    if ($proc.HasExited) {
      if ($tries -lt 2) { Start-Sleep -Seconds 10; continue }
      break
    }
    if ($openedSeconds -ne $null) { break }
    # Running after 60s but no window: do not retry blindly — fail with
    # diagnostics (a retry would only repeat the same 60s wait).
    break
  }
  if ($proc.HasExited) {
    $detail = "Smoke test ($Label): app exited during startup (ExitCode $($proc.ExitCode))"
    if (Test-Path $crashLog) { $detail += "`n--- crash.log ---`n" + (Get-Content $crashLog -Raw) }
    if (Test-Path $startupLog) { $detail += "`n--- startup.log ---`n" + (Get-Content $startupLog -Raw) }
    throw $detail
  }
  # HasExited alone is BLIND: a crash dialog keeps the process alive, so a
  # crashed app used to pass this test. Two extra proofs are required:
  # (1) the main window must actually be open (non-empty title), and
  # (2) no crash.log may have appeared during startup.
  $proc.Refresh()
  if ([string]::IsNullOrWhiteSpace($proc.MainWindowTitle)) {
    $detail = "Smoke test ($Label): process is running but the main window did not open after 60s (MainWindowTitle is empty) - the app is stuck in startup or crashed behind a dialog."
    try {
      $pinfo = Get-Process -Id $proc.Id -ErrorAction Stop
      $detail += "`nDiagnostics: start time $($pinfo.StartTime), CPU time $($pinfo.TotalProcessorTime), MainWindowHandle $($proc.MainWindowHandle)"
    } catch { }
    if (Test-Path $crashLog) { $detail += "`n--- crash.log ---`n" + (Get-Content $crashLog -Raw) }
    if (Test-Path $startupLog) { $detail += "`n--- startup.log ---`n" + (Get-Content $startupLog -Raw) }
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    throw $detail
  }
  if (Test-Path $crashLog) {
    $detail = "Smoke test ($Label): crash.log was written during startup - the app crashed (window title: '$($proc.MainWindowTitle)').`n--- crash.log ---`n" + (Get-Content $crashLog -Raw)
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    throw $detail
  }
  Write-Host "Smoke test ($Label): running, version $ver, PID $($proc.Id), window: '$($proc.MainWindowTitle)', opened after ${openedSeconds}s"
  Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
  Start-Sleep -Seconds 3
}

Test-AppStart $BuiltExe 'built exe'

if (-not (Test-Path $Installer)) { throw "Smoke test: installer not found: $Installer" }
# Registry check, printed for the CI log: does this machine already have a
# .NET 8.x desktop runtime registered? The installer skips its bundled
# runtime when one is found, so this tells us which path it should take.
$rtKey = 'HKLM:\SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App'
if (Test-Path $rtKey) {
  $rtVers = @(Get-ChildItem $rtKey | Select-Object -ExpandProperty PSChildName)
  Write-Host "Desktop runtime registry: $($rtVers -join ', ')"
} else {
  Write-Host "Desktop runtime registry: key NOT FOUND - no .NET desktop runtime registered under HKLM"
}
# Shared-folder check, printed for the CI log: the runtime files can exist
# (the built exe runs on them) with NO registry entry, so the registry
# alone cannot decide "missing". Same check the installer now uses.
$rtFolder = Join-Path ${env:ProgramFiles} 'dotnet\shared\Microsoft.WindowsDesktop.App'
$rtFolders = @()
if (Test-Path $rtFolder) { $rtFolders = @(Get-ChildItem $rtFolder -Directory -Filter '8.*' | Select-Object -ExpandProperty Name) }
Write-Host "Desktop runtime folder: $rtFolder -> $(if ($rtFolders) { $rtFolders -join ', ' } else { 'no 8.* folder found' })"
# /LOG: Inno Setup writes its own log (including why PrepareToInstall
# aborted, if it did). On failure the tail is printed into the CI log,
# so the exact cause is visible without opening the runner.
$installLog = Join-Path $env:TEMP 'oam-install.log'
if (Test-Path $installLog) { Remove-Item $installLog -Force }
$install = Start-Process -FilePath $Installer -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/LOG=$installLog" -Wait -PassThru
if ($install.ExitCode -ne 0) {
  $detail = "Smoke test: silent install failed with ExitCode $($install.ExitCode)"
  if (Test-Path $installLog) { $detail += "`n--- installer log (last 80 lines) ---`n" + ((Get-Content $installLog -Tail 80) -join "`n") }
  else { $detail += "`n(installer log not found at $installLog)" }
  throw $detail
}
Write-Host "Silent install OK. Installer log: $installLog"
$installed = Join-Path ${env:ProgramFiles} 'Outlook Account Manager\OutlookAccountManager.exe'
if (-not (Test-Path $installed)) { $installed = Join-Path ${env:ProgramFiles(x86)} 'Outlook Account Manager\OutlookAccountManager.exe' }
Test-AppStart $installed 'installed exe'
Write-Host 'Smoke test PASSED: built exe + silent install + installed exe all started and reported the expected version.'
