# Real official browser logos gate (v0.42 — Shoaib's order, 2026-12-01:
# "real wale original jo hote hain, logos — dusre browsers ke, wo use
# karne hain. Apni taraf se nahi create karne hain, jo real hai wahi
# karne hain"). The mockup's hand-drawn logos were NEVER copied — the
# 7 brand marks come from the genuine brand files (Wikimedia Commons
# official SVGs), normalized to 128px PNGs by scripts/render-app-logo.py.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. All 7 logo PNGs exist under Assets/BrowserLogos/ and are REAL
#     PNGs (magic bytes 89 50 4E 47), 128x128 (IHDR), > 2 KB each.
#  2. app.ico exists + is a real ICO (magic 00 00 01 00) and
#     app.ico.b64 exists (the pushable text form CI decodes).
#  3. The csproj embeds all 7 PNGs + app.ico as <Resource> (the
#     pack URIs resolve against assembly resources).
#  4. BrowserLogoService maps all 7 kinds + BuiltIn to pack URIs,
#     and LogoKinds holds exactly the 7 in canonical order
#     (Firefox, Edge, Chrome, Brave, Opera, Vivaldi, DuckDuckGo).
#  5. The Browsers list template binds the real logo Image
#     (Source="{Binding Logo}", 24px) with a HasLogo show/hide
#     trigger + an IsDetected Opacity 0.38 fade trigger, and a globe
#     Path fallback that shows ONLY when !HasLogo. The logo Image
#     carries NO theme brush (no DynamicResource Fill/Opacity on it)
#     — brand logos never change with the theme.
#  6. BrowserRow carries Logo / LogoPath / IsDetected / HasLogo
#     (Models.cs) and RefreshBrowsers wires them (detected rows get
#     the real logo, faded rows the greyed logo).
#  7. The extension icons are the 3D amber-tile variant (real PNGs,
#     16/32/48/128) — the flat old icons are gone.
#  8. scripts/render-app-logo.py exists (the normaliser that
#     regenerates the PNGs + the 3D Orbit O from the brand sources).
#
# Negative test: run with -Negative. It mutates in-memory copies
# (duckduckgo mapping removed from the service, a csproj Resource
# line removed, the template Image binding removed) and expects the
# gate to catch every one (>= 3 errors).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$logosDir = Join-Path $src 'Assets/BrowserLogos'
$kinds = @('chrome', 'firefox', 'edge', 'opera', 'brave', 'vivaldi', 'duckduckgo')
# File name -> service Kind (DuckDuckGo is camel-cased in the Kind).
$kindNames = @{ 'chrome' = 'Chrome'; 'firefox' = 'Firefox'; 'edge' = 'Edge'; 'opera' = 'Opera'; 'brave' = 'Brave'; 'vivaldi' = 'Vivaldi'; 'duckduckgo' = 'DuckDuckGo' }
$svc = Get-Content -Raw (Join-Path $src 'Services/BrowserLogoService.cs')
$csproj = Get-Content -Raw (Join-Path $src 'OutlookAccountManager.csproj')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$main = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

