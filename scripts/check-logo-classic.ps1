# Classic in-app logo audit (v0.51, Item 5 — the v0.50 live failure).
#
# ROOT CAUSE (Shoaib, 2026-12-03): he NEVER asked for the in-app logo
# to change — only the desktop icon + taskbar icon. v0.50 item 8
# replaced the in-app logo everywhere with the NEW bold V1 Orbit O.
# FIX (v0.51 item 5): the OLD logo (thin-ring Orbit O on a dark
# charcoal tile, recovered from the v0.49 Source zip) is a separate
# in-app asset (Assets/logo-classic.ico.b64, decoded by CI like
# app.ico); the 4 in-app <Image> controls point at it. Assets/app.ico
# / app.ico.b64 (the NEW bold V1 Orbit O) stay untouched — the exe
# icon = desktop shortcut + taskbar. Extension icons untouched.
# The old logo file: sha256 e9a767a94d5c8896205382ed287218f479398a4ed
# d27133f65a3e804c508e6f5, 35,473 bytes. The mockup's .app-logo data
# URI is the classic 256px PNG (byte-identical to the PNG inside the
# old .ico), and its comment records the revert.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. logo-classic.ico.b64 exists, decodes to a valid .ico, sha256 is
#     the recovered old logo; the decoded .ico is ignored by git
#     (local-only, like app.ico).
#  7 (v0.52 Item 5, H2 hole): the DECODED logo-classic.ico ON DISK —
#     the file the build actually embeds — must hash to the classic
#     bytes and NOT to the bold app.ico hash. The v0.51 gate only
#     verified the .b64 FILE; a stale/wrong .ico sitting on disk (e.g.
#     a CI runner reusing a workspace, or a local copy swapped by
#     hand) would have sailed through and embedded the bold logo.
#  2. MainWindow.xaml: all 4 in-app <Image> controls use
#     logo-classic.PNG (v0.55 Item 4 — WPF stretched the .ico small
#     frame to 34-44px and it rendered blurry black/bluish, live
#     2026-12-15) with BitmapScalingMode=HighQuality; NO in-app
#     <Image> uses app.ico or logo-classic.ico any more.
#  3. csproj: logo-classic.ico AND logo-classic.png are Resources;
#     ApplicationIcon and Win32Icon stay app.ico (exe icon = new).
#  8 (v0.55 Item 4): logo-classic.png.b64 decodes to the classic
#     256px PNG (sha256 80ddea58…, byte-identical to the PNG layer
#     inside logo-classic.ico); the decoded .png is git-ignored.
#  4. build.yml has a "Restore classic in-app logo" CI step.
#  5. .iss SetupIconFile stays app.ico (installer exe icon = new).
#  6. Mockup: .app-logo data URI decodes to the classic PNG inside
#     the old .ico (sha256 match) and NOT to the new logo's PNG.
#     CI SKIP (v0.51 CI fix, run #142): the mockup lives OUTSIDE the
#     repo (../your_files/), so CI can never see it — when the file is
#     absent, rule 6 is SKIPPED loudly (exit 0) and rules 1-5 stay
#     enforced. Same lesson as v0.48 (test-v048-open-buttons.js):
#     a gate invoked by build.ps1 must never FAIL on a file that
#     only exists on the dev machine.
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.51 pattern (in-app Images pointed back at app.ico).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

