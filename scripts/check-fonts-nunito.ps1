# Nunito-only fonts gate (v0.43 — Shoaib, 2026-12-01: live fonts blurry,
# HTML uses Nunito only; system fonts Segoe UI/Calibri/Verdana removed).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. The 5 static Nunito TTFs exist in src/.../Assets/Fonts/ (weights
#     400/600/700/800/900, OFL, instanced from the google/fonts variable
#     font) and are csproj <Resource> entries (text change — the TTF
#     binaries themselves are Step 0 web-UI uploads, never in paths.txt).
#  2. AppFontFamily in App.xaml is the bundled pack URI
#     pack://application:,,,/Assets/Fonts/#Nunito (loads all 5 weights).
#  3. FontService: NunitoPackUri const == the pack URI, Families ==
#     { "Nunito" }, NormalizeFamily returns the pack URI for ANY saved
#     value (old "Segoe UI"/"Calibri"/"Verdana" settings map to Nunito).
#  4. Models.cs font default is the display name "Nunito".
#  5. The Appearance font picker (SetFontFamily) offers Nunito ONLY.
#  6. No system font name ("Segoe UI"/"Calibri"/"Verdana") remains as a
#     font reference in any XAML/cs (comments stripped first — the
#     App.xaml history note "Segoe UI removed" is prose, not a reference).
#  7. ActivationWindow KeyBox FontFamily setter is the pack URI.
#  8. TextFormattingMode="Display" + UseLayoutRounding + SnapsToDevicePixels
#     on all 9 Window roots (MainWindow + 8 Views; v0.55 added
#     TwoFactorModeTipWindow) — the blur fix.
#
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern (AppFontFamily back to "Segoe UI", pack URI dropped).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$fontCs = Get-Content -Raw (Join-Path $src 'Services/FontService.cs')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$csproj = Get-Content -Raw (Join-Path $src 'OutlookAccountManager.csproj')
$activation = Get-Content -Raw (Join-Path $src 'Views/ActivationWindow.xaml')
$packUri = 'pack://application:,,,/Assets/Fonts/#Nunito'

if ($Negative) {
  $app = $app.Replace($packUri, 'Segoe UI')
  $fontCs = $fontCs.Replace($packUri, 'Segoe UI')
}