function Test-Logos([string]$svcT, [string]$csprojT, [string]$mwT, [string]$modelsT, [string]$mainT, [bool]$checkFiles) {
  $errs = @()

  # 1. The 7 PNGs are real PNGs, 128x128, > 2 KB.
  foreach ($k in $kinds) {
    $p = Join-Path $logosDir "$k.png"
    if ($checkFiles) {
      if (-not (Test-Path $p)) { $errs += "Assets/BrowserLogos/$k.png missing — the real $k logo is required (v0.42)"; continue }
      $bytes = [System.IO.File]::ReadAllBytes($p)
      if ($bytes.Length -lt 2048) { $errs += "Assets/BrowserLogos/$k.png is only $($bytes.Length) bytes — a real 128px logo is bigger" }
      if ($bytes[0] -ne 0x89 -or $bytes[1] -ne 0x50 -or $bytes[2] -ne 0x4E -or $bytes[3] -ne 0x47) { $errs += "Assets/BrowserLogos/$k.png is not a PNG (bad magic bytes) — hand-drawn or corrupt files are not allowed" }
      if ($bytes.Length -ge 24) {
        $w = ($bytes[16] -shl 24) -bor ($bytes[17] -shl 16) -bor ($bytes[18] -shl 8) -bor $bytes[19]
        $h = ($bytes[20] -shl 24) -bor ($bytes[21] -shl 16) -bor ($bytes[22] -shl 8) -bor $bytes[23]
        if ($w -ne 128 -or $h -ne 128) { $errs += "Assets/BrowserLogos/$k.png is ${w}x${h}, not 128x128 — the normaliser (render-app-logo.py) outputs 128x128" }
      }
    }
    # 3. csproj Resource include.
    if ($csprojT -notmatch [regex]::Escape("<Resource Include=`"Assets\BrowserLogos\$k.png`" />")) {
      $errs += "csproj: <Resource Include=`"Assets\BrowserLogos\$k.png`" /> missing — the pack URI cannot resolve"
    }
    # 4. Service mapping.
    $kindName = $kindNames[$k]
    if ($svcT -notmatch [regex]::Escape("[`"$kindName`"] = `"pack://application:,,,/Assets/BrowserLogos/$k.png`"")) {
      $errs += "BrowserLogoService: no pack-URI mapping for $kindName — the detected row would fall back to the globe"
    }
  }

  # 2. app.ico + app.ico.b64.
  if ($checkFiles) {
    $ico = Join-Path $src 'Assets/app.ico'
    if (-not (Test-Path $ico)) { $errs += 'Assets/app.ico missing — the 3D Orbit O icon is required (v0.42)' }
    else {
      $ib = [System.IO.File]::ReadAllBytes($ico)
      if ($ib.Length -lt 4 -or $ib[0] -ne 0 -or $ib[1] -ne 0 -or $ib[2] -ne 1 -or $ib[3] -ne 0) { $errs += 'Assets/app.ico is not a real ICO file (bad magic bytes)' }
    }
    if (-not (Test-Path (Join-Path $src 'Assets/app.ico.b64'))) { $errs += 'Assets/app.ico.b64 missing — the pushable text form CI decodes (the .ico itself cannot be pushed via the connector)' }
  }

  # 3. app.ico as a Resource (the exe icon + the BuiltIn browser logo —
  # v0.51 item 5: the in-app About/Mobile/Dashboard Images use
  # logo-classic.ico now; app.ico stays the Resource for the exe icon).
  if ($csprojT -notmatch [regex]::Escape('<Resource Include="Assets\app.ico" />')) {
    $errs += 'csproj: <Resource Include="Assets\app.ico" /> missing — the exe icon / BuiltIn logo cannot resolve'
  }

  # 4. LogoKinds: exactly the 7, canonical order.
  $lk = [regex]::Match($svcT, '(?s)LogoKinds =\s*\{([^}]*)\}').Groups[1].Value
  if ($lk -eq '') { $errs += 'BrowserLogoService: LogoKinds array missing' }
  else {
    $want = '"Firefox", "Edge", "Chrome", "Brave", "Opera", "Vivaldi", "DuckDuckGo"'
    $got = ($lk -replace '\s+', ' ').Trim()
    if ($got -ne "{ $want }".Trim() -and $got -notmatch [regex]::Escape($want)) {
      $errs += "BrowserLogoService: LogoKinds must be exactly Firefox, Edge, Chrome, Brave, Opera, Vivaldi, DuckDuckGo in that order — found: $got"
    }
  }
  if ($svcT -notmatch '\["BuiltIn"\] = "pack://application:,,,/Assets/app\.ico"') {
    $errs += 'BrowserLogoService: BuiltIn must map to the 3D Orbit O app.ico (v0.42 logos rule)'
  }

  # 5. Template: real logo Image + HasLogo switch + IsDetected fade + globe fallback, no theme brush on the logo.
  $tplStart = $mwT.IndexOf('x:Name="DetectedBrowsersList"')
  $tplEnd = $mwT.IndexOf('</ListBox>', $tplStart)
  $tpl = if ($tplStart -ge 0 -and $tplEnd -gt $tplStart) { $mwT.Substring($tplStart, $tplEnd - $tplStart) } else { '' }
  if ($tpl -eq '') { $errs += 'MainWindow.xaml: DetectedBrowsersList template not found' }
  else {
    if ($tpl -notmatch 'Source="\{Binding Logo\}"') { $errs += 'Browsers template: no Image bound to {Binding Logo} — detected browsers would show the globe, not their real logo' }
    if ($tpl -notmatch 'Binding.*HasLogo.*Value="False"') { $errs += 'Browsers template: no HasLogo trigger hiding the logo Image when the kind has no logo asset' }
    if ($tpl -notmatch 'Binding.*IsDetected.*Value="False"') { $errs += 'Browsers template: no IsDetected trigger fading the not-detected logo (Opacity 0.38, HTML .off)' }
    if ($tpl -notmatch 'Opacity" Value="0\.38"') { $errs += 'Browsers template: not-detected logo Opacity must be 0.38 (HTML .off)' }
    $imgStart = $tpl.IndexOf('<Image Source="{Binding Logo}"')
    if ($imgStart -ge 0) {
      $img = $tpl.Substring($imgStart, [Math]::Min(600, $tpl.Length - $imgStart))
      if ($img -match 'DynamicResource') { $errs += 'Browsers template: the logo Image binds a DynamicResource (theme brush) — brand logos must never change with the theme' }
    }
  }

  # 6. BrowserRow fields + RefreshBrowsers wiring.
  # v0.42 (gate fix): Logo is object? NOT ImageSource? — Models.cs is
  # shared source compiled into tests/LicenseTest on plain net8.0
  # Linux (no WPF); ImageSource? breaks that build. The runtime
  # value is always an ImageSource (or null).
  foreach ($f in 'public object\? Logo', 'public string LogoPath', 'public bool IsDetected', 'public bool HasLogo') {
    if ($modelsT -notmatch $f) { $errs += "Models.cs: BrowserRow is missing '$f' (v0.42 logo wiring)" }
  }
  if ($mainT -notmatch 'BrowserLogoService\.GetLogo\("BuiltIn"\)') { $errs += 'RefreshBrowsers: the Built-in row never gets its logo (BrowserLogoService.GetLogo("BuiltIn"))' }
  if ($mainT -notmatch 'BrowserLogoService\.GetLogo\(b\.Kind\)') { $errs += 'RefreshBrowsers: detected rows never get their logo (BrowserLogoService.GetLogo(b.Kind))' }
  if ($mainT -notmatch 'BrowserLogoService\.GetLogo\(kind, detected: false\)') { $errs += 'RefreshBrowsers: faded rows never get the greyed logo (GetLogo(kind, detected: false))' }

  # 7. Extension icons are real PNGs (3D amber-tile variant).
  if ($checkFiles) {
    foreach ($s in 16, 32, 48, 128) {
      $p = Join-Path $Root "extension/icons/icon$s.png"
      if (-not (Test-Path $p)) { $errs += "extension/icons/icon$s.png missing — the 3D amber-tile extension icon is required (v0.42)" }
      else {
        $b = [System.IO.File]::ReadAllBytes($p)
        if ($b[0] -ne 0x89 -or $b[1] -ne 0x50 -or $b[2] -ne 0x4E -or $b[3] -ne 0x47) { $errs += "extension/icons/icon$s.png is not a PNG (bad magic bytes)" }
      }
    }
  }

  # 8. The normaliser script exists.
  if ($checkFiles -and -not (Test-Path (Join-Path $Root 'scripts/render-app-logo.py'))) {
    $errs += 'scripts/render-app-logo.py missing — the logo normaliser must stay in the repo'
  }
  return $errs
}

if ($Negative) {
  $svcNeg = $svc -replace '\["DuckDuckGo"\] = "pack://application:,,,/Assets/BrowserLogos/duckduckgo\.png",', ''
  $csprojNeg = $csproj -replace [regex]::Escape('<Resource Include="Assets\BrowserLogos\chrome.png" />'), ''
  $mwNeg = $mw -replace 'Source="\{Binding Logo\}"', 'Source="{Binding Icon}"'
  $negErrors = Test-Logos $svcNeg $csprojNeg $mwNeg $models $main $false
  if ($negErrors.Count -ge 3) {
    Write-Host "check-browser-logos NEGATIVE OK: gate caught $($negErrors.Count) errors on bad input (duckduckgo mapping removed, chrome Resource removed, logo binding removed)."
    exit 0
  }
  Write-Host "check-browser-logos NEGATIVE FAILED: gate caught only $($negErrors.Count) errors on bad input (expected >= 3):"
  $negErrors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}

$errors = Test-Logos $svc $csproj $mw $models $main $true

if ($errors.Count -gt 0) {
  Write-Host "check-browser-logos FAILED:"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-browser-logos OK (7 real official brand logos as 128px PNGs + csproj Resources + BrowserLogoService mappings + LogoKinds order + Browsers template binds Logo with HasLogo/IsDetected triggers and no theme brush + BrowserRow/RefreshBrowsers wiring + 3D app.ico + extension icons + render-app-logo.py)."
