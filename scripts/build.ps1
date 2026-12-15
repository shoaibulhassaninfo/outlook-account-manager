# Builds the app on Windows. Run from the repo root: powershell -ExecutionPolicy Bypass -File scripts\build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
# Gates run as child scripts: a gate that fails via `exit 1` does NOT
# stop this script on its own (PowerShell 7 lets the parent continue
# with exit 0 — proven 2026-11-28: check-polish FAILED yet build.ps1
# kept going), so every gate's $LASTEXITCODE is checked here and a
# failure throws. Without this, CI could go green with a broken gate.
function Invoke-Gate([string]$Name) {
  & (Join-Path $PSScriptRoot $Name)
  # NOTE: a gate that ends normally WITHOUT an explicit `exit` leaves
  # $LASTEXITCODE untouched (empty on the first gate, 0 after a gate
  # that exited 0) — only a non-empty non-zero value means failure.
  # A gate that throws propagates via $ErrorActionPreference='Stop'.
  if ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "Gate failed: $Name (exit $LASTEXITCODE)" }
}
foreach ($g in @(
  'check-version.ps1', 'check-xaml.ps1', 'check-bindings.ps1',
  'check-firefox.ps1', 'check-webview2.ps1', 'check-updater.ps1',
  'check-updater-reprompt.ps1', 'check-updater-threading.ps1',
  'check-create-proxy.ps1', 'check-single-instance.ps1',
  'check-nav-ink.ps1', 'check-env-folder.ps1', 'check-installer.ps1',
  'check-auto-add.ps1', 'check-skip-recovery.ps1', 'check-cdp.ps1',
  'check-cdp-attach-logging.ps1', 'check-icons-color.ps1',
  'check-fillmethod-mirror.ps1', 'check-ready-pill-header.ps1',
  'check-dob-fill.ps1', 'check-dob-autofill.ps1', 'check-ip-country.ps1', 'check-icons-path.ps1',
  'check-fonts-nunito.ps1', 'check-buttons-html-parity.ps1', 'check-dark-mode.ps1',
  'check-pills.ps1', 'check-paused-pill.ps1', 'check-export-password.ps1',
  'check-two-factor.ps1', 'check-bulk-retry.ps1',
  'check-external-tiling.ps1', 'check-builtin-blocking.ps1',
  'check-polish.ps1', 'check-extension-version.ps1',
  'check-proxy-silent.ps1', 'check-logs.ps1', 'check-tiles.ps1',
  'check-settings-radius.ps1', 'check-appearance.ps1',
  'check-default-recovery.ps1', 'check-license.ps1',
  'check-browser-setup.ps1', 'check-fonts.ps1',
  'check-mobile-tab.ps1', 'check-block-mitigation.ps1',
  'check-browser-autodetect.ps1', 'check-browser-realonly.ps1', 'check-vpn-tip.ps1',
  'check-sidebar-card.ps1', 'check-dob-box.ps1',
  'check-email-fill.ps1', 'check-search-scroll.ps1',
  'check-clear-logs.ps1', 'check-button-scroll.ps1',
  'check-spacing.ps1', 'check-clean-design.ps1',
  'check-browser-logos.ps1', 'check-dashboard-gap.ps1',
  'check-buttons-parity.ps1', 'check-login-persist.ps1',
  'check-post-creation.ps1', 'check-text-visible.ps1',
  'check-field-border.ps1', 'check-open-buttons-visible.ps1',
  'check-row-menu.ps1', 'check-rows.ps1', 'check-builtin-browser.ps1',
  'check-search-placeholder.ps1', 'check-logo.ps1',
  'check-notice-v051.ps1', 'check-two-factor-v051.ps1',
  'check-bulk-stall-v051.ps1', 'check-selection-color.ps1',
  'check-logo-classic.ps1', 'check-builtin-fallback-v051.ps1',
  'check-v052.ps1'
  'check-v053.ps1'
  'check-v054.ps1'
  'check-v055.ps1'
  'check-v056.ps1'
)) { Invoke-Gate $g }
dotnet publish src\OutlookAccountManager\OutlookAccountManager.csproj -c Release -p:EnableWindowsTargeting=true -o src\OutlookAccountManager\bin\Release\net8.0-windows\publish --self-contained false
# v0.52 (Item 5, H2 hole): the published DLL must embed the classic
# in-app logo bytes verbatim — the .b64 source alone is not proof.
# Runs here, right after publish, while the DLL is fresh — and BEFORE
# the exe check below, so the gate also runs on Linux (the exe check
# is a known Linux environment limit; the DLL is the proof here).
& (Join-Path $PSScriptRoot 'check-published-logo.ps1')
if ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "Gate failed: check-published-logo.ps1 (exit $LASTEXITCODE)" }
$exe = 'src\OutlookAccountManager\bin\Release\net8.0-windows\publish\OutlookAccountManager.exe'
if (-not (Test-Path $exe)) { throw "Build failed: exe not found at $exe" }
$info = (Get-Item $exe).VersionInfo
if ([string]::IsNullOrEmpty($info.FileVersion)) {
    # Linux cross-build: the apphost exe carries no readable version
    # info here — fall back to the published DLL (same ProductVersion).
    $dll = 'src\OutlookAccountManager\bin\Release\net8.0-windows\publish\OutlookAccountManager.dll'
    $info = (Get-Item $dll).VersionInfo
}
if ([string]::IsNullOrEmpty($info.FileVersion)) { throw "Build failed: exe has no version info" }
Write-Host "Build OK: $exe ($($info.FileVersion))"
Get-FileHash $exe -Algorithm SHA256 | Format-List