function Get-LargestPngSha256([byte[]]$icoBytes) {
  if ($icoBytes.Length -lt 6 -or $icoBytes[0] -ne 0 -or $icoBytes[1] -ne 0 -or $icoBytes[2] -ne 1 -or $icoBytes[3] -ne 0) { return $null }
  $count = [BitConverter]::ToUInt16($icoBytes, 4)
  $best = $null; $bestArea = -1
  for ($i = 0; $i -lt $count; $i++) {
    $off = 6 + ($i * 16)
    $w = $icoBytes[$off]; if ($w -eq 0) { $w = 256 }
    $h = $icoBytes[$off + 1]; if ($h -eq 0) { $h = 256 }
    $size = [BitConverter]::ToUInt32($icoBytes, $off + 8)
    $imgOff = [BitConverter]::ToUInt32($icoBytes, $off + 12)
    $area = $w * $h
    if ($area -gt $bestArea) { $bestArea = $area; $best = @($imgOff, $size) }
  }
  if ($null -eq $best) { return $null }
  $png = $icoBytes[$best[0]..($best[0] + $best[1] - 1)]
  if ($png[0] -ne 0x89 -or $png[1] -ne 0x50 -or $png[2] -ne 0x4E -or $png[3] -ne 0x47) { return $null }
  $sha = [System.Security.Cryptography.SHA256]::Create()
  return ([BitConverter]::ToString($sha.ComputeHash($png)) -replace '-', '').ToLower()
}

$xaml = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/MainWindow.xaml')
$csproj = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/OutlookAccountManager.csproj')
$buildYml = Get-Content -Raw (Join-Path $Root '.github/workflows/build.yml')
$iss = Get-Content -Raw (Join-Path $Root 'installer/OutlookAccountManager.iss')
$mockupPath = Join-Path $Root '..' 'your_files' 'dashboard-clean-redesign' 'dashboard-clean-redesign.html'
$mockupMissing = -not (Test-Path $mockupPath)
$mockup = if ($mockupMissing) { '' } else { Get-Content -Raw $mockupPath }
if ($mockupMissing) { Write-Host 'check-logo-classic SKIP: mockup not found at ../your_files/dashboard-clean-redesign/dashboard-clean-redesign.html — it lives outside the repo so CI cannot see it; mockup rules skipped, repo rules still enforced (v0.51 Item 5).' }
$gitignore = Get-Content -Raw (Join-Path $Root '.gitignore')

if ($Negative) {
  $xaml = $xaml.Replace('logo-classic.png', 'app.ico')
}

# 1. logo-classic.ico.b64 is the recovered old logo.
$b64Path = Join-Path $Root 'src/OutlookAccountManager/Assets/logo-classic.ico.b64'
if (-not (Test-Path $b64Path)) { $errors += 'Assets/logo-classic.ico.b64 missing (v0.51 Item 5 — the old logo must be a text asset so push-files can carry it)' }
else {
  $icoBytes = [Convert]::FromBase64String((Get-Content -Raw $b64Path).Trim())
  $sha = [System.Security.Cryptography.SHA256]::Create()
  $hash = ([BitConverter]::ToString($sha.ComputeHash($icoBytes)) -replace '-', '').ToLower()
  if ($hash -ne 'e9a767a94d5c8896205382ed287218f479398a4edd27133f65a3e804c508e6f5') { $errors += "logo-classic.ico.b64 sha256 $hash is not the recovered old logo e9a767a9… (v0.51 Item 5)" }
  if ($icoBytes.Length -ne 35473) { $errors += "logo-classic.ico.b64 is $($icoBytes.Length) bytes, expected 35473 (v0.51 Item 5)" }
  $script:classicPngSha = Get-LargestPngSha256 $icoBytes
  if ($null -eq $script:classicPngSha) { $errors += 'logo-classic.ico.b64 does not decode to a valid .ico with a PNG entry (v0.51 Item 5)' }
}
if (-not $gitignore.Contains('logo-classic.ico')) { $errors += '.gitignore does not ignore the decoded logo-classic.ico (v0.51 Item 5 — binaries never go through push-files)' }

