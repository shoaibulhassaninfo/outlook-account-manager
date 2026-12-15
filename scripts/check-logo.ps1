# New app logo gate (v0.50 item 8 — Shoaib, 2026-12-02 12:12 EST, FINAL
# pick "Haan, ye final hai": V1 Orbit O bold — dark charcoal
# rounded-square tile, glossy 3D amber O ring bigger + thicker, 3 larger
# orbiting dots).
#
# v0.51 item 5 SUPERSEDES the in-app part of Rule 4: Shoaib never asked
# for the IN-APP logo to change — only the desktop icon + taskbar icon.
# The in-app logo is the OLD thin-ring Orbit O again
# (Assets/logo-classic.ico — see check-logo-classic.ps1). The NEW bold
# V1 Orbit O stays ONLY as the exe icon (app.ico: ApplicationIcon /
# Win32Icon / installer icon) and the extension icons.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. app.ico.b64 is the NEW asset (125,140 chars); it decodes to 93,854
#     bytes whose SHA256 is the delivered new app.ico (not the old Orbit O);
#     the decoded ICO has all 7 sizes (16/24/32/48/64/128/256).
#  2. The working-tree app.ico (gitignored, local build input) is
#     byte-identical to the decoded .b64.
#  3. csproj still wires Assets\app.ico as ApplicationIcon + Win32Icon +
#     Resource; the CI decode step (build.yml "Restore app icon") is intact.
#  4. Header (34) + dashboard banner (44) + About (42) show the CLASSIC
#     logo as <Image Source="pack://application:,,,/Assets/logo-classic.ico"
#     .../> in the same slots; the Mobile phone frame (40) is unchanged;
#     no drawn "O" logo TextBlock (FontSize 19/16) and no .bo Border
#     (44x44 / 42x42, CornerRadius 11) remain; About references
#     logo-classic.png exactly once (v0.55 Item 4 crisp PNG).
#  5. Extension icons icon16/32/48/128.png are RGBA PNGs of the right size
#     whose SHA256 is the regenerated-from-512 set (not the old logo).
#  6. The measured JS test (scripts/test-v050-new-logo.js) exits 0.
#
# Negative test: run with -Negative to verify the script FAILS on the old
# pattern (truncated .b64 + About logo Image stripped — the v0.49 tree).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$NEW_ICO_SHA256 = 'f7e9a18bf0b82a6efaa2bdd1f7a90179dab2fbe503122a159317f2a1152ac289'
$OLD_ICO_SHA256 = 'e9a767a94d5c8896205382ed287218f479398a4edd27133f65a3e804c508e6f5'
$NEW_ICON_SHA256 = @{
  16 = 'e297d0f6fd040fbd241161a4dd831e95b3fe2ad6a078ace97460c9fc209d2805'
  32 = 'd853c3eea0336cafa3da9941827e83015a1d24c5693b753a3cad4aefa5672a3a'
  48 = '3c42999a9c6fb57999362da8fd7e8962370623c1f7fe19182d1669503f209b66'
  128 = 'b8e424c872799aa58af46a81a76593c0cb1c136694ba7462e7fffefc500622d7'
}
$OLD_ICON_SHA256 = @{
  16 = '39c23389348909a75386f2fe82bb4a069a41a2da0e1501345703408040eb8222'
  32 = 'dd186ae8bb6ea6bce47119697d1d1fcf28605e2c339ef4292928deb62de5fd2f'
  48 = '9fb5fe1704e6a9019a5ae300d8790f14b9a1e5d2e7fad586f176d7e8ccaa8518'
  128 = 'a4775e3416be00b9c35cc5b99cfd47dce48405c1139f16dca99a34fe5c543ac1'
}
$NEW_ICON_BYTES = @{ 16 = 774; 32 = 2156; 48 = 4010; 128 = 19195 }

function Get-Sha256Hex([byte[]]$bytes) {
  $h = [System.Security.Cryptography.SHA256]::Create()
  return ([BitConverter]::ToString($h.ComputeHash($bytes))).Replace('-', '').ToLower()
}

$b64Path = Join-Path $src 'Assets/app.ico.b64'
$icoPath = Join-Path $src 'Assets/app.ico'
$b64 = (Get-Content -Raw $b64Path) -replace '\s', ''
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$csproj = Get-Content -Raw (Join-Path $src 'OutlookAccountManager.csproj')
$workflow = Get-Content -Raw (Join-Path $Root '.github/workflows/build.yml')

if ($Negative) {
  # v0.49 tree: a truncated .b64 (wrong bytes) + no About logo Image.
  $b64 = $b64.Substring(0, 100)
  $mw = $mw.Replace('<Image Source="pack://application:,,,/Assets/logo-classic.png" RenderOptions.BitmapScalingMode="HighQuality" Width="42" Height="42" Stretch="Uniform" VerticalAlignment="Center"/>', '')
}

