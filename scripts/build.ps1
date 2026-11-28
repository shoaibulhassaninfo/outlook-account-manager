# Builds the app on Windows. Run from the repo root: powershell -ExecutionPolicy Bypass -File scripts\build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
.\scripts\check-version.ps1
.\scripts\check-xaml.ps1
.\scripts\check-bindings.ps1
.\scripts\check-firefox.ps1
.\scripts\check-webview2.ps1
.\scripts\check-updater.ps1
.\scripts\check-updater-reprompt.ps1
.\scripts\check-updater-threading.ps1
.\scripts\check-create-proxy.ps1
.\scripts\check-single-instance.ps1
.\scripts\check-nav-ink.ps1
.\scripts\check-env-folder.ps1
.\scripts\check-installer.ps1
.\scripts\check-auto-add.ps1
.\scripts\check-skip-recovery.ps1
.\scripts\check-cdp.ps1
.\scripts\check-icons-color.ps1
.\scripts\check-fillmethod-mirror.ps1
.\scripts\check-ready-pill-header.ps1
.\scripts\check-dob-fill.ps1
.\scripts\check-icons-path.ps1
.\scripts\check-pills.ps1
.\scripts\check-paused-pill.ps1
.\scripts\check-export-password.ps1
.\scripts\check-two-factor.ps1
.\scripts\check-bulk-retry.ps1
.\scripts\check-external-tiling.ps1
.\scripts\check-builtin-blocking.ps1
dotnet publish src\OutlookAccountManager\OutlookAccountManager.csproj -c Release -o src\OutlookAccountManager\bin\Release\net8.0-windows\publish --self-contained false
$exe = 'src\OutlookAccountManager\bin\Release\net8.0-windows\publish\OutlookAccountManager.exe'
if (-not (Test-Path $exe)) { throw "Build failed: exe not found at $exe" }
$info = (Get-Item $exe).VersionInfo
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