# 1. TTFs present + csproj resources.
foreach ($f in 'Nunito-Regular.ttf','Nunito-SemiBold.ttf','Nunito-Bold.ttf','Nunito-ExtraBold.ttf','Nunito-Black.ttf') {
  $p = Join-Path $src "Assets/Fonts/$f"
  if (-not (Test-Path $p)) { $errors += "Assets/Fonts/$f missing (Step 0 upload must land it in the repo)" }
  elseif ((Get-Item $p).Length -lt 100000) { $errors += "Assets/Fonts/$f is suspiciously small ($((Get-Item $p).Length) bytes)" }
  if ($csproj -notmatch [regex]::Escape("<Resource Include=`"Assets\Fonts\$f`" />")) {
    $errors += "csproj has no <Resource Include=`"Assets\Fonts\$f`" /> (the TTF would not ship in the build)"
  }
}

# 2. AppFontFamily is the pack URI.
if ($app -notmatch [regex]::Escape("<FontFamily x:Key=`"AppFontFamily`">$packUri</FontFamily>")) {
  $errors += 'App.xaml AppFontFamily is not the bundled Nunito pack URI (fonts would fall back to a system font)'
}

# 3. FontService: pack URI const + Nunito-only families + NormalizeFamily.
if ($fontCs -notmatch [regex]::Escape("NunitoPackUri = `"$packUri`"")) {
  $errors += 'FontService.NunitoPackUri is not the bundled pack URI'
}
if ($fontCs -notmatch 'Families = \{ "Nunito" \}') {
  $errors += 'FontService.Families is not Nunito-only'
}
if ($fontCs -notmatch '(?s)NormalizeFamily\([^)]*\)\s*=> NunitoPackUri;') {
  $errors += 'FontService.NormalizeFamily must return NunitoPackUri for any saved value (old system-font settings map to Nunito)'
}

# 4. Models default display name.
if ($models -notmatch 'FontFamily \{ get; set; \} = "Nunito"') {
  $errors += 'Models.cs FontFamily default is not "Nunito"'
}

# 5. Picker offers Nunito only.
$picker = [regex]::Match($mw, '<ComboBox x:Name="SetFontFamily"[\s\S]*?</ComboBox>').Value
if ($picker -eq '') { $errors += 'SetFontFamily picker not found in MainWindow.xaml' }
else {
  if ($picker -notmatch 'Content="Nunito"') { $errors += 'SetFontFamily picker has no Nunito option' }
  if (([regex]::Matches($picker, '<ComboBoxItem')).Count -ne 1) { $errors += 'SetFontFamily picker must offer exactly one font (Nunito)' }
}

# 6. No system font name as a font reference (comments stripped first).
$xamlFiles = @((Join-Path $src 'App.xaml'), (Join-Path $src 'MainWindow.xaml')) + (Get-ChildItem (Join-Path $src 'Views') -Filter '*.xaml' | ForEach-Object { $_.FullName })
foreach ($f in $xamlFiles) {
  $t = Get-Content -Raw $f
  $t = [regex]::Replace($t, '<!--[\s\S]*?-->', '')
  foreach ($name in 'Segoe UI', 'Calibri', 'Verdana') {
    if ($t -match [regex]::Escape("`"$name`"")) {
      $errors += "$([System.IO.Path]::GetFileName($f)): system font `"$name`" still referenced (Nunito only)"
    }
  }
}
$csFiles = @((Join-Path $src 'Services/FontService.cs'), (Join-Path $src 'Models/Models.cs'))
foreach ($f in $csFiles) {
  $t = Get-Content -Raw $f
  $t = [regex]::Replace($t, '//[^\r\n]*', '')
  foreach ($name in 'Segoe UI', 'Calibri', 'Verdana') {
    if ($t -match [regex]::Escape("`"$name`"")) {
      $errors += "$([System.IO.Path]::GetFileName($f)): system font `"$name`" still referenced (Nunito only)"
    }
  }
}

# 7. ActivationWindow KeyBox setter is the pack URI.
if ($activation -notmatch [regex]::Escape("<Setter Property=`"FontFamily`" Value=`"$packUri`"/>")) {
  $errors += 'ActivationWindow KeyBox FontFamily is not the bundled Nunito pack URI'
}

# 8. Blur switches on all 7 Window roots.
$windowFiles = @((Join-Path $src 'MainWindow.xaml')) + (Get-ChildItem (Join-Path $src 'Views') -Filter '*.xaml' | ForEach-Object { $_.FullName })
$displayCount = 0
foreach ($f in $windowFiles) {
  $t = Get-Content -Raw $f
  $displayCount += ([regex]::Matches($t, 'TextOptions\.TextFormattingMode="Display"')).Count
  if ($t -notmatch 'UseLayoutRounding="True"') { $errors += "$([System.IO.Path]::GetFileName($f)): Window root has no UseLayoutRounding (blur fix)" }
  if ($t -notmatch 'SnapsToDevicePixels="True"') { $errors += "$([System.IO.Path]::GetFileName($f)): Window root has no SnapsToDevicePixels (blur fix)" }
}
if ($displayCount -ne 9) { $errors += "Expected TextFormattingMode=Display on 9 Window roots, found $displayCount" }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-fonts-nunito NEGATIVE TEST FAILED: script passed on the old (Segoe UI) pattern'; exit 1 }
  Write-Host "check-fonts-nunito negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-fonts-nunito FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-fonts-nunito OK (5 bundled Nunito TTFs + csproj Resources + pack URI AppFontFamily + FontService Nunito-only + picker Nunito-only + zero system fonts + ActivationWindow pack URI + Display mode on 8 windows)'
exit 0