# 1. The .b64 is the new asset and decodes to the new 7-size .ico.
if ($b64.Length -ne 125140) { $errors += "Rule 1: app.ico.b64 is $($b64.Length) chars, expected 125140 (the delivered new app.ico.b64)" }
$decoded = $null
try { $decoded = [Convert]::FromBase64String($b64) } catch { $errors += 'Rule 1: app.ico.b64 does not decode as base64' }
if ($null -ne $decoded) {
  if ($decoded.Length -ne 93854) { $errors += "Rule 1: decoded .ico is $($decoded.Length) bytes, expected 93854 (the delivered new app.ico)" }
  $hash = Get-Sha256Hex $decoded
  if ($hash -ne $NEW_ICO_SHA256) {
    if ($hash -eq $OLD_ICO_SHA256) { $errors += 'Rule 1: decoded .ico is STILL THE OLD Orbit O icon — app.ico.b64 was not replaced' }
    else { $errors += "Rule 1: decoded .ico SHA256 $hash is not the delivered new app.ico ($NEW_ICO_SHA256)" }
  }
  if ($decoded.Length -ge 6 -and ($decoded[0] -ne 0 -or $decoded[1] -ne 0 -or $decoded[2] -ne 1 -or $decoded[3] -ne 0)) {
    $errors += 'Rule 1: decoded bytes are not an ICO file (bad magic 00 00 01 00)'
  }
  elseif ($decoded.Length -lt 118) {
    $errors += 'Rule 1: decoded .ico is too short to hold 7 icon-directory entries (truncated file)'
  }
  else {
    $count = [BitConverter]::ToUInt16($decoded, 4)
    $sizes = @()
    for ($i = 0; $i -lt $count; $i++) {
      $w = $decoded[6 + $i * 16]; if ($w -eq 0) { $w = 256 }
      $h = $decoded[7 + $i * 16]; if ($h -eq 0) { $h = 256 }
      $sizes += "$w`x$h"
    }
    $want = '16x16,24x24,32x32,48x48,64x64,128x128,256x256'
    if (($sizes -join ',') -ne $want) { $errors += "Rule 1: decoded .ico has $($sizes -join ',') — expected all 7 sizes $want" }
  }
}

# 2. Working-tree app.ico matches the decoded .b64 (local build input).
if (-not (Test-Path $icoPath)) { $errors += 'Rule 2: working-tree Assets/app.ico is missing (CI decodes it from .b64 when absent; the local build needs it)' }
elseif ($null -ne $decoded) {
  $local = [IO.File]::ReadAllBytes($icoPath)
  if ($local.Length -ne $decoded.Length -or (Get-Sha256Hex $local) -ne (Get-Sha256Hex $decoded)) {
    $errors += 'Rule 2: working-tree app.ico differs from the decoded .b64 — the local build would embed the old icon'
  }
}

# 3. Icon wiring unchanged.
if ($csproj -notmatch [regex]::Escape('<ApplicationIcon>Assets\app.ico</ApplicationIcon>')) { $errors += 'Rule 3: csproj ApplicationIcon is not Assets\app.ico' }
if ($csproj -notmatch [regex]::Escape('<Win32Icon>Assets\app.ico</Win32Icon>')) { $errors += 'Rule 3: csproj Win32Icon is not Assets\app.ico' }
if ($csproj -notmatch [regex]::Escape('<Resource Include="Assets\app.ico" />')) { $errors += 'Rule 3: csproj no longer includes Assets\app.ico as a Resource' }
if ($workflow -notmatch 'app.ico.b64' -or $workflow -notmatch 'FromBase64String') { $errors += 'Rule 3: CI decode step ("Restore app icon", app.ico.b64 -> FromBase64String) missing from build.yml' }