# Native messaging host (Edge/Chrome extension bridge) — plain .NET 8
# console app, framework-dependent (the .NET 8 desktop runtime is already
# bundled above), published for win-x64 so the installer can ship it.
dotnet publish src\NativeHost\OutlookAccountManager.NativeHost\OutlookAccountManager.NativeHost.csproj -c Release -r win-x64 --self-contained false -o src\NativeHost\OutlookAccountManager.NativeHost\bin\Release\net8.0\publish
$hostExe = 'src\NativeHost\OutlookAccountManager.NativeHost\bin\Release\net8.0\publish\OutlookAccountManager.NativeHost.exe'
if (-not (Test-Path $hostExe)) { throw "Native host build failed: exe not found at $hostExe" }
Write-Host "Native host OK: $hostExe"

# Browser extension (Edge/Chrome, MV3) — shipped by the installer as-is
# next to the exe ({app}\extension). The .iss reads it straight from the
# repo-root extension\ folder; fail here if it is missing or incomplete.
$extManifest = Join-Path $root 'extension\manifest.json'
if (-not (Test-Path $extManifest)) { throw "Extension missing: $extManifest not found" }
Write-Host "Extension OK: $extManifest"

# Firefox extension (v0.06) — .xpi from the extension folder with the
# Firefox manifest swapped in as manifest.json. Ships inside the
# installer ({app}\extension) for about:debugging / Developer Edition /
# AMO signing. The manifest itself is validated by check-firefox.ps1 above.
$ffStage = Join-Path ([System.IO.Path]::GetTempPath()) 'oam-firefox-xpi'
if (Test-Path $ffStage) { Remove-Item -Recurse -Force $ffStage }
New-Item -ItemType Directory -Path $ffStage | Out-Null
Copy-Item (Join-Path $root 'extension\*') $ffStage -Recurse -Force
Copy-Item (Join-Path $root 'extension\manifest.firefox.json') (Join-Path $ffStage 'manifest.json') -Force
Remove-Item (Join-Path $ffStage 'manifest.firefox.json') -Force
$ffVersion = (Get-Content (Join-Path $root 'VERSION') -Raw).Trim()
$outDir = Join-Path $root 'out'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$xpi = Join-Path $outDir "OutlookAccountManager-Firefox-$ffVersion.xpi"
if (Test-Path $xpi) { Remove-Item -Force $xpi }
Compress-Archive -Path (Join-Path $ffStage '*') -DestinationPath $xpi -Force
if (-not (Test-Path $xpi)) { throw "Firefox .xpi build failed: $xpi not produced" }
Write-Host "Firefox .xpi OK: $xpi"

# Chrome/Edge .crx (v0.07, Task 5) — for the ExtensionInstallForcelist
# policy auto-install. Skips gracefully when the private key is not
# available (CI has no key); the .crx is only built when the key is
# present. The release job must ALSO upload the .crx + update.xml
# (workflow edit by the repo owner via the web UI — see
# extension/README.md).
.\scripts\build-crx.ps1

# .NET 8.0 Desktop Runtime (x64) — bundled INSIDE the installer so the user
# never has to download it separately. Downloaded at build time from the
# official Microsoft builds host (never committed to the repo — 58 MB).
# Hash-verified; a failed download or a hash mismatch FAILS the build, so an
# installer without its runtime can never be produced silently.
$runtimeUrl = 'https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/8.0.34/windowsdesktop-runtime-8.0.34-win-x64.exe'
$runtimeHash = '37aa8a02acc1973ddd7e3de993a02007ccef26b48fa35b09d087fa8ab4602795'
$runtimeExe = Join-Path $root 'installer\windowsdesktop-runtime-8.0.34-win-x64.exe'
$needDownload = $true
if (Test-Path $runtimeExe) {
  $existing = (Get-FileHash $runtimeExe -Algorithm SHA256).Hash.ToLower()
  if ($existing -eq $runtimeHash) { $needDownload = $false; Write-Host "Runtime already present, hash OK: $runtimeExe" }
  else { Write-Host "Runtime present but hash mismatch - re-downloading." }
}
if ($needDownload) {
  Write-Host "Downloading .NET 8.0 Desktop Runtime (x64) from Microsoft..."
  Invoke-WebRequest -Uri $runtimeUrl -OutFile $runtimeExe -UseBasicParsing
  $actual = (Get-FileHash $runtimeExe -Algorithm SHA256).Hash.ToLower()
  if ($actual -ne $runtimeHash) { throw "Runtime download hash mismatch: expected $runtimeHash, got $actual" }
  $size = (Get-Item $runtimeExe).Length
  if ($size -lt 50000000) { throw "Runtime download looks incomplete: $size bytes" }
  Write-Host "Runtime downloaded: $runtimeExe ($size bytes, SHA256 OK)"
}
