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
  if ($proc.HasExited) { throw "Smoke test ($Label): app exited during startup (ExitCode $($proc.ExitCode))" }
  Write-Host "Smoke test ($Label): running, version $ver, PID $($proc.Id)"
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
