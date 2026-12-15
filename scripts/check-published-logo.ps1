# Published-DLL logo audit (v0.52, Item 5 — the H2 hole).
#
# ROOT CAUSE (Shoaib, 2026-12-03 03:13 EST): his Dashboard screenshot
# showed the NEW bold V1 Orbit O in-app (header + "Work Smarter, Not
# Harder!" banner) even though v0.51 reverted the in-app logo to the
# classic thin-ring. The repo .b64 is provably correct (blob SHA
# af8d5279… == local git hash) and the CI decode steps are correct —
# but the v0.51 gate only verified the .b64 FILE, never the bytes the
# build actually embeds. Two hypotheses remain: (H1) stale exe on his
# PC (updater never replaced v0.50 — also explains why the v0.51
# notice/2FA fixes "didn't work live"); (H2) the released exe embeds
# the bold image as logo-classic.ico. The v0.51 release installer
# payload is NOT directly verifiable from Linux (LZMA-compressed,
# innoextract unavailable), so this gate closes the hole from the
# build side instead: after `dotnet publish`, the published DLL must
# contain the classic .ico bytes verbatim and must NOT contain the
# bold .ico bytes verbatim.
#
# Why "classic .ico file bytes verbatim": the WPF Resource stream for
# logo-classic.ico is stored verbatim in the DLL, so a byte search
# proves the exact bytes the in-app Images resolve to.
#
# Why there is NO "no bold bytes" rule: app.ico IS also a managed
# Resource (csproj line 47 — BrowserLogoService maps the Built-in
# browser row to pack://application:,,,/Assets/app.ico), so the full
# bold .ico file bytes legitimately appear verbatim in the DLL too.
# The guard that matters is the positive one: the CLASSIC bytes are
# present as their own resource stream (a distinct offset from the
# bold stream). If logo-classic.ico were ever a copy of app.ico, the
# classic-bytes search would fail — that is the H2 catch.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. The published OutlookAccountManager.dll contains the classic
#     .ico file bytes verbatim (sha256 e9a767a9…, 35,473 bytes).
#  2. The classic bytes sit at a different offset than the bold
#     app.ico bytes — two distinct resource streams, not one file
#     masquerading as both.
#  3. (v0.55 Item 4) The classic 256px PNG bytes verbatim in the
#     DLL — that PNG is what the 4 in-app Images actually render
#     now (the .ico small frame stretched blurry, live 2026-12-15).
# Negative test: run with -Negative to verify the script FAILS when
# the expected bytes are absent (one byte of the classic pattern is
# flipped, so the verbatim match cannot be found).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [string]$PublishDir = '',
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

if ([string]::IsNullOrEmpty($PublishDir)) {
  $PublishDir = Join-Path $Root 'src/OutlookAccountManager/bin/Release/net8.0-windows/publish'
}
$dllPath = Join-Path $PublishDir 'OutlookAccountManager.dll'
if (-not (Test-Path $dllPath)) {
  $dllPath = Join-Path $Root 'src/OutlookAccountManager/bin/Release/net8.0-windows/OutlookAccountManager.dll'
}
if (-not (Test-Path $dllPath)) {
  $errors += "Published DLL not found at $PublishDir\OutlookAccountManager.dll (run after dotnet publish) (v0.52 Item 5)"
  Write-Host 'check-published-logo FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
$dllBytes = [System.IO.File]::ReadAllBytes($dllPath)
$latin1 = [System.Text.Encoding]::GetEncoding('iso-8859-1')
$dllText = $latin1.GetString($dllBytes)

function Find-Verbatim([byte[]]$pattern) {
  # Fast native string search on the Latin-1 view (byte-preserving),
  # then a byte-exact verification at the found offset.
  $headLen = [Math]::Min(64, $pattern.Length)
  $head = $latin1.GetString($pattern, 0, $headLen)
  $at = $dllText.IndexOf($head, [StringComparison]::Ordinal)
  if ($at -lt 0) { return -1 }
  for ($i = 0; $i -lt $pattern.Length; $i++) {
    if ($dllBytes[$at + $i] -ne $pattern[$i]) { return -1 }
  }
  return $at
}

$classicB64 = (Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Assets/logo-classic.ico.b64')).Trim()
$classicBytes = [Convert]::FromBase64String($classicB64)
$boldB64 = (Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Assets/app.ico.b64')).Trim()
$boldBytes = [Convert]::FromBase64String($boldB64)

if ($Negative) {
  # Flip one byte of the classic pattern — the verbatim match must fail.
  $classicBytes[100] = ($classicBytes[100] -bxor 0xFF)
}

# 1. Classic .ico bytes verbatim in the published DLL.
$classicAt = Find-Verbatim $classicBytes
if ($classicAt -lt 0) { $errors += "Published DLL does not contain the classic logo-classic.ico bytes verbatim (sha256 e9a767a9…) (v0.52 Item 5 — the in-app logo the user sees would not be the classic thin-ring)" }

# 2. Two distinct resource streams: classic at its own offset, not
# the bold stream's offset (app.ico is also a managed Resource —
# BrowserLogoService maps Built-in to it — so bold bytes ARE present,
# legitimately; the catch is classic masquerading as bold).
$boldAt = Find-Verbatim $boldBytes

# 3. (v0.55 Item 4) Classic PNG render-source bytes verbatim.
$pngB64 = (Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Assets/logo-classic.png.b64')).Trim()
$pngBytes = [Convert]::FromBase64String($pngB64)
$pngAt = Find-Verbatim $pngBytes
if ($pngAt -lt 0) { $errors += "Published DLL does not contain the classic logo-classic.png bytes verbatim (sha256 80ddea58…) (v0.55 Item 4 — the crisp in-app logo would not render)" }
if ($classicAt -ge 0 -and $boldAt -ge 0 -and $classicAt -eq $boldAt) { $errors += "Published DLL classic and bold .ico bytes share offset $classicAt (v0.52 Item 5 — logo-classic.ico would be the bold logo in the shipped build)" }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-published-logo NEGATIVE TEST FAILED: script passed with the classic bytes corrupted'; exit 1 }
  Write-Host "check-published-logo negative test OK (script correctly fails when the classic bytes are absent: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-published-logo FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-published-logo OK (published DLL contains the classic logo-classic.ico bytes verbatim at offset $classicAt, as a distinct resource stream from the bold app.ico at offset $boldAt; classic 256px PNG render source verbatim at offset $pngAt)."