# 7 (v0.52 Item 5). The decoded .ico ON DISK is what the build
# embeds — verify its bytes, not just the .b64 source.
$icoPath = Join-Path $Root 'src/OutlookAccountManager/Assets/logo-classic.ico'
if (Test-Path $icoPath) {
  $diskBytes = [System.IO.File]::ReadAllBytes($icoPath)
  $shaDisk = [System.Security.Cryptography.SHA256]::Create()
  $diskHash = ([BitConverter]::ToString($shaDisk.ComputeHash($diskBytes)) -replace '-', '').ToLower()
  if ($diskHash -eq 'f7e9a18bf0b82a6efaa2bdd1f7a90179dab2fbe503122a159317f2a1152ac289') { $errors += 'Decoded logo-classic.ico on disk IS the bold app.ico (sha256 f7e9a18b…) (v0.52 Item 5 — the in-app logo would render bold)' }
  elseif ($diskHash -ne 'e9a767a94d5c8896205382ed287218f479398a4edd27133f65a3e804c508e6f5') { $errors += "Decoded logo-classic.ico on disk sha256 $diskHash is not the classic logo e9a767a9… (v0.52 Item 5 — the build embeds the on-disk .ico, not the .b64)" }
  if ($diskBytes.Length -ne 35473) { $errors += "Decoded logo-classic.ico on disk is $($diskBytes.Length) bytes, expected 35473 (v0.52 Item 5)" }
} else {
  Write-Host 'check-logo-classic: logo-classic.ico not present on disk — CI decodes it from the .b64 (rule 1 above); the on-disk rule runs when the file exists.'
}

# 2. The 4 in-app <Image> controls render the classic 256px PNG
#    (v0.55 Item 4 — the .ico small frame stretched blurry), with
#    HighQuality scaling; never app.ico, never logo-classic.ico.
$classicRefs = ([regex]::Matches($xaml, 'Source="pack://application:,,,/Assets/logo-classic\.png" RenderOptions\.BitmapScalingMode="HighQuality"')).Count
if ($classicRefs -ne 4) { $errors += "MainWindow.xaml: $classicRefs in-app <Image> controls use logo-classic.png + HighQuality, expected 4 (v0.55 Item 4 — blurry .ico stretch)" }
$appIconRefs = ([regex]::Matches($xaml, 'Source="pack://application:,,,/Assets/app\.ico"')).Count
if ($appIconRefs -ne 0) { $errors += "MainWindow.xaml: $appIconRefs in-app <Image> control(s) still use app.ico — the in-app logo must be the OLD one (v0.51 Item 5)" }
$icoRefs = ([regex]::Matches($xaml, 'Source="pack://application:,,,/Assets/logo-classic\.ico"')).Count
if ($icoRefs -ne 0) { $errors += "MainWindow.xaml: $icoRefs in-app <Image> control(s) still use logo-classic.ico — WPF stretches its small frame blurry; render the PNG (v0.55 Item 4)" }

# 3. csproj: classic .ico (identity) + .png (render) are Resources;
#    exe icon stays app.ico.
if (-not $csproj.Contains('<Resource Include="Assets\logo-classic.ico" />')) { $errors += 'csproj: logo-classic.ico is not a Resource (v0.51 Item 5 — the in-app logo would not load)' }
if (-not $csproj.Contains('<Resource Include="Assets\logo-classic.png" />')) { $errors += 'csproj: logo-classic.png is not a Resource (v0.55 Item 4 — the crisp in-app logo would not load)' }
if (-not $csproj.Contains('<ApplicationIcon>Assets\app.ico</ApplicationIcon>')) { $errors += 'csproj: ApplicationIcon is not app.ico (v0.51 Item 5 — the exe/desktop icon must stay the NEW bold logo)' }
if (-not $csproj.Contains('<Win32Icon>Assets\app.ico</Win32Icon>')) { $errors += 'csproj: Win32Icon is not app.ico (v0.51 Item 5)' }

# 4. CI decodes the classic logo like app.ico.
if (-not $buildYml.Contains('Restore classic in-app logo')) { $errors += 'build.yml: no "Restore classic in-app logo" step (v0.51 Item 5 — CI would build without the in-app logo)' }

# 5. Installer exe icon stays the new logo.
if (-not $iss.Contains('SetupIconFile=..\src\OutlookAccountManager\Assets\app.ico')) { $errors += '.iss: SetupIconFile is not app.ico (v0.51 Item 5 — the installer exe icon must stay the NEW bold logo)' }