# 4. Banner + About + header show the CLASSIC logo image; no drawn "O" left.
foreach ($pin in @(
  @('34', 'top header logo'),
  @('44', 'dashboard banner logo'),
  @('42', 'About logo'),
  @('40', 'Mobile phone-frame logo')
)) {
  $size = $pin[0]
  if ($mw -notmatch [regex]::Escape("Source=`"pack://application:,,,/Assets/logo-classic.png`" RenderOptions.BitmapScalingMode=`"HighQuality`" Width=`"$size`" Height=`"$size`"")) {
    $errors += "Rule 4: $($pin[1]) is not a logo-classic.png Image ${size}x${size} + HighQuality (v0.51 item 5 OLD thin-ring; v0.55 Item 4 crisp PNG)"
  }
}
if ($mw -match 'Text="O" FontSize="19"') { $errors += 'Rule 4: drawn "O" logo TextBlock (FontSize 19, banner/About .bo) still present' }
if ($mw -match 'Text="O" FontSize="16"') { $errors += 'Rule 4: drawn "O" logo TextBlock (FontSize 16, header chip) still present' }
if ($mw -match 'Width="44" Height="44" CornerRadius="11"') { $errors += 'Rule 4: banner .bo Border (44x44) still present — replace with the logo Image' }
if ($mw -match 'Width="42" Height="42" CornerRadius="11"') { $errors += 'Rule 4: About .bo Border (42x42) still present — replace with the logo Image' }
$aboutIdx = $mw.IndexOf('SettingsTabAbout')
if ($aboutIdx -lt 0) { $errors += 'Rule 4: SettingsTabAbout not found in MainWindow.xaml' }
else {
  $about = $mw.Substring($aboutIdx)
  $refs = ([regex]::Matches($about, 'Assets/logo-classic.png')).Count
  if ($refs -ne 1) { $errors += "Rule 4: About references logo-classic.png $refs time(s), expected exactly 1 (the logo Image)" }
}

# 5. Extension icons regenerated from the 512 PNG.
$pngSig = [byte[]](0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
foreach ($s in @(16, 32, 48, 128)) {
  $p = Join-Path $Root "extension/icons/icon$s.png"
  if (-not (Test-Path $p)) { $errors += "Rule 5: extension/icons/icon$s.png missing"; continue }
  $bytes = [IO.File]::ReadAllBytes($p)
  $sigOk = $true
  for ($i = 0; $i -lt 8; $i++) { if ($bytes[$i] -ne $pngSig[$i]) { $sigOk = $false } }
  if (-not $sigOk) { $errors += "Rule 5: icon$s.png is not a PNG file"; continue }
  $w = [BitConverter]::ToUInt32(@($bytes[19], $bytes[18], $bytes[17], $bytes[16]), 0)
  $h = [BitConverter]::ToUInt32(@($bytes[23], $bytes[22], $bytes[21], $bytes[20]), 0)
  if ($w -ne $s -or $h -ne $s) { $errors += "Rule 5: icon$s.png is ${w}x${h}, expected ${s}x${s}" }
  if ($bytes[24] -ne 8 -or $bytes[25] -ne 6) { $errors += "Rule 5: icon$s.png is bitDepth $($bytes[24]) / colorType $($bytes[25]), expected 8 / 6 (RGBA)" }
  if ($bytes.Length -ne $NEW_ICON_BYTES[$s]) { $errors += "Rule 5: icon$s.png is $($bytes.Length) bytes, expected $($NEW_ICON_BYTES[$s]) (regenerated from logo-v1-orbit-bold-512.png)" }
  $ih = Get-Sha256Hex $bytes
  if ($ih -ne $NEW_ICON_SHA256[$s]) {
    if ($ih -eq $OLD_ICON_SHA256[$s]) { $errors += "Rule 5: icon$s.png is STILL THE OLD logo — not regenerated from the 512 PNG" }
    else { $errors += "Rule 5: icon$s.png SHA256 $ih is not the regenerated new-logo bytes" }
  }
}
$manifest = Get-Content -Raw (Join-Path $Root 'extension/manifest.json')
# v0.52: the manifest version tracks VERSION — derive it (the old
# hard-coded 0.51.0 pin broke on every version bump).
$ver = (Get-Content -Raw (Join-Path $Root 'VERSION')).Trim()
if ($manifest -notmatch [regex]::Escape('"version": "' + $ver + '.0"')) { $errors += "Rule 5: extension manifest version is not $ver.0 (v0.51 — the manifest tracks VERSION)" }

# 6. The measured JS test.
if (-not $Negative) {
  $test = Join-Path $PSScriptRoot 'test-v050-new-logo.js'
  if (-not (Test-Path $test)) { $errors += 'Rule 6: scripts/test-v050-new-logo.js missing' }
  else {
    $out = & node $test 2>&1
    if ($LASTEXITCODE -ne 0) { $errors += "Rule 6: node scripts/test-v050-new-logo.js FAILED (exit $LASTEXITCODE)" }
    elseif (($out -join "`n") -notmatch 'ALL PASS') { $errors += 'Rule 6: new-logo test did not print ALL PASS' }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-logo NEGATIVE TEST FAILED: script passed on the old patterns'; exit 1 }
  Write-Host "check-logo negative test OK (script correctly fails on the old patterns: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-logo FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-logo OK (new V1 Orbit O bold exe icon: .b64 decodes to the 7-size .ico 93854 bytes + local .ico identical + header 34 / banner 44 / About 42 / Mobile 40 all CLASSIC logo-classic.png Images (v0.51 item 5, v0.55 Item 4 crisp) + 4 extension icons regenerated from the 512 PNG).'
exit 0