# 8 (v0.55 Item 4). The PNG render source is the classic 256px PNG.
$pngB64Path = Join-Path $Root 'src/OutlookAccountManager/Assets/logo-classic.png.b64'
if (-not (Test-Path $pngB64Path)) { $errors += 'Assets/logo-classic.png.b64 missing (v0.55 Item 4 — the crisp logo must be a text asset so push-files can carry it)' }
else {
  $pngBytes = [Convert]::FromBase64String((Get-Content -Raw $pngB64Path).Trim())
  $shaPng = [System.Security.Cryptography.SHA256]::Create()
  $pngHash = ([BitConverter]::ToString($shaPng.ComputeHash($pngBytes)) -replace '-', '').ToLower()
  if ($pngHash -ne '80ddea5835a6e0cf5531ef5c2f5b218fa0dfd6fc28ab609aaaadfb118bf4ff77') { $errors += "logo-classic.png.b64 sha256 $pngHash is not the classic 256px PNG 80ddea58… (v0.55 Item 4)" }
  if ($null -ne $script:classicPngSha -and $pngHash -ne $script:classicPngSha) { $errors += 'logo-classic.png.b64 is not byte-identical to the PNG layer inside logo-classic.ico (v0.55 Item 4)' }
  if ($pngBytes.Length -ne 17581) { $errors += "logo-classic.png.b64 is $($pngBytes.Length) bytes, expected 17581 (v0.55 Item 4)" }
}
if (-not $gitignore.Contains('logo-classic.png')) { $errors += '.gitignore does not ignore the decoded logo-classic.png (v0.55 Item 4 — binaries never go through push-files)' }
if (-not $buildYml.Contains('Restore classic in-app logo PNG')) { $errors += 'build.yml: no "Restore classic in-app logo PNG" step (v0.55 Item 4 — CI would build without the crisp in-app logo)' }

# 6. Mockup: .app-logo is the classic PNG, not the new one (skipped on CI — see header).
if (-not $mockupMissing) {
  $m = [regex]::Match($mockup, '\.app-logo\{\s*flex:none; background-image:url\("data:image/png;base64,([^"]+)"\)')
  if (-not $m.Success) { $errors += 'Mockup: .app-logo data URI not found (v0.51 Item 5)' }
  else {
    $mockPng = [Convert]::FromBase64String($m.Groups[1].Value)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $mockSha = ([BitConverter]::ToString($sha.ComputeHash($mockPng)) -replace '-', '').ToLower()
    if ($null -ne $script:classicPngSha -and $mockSha -ne $script:classicPngSha) { $errors += 'Mockup: .app-logo PNG is not the classic PNG inside the old .ico (v0.51 Item 5 — mockup must stay equal to the live tool)' }
    $newIco = [Convert]::FromBase64String((Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Assets/app.ico.b64')).Trim())
    $newPngSha = Get-LargestPngSha256 $newIco
    if ($null -ne $newPngSha -and $mockSha -eq $newPngSha) { $errors += 'Mockup: .app-logo is still the NEW bold logo (v0.51 Item 5 — the in-app logo must be the OLD one)' }
  }
  if (-not $mockup.Contains('v0.51 item 5')) { $errors += 'Mockup: .app-logo comment does not record the v0.51 revert (v0.51 Item 5)' }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-logo-classic NEGATIVE TEST FAILED: script passed on the pre-v0.51 pattern'; exit 1 }
  Write-Host "check-logo-classic negative test OK (script correctly fails on the pre-v0.51 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-logo-classic FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
if ($mockupMissing) { Write-Host 'check-logo-classic OK (logo-classic.ico.b64 is the recovered old logo sha256 e9a767a9…, 4 in-app Images render its 256px PNG crisp, exe/installer icons stay the NEW bold app.ico, CI restores both; mockup rules SKIPPED — mockup absent on this machine).' }
else { Write-Host 'check-logo-classic OK (logo-classic.ico.b64 is the recovered old logo sha256 e9a767a9…, 4 in-app Images render its 256px PNG crisp, exe/installer icons stay the NEW bold app.ico, CI restores both, mockup .app-logo is the classic PNG).' }
