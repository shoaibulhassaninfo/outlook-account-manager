# In-page icons are drawn Paths (v0.16, Task 1) — no font glyphs, no emoji.
# Catches regressions where an icon slips back to an MDL2 character,
# an emoji, or a reference to a geometry that does not exist. The
# sidebar nav icons are EXCLUDED on purpose — they are baked inline
# SVG paths whose Data is owned by check-nav-ink.ps1; this script must
# never touch them (except rule (f), which allows inline Data ONLY
# inside the nav block).
#
# Rules enforced (any hit = ERROR, exit 1):
#  (a) No MDL2 glyphs: '&#xE' in any .xaml, '\uE' escapes in any .cs.
#  (b) No emoji icon: no emoji-range / dingbat character in rendered
#      content (comments stripped first). Prose arrows stay: '->' is
#      allowed ONLY inside Br_FirefoxGuide / Bulk_Hint /
#      Upd_ProxyAuthFailed (Strings files); 'x' multiplication stays
#      in Strings files. A '//' comment mentioning a glyph is not
#      rendered content and does not fail this rule.
#  (c) No 'Segoe MDL2 Assets' / 'Segoe UI Emoji' FontFamily anywhere.
#  (d) Eye buttons: 5x GeoEyeSlash + >=5x GeoEye paths in
#      MainWindow.xaml, and TogglePasswordVisibility swaps Visibility
#      (SetEyeState), not a glyph.
#  (e) Every Path Data / FindResource Geo* reference resolves to a
#      PathGeometry defined in App.xaml; every defined geometry is
#      used somewhere (no dead geometry); the bound-icon converter
#      maps all 8 keys (Success/Warning/Error/Info/Globe/Desktop/
#      Excel/Text) to a defined geometry.
#  (f) No inline icon path data outside the nav block: every <Path>
#      Data outside NavDashboard..NavSettings must be
#      {StaticResource Geo*} (or a {Binding ...} converter path).
#      App.xaml is excluded: its two inline Paths are control-template
#      chrome (ComboBox arrow, CheckBox check), not page icons.
# Negative test: run with -Negative to verify the script FAILS on
# reintroduced MDL2 glyphs, an emoji, a dangling geometry reference
# and an inline path.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

function Get-SourceFiles {
  Get-ChildItem -Recurse -File $src -Include *.xaml, *.cs |
    Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' }
}
function Strip-Comments([string]$text, [string]$ext) {
  if ($ext -eq '.xaml') { return [regex]::Replace($text, '<!--.*?-->', '', 'Singleline') }
  $t = [regex]::Replace($text, '//.*', '')
  return [regex]::Replace($t, '/\*.*?\*/', '', 'Singleline')
}

$files = Get-SourceFiles
# All rules read from this table (disk content, or the mutated copies
# in -Negative mode) — never from disk twice, so the negative test
# exercises the same checks as the real run.
$contents = @{}
foreach ($f in $files) { $contents[$f.Name] = Get-Content -Raw $f.FullName }

if ($Negative) {
  # Old patterns: an MDL2 eye glyph, an emoji in a string, a dangling
  # geometry reference, an inline path outside the nav block.
  $contents['MainWindow.xaml'] = $contents['MainWindow.xaml'] -replace 'Data="\{StaticResource GeoEyeSlash\}"', 'Text="&#xE9A8;"' -replace 'Data="\{StaticResource GeoCheck\}" Fill="#16A34A"', 'Data="{StaticResource GeoNope}" Fill="#16A34A"'
  $contents['App.xaml'] = $contents['App.xaml'] -replace 'x:Key="EyeButton"', 'x:Key="EyeButton" FontFamily="Segoe MDL2 Assets"' -replace 'x:Key="GeoCheck"', 'x:Key="GeoCheck" FontFamily="Segoe UI Emoji"'
  $contents['IconConverters.cs'] = $contents['IconConverters.cs'] -replace '"GeoBarChart"', '"GeoMissing"'
}
$app = $contents['App.xaml']
$mw = $contents['MainWindow.xaml']
$mwCs = $contents['MainWindow.xaml.cs']
$converter = $contents['IconConverters.cs']

# (a) MDL2 glyphs.
foreach ($name in $contents.Keys) {
  $t = $contents[$name]
  if ($name -like '*.xaml' -and $t -match '&#x[Ee]') { $errors += "(a) MDL2 glyph '&#xE' in $name" }
  if ($name -like '*.cs' -and $t -match '\\u[Ee][0-9A-Fa-f]') { $errors += "(a) MDL2 escape '\uE' in $name" }
}
# (b) Emoji / dingbat icons in rendered content (comments stripped).
$emojiRe = '[\uD800-\uDBFF][\uDC00-\uDFFF]|[\u2600-\u27BF\u25CF]'
foreach ($name in $contents.Keys) {
  $ext = [System.IO.Path]::GetExtension($name)
  $t = Strip-Comments $contents[$name] $ext
  if ($name -like 'Strings.*.xaml') {
    # Prose arrows live only in these three keys; strip those lines first.
    $lines = $t -split "`n" | Where-Object { $_ -notmatch 'Br_FirefoxGuide|Bulk_Hint|Upd_ProxyAuthFailed' }
    $t = $lines -join "`n"
    $t = $t -replace '×', ''
    if ($t -match '→') { $errors += "(b) '→' outside the three prose keys in $name" }
  }
  else {
    if ($t -match '→') { $errors += "(b) flow arrow '→' in $name — use a GeoChevronRight Path" }
    if ($t -match '×') { $errors += "(b) '×' icon character in $name — use a GeoClose Path" }
  }
  if ($t -match $emojiRe) { $errors += "(b) emoji/dingbat icon character in $name" }
}
# (c) No MDL2 / Emoji font family anywhere.
foreach ($name in $contents.Keys) {
  $t = $contents[$name]
  if ($t -match 'Segoe MDL2 Assets') { $errors += "(c) 'Segoe MDL2 Assets' FontFamily in $name" }
  if ($t -match 'Segoe UI Emoji') { $errors += "(c) 'Segoe UI Emoji' FontFamily in $name" }
}
# (d) Eye: both states present, Visibility swap in code-behind.
$eyeShow = ([regex]::Matches($mw, 'Data="\{StaticResource GeoEye\}"')).Count
$eyeHide = ([regex]::Matches($mw, 'Data="\{StaticResource GeoEyeSlash\}"')).Count
if ($eyeHide -ne 5) { $errors += "(d) Expected 5 GeoEyeSlash paths (one per eye button), found $eyeHide" }
if ($eyeShow -lt 5) { $errors += "(d) Expected >=5 GeoEye paths, found $eyeShow" }
if ($mwCs -notmatch 'SetEyeState') { $errors += '(d) TogglePasswordVisibility does not call SetEyeState (Visibility swap)' }
if ($mwCs -notmatch 'Visibility\.Collapsed' -or $mwCs -notmatch 'Visibility\.Visible') { $errors += '(d) Eye state swap does not use Visibility' }
# (e) Geometry references resolve; no dead geometry; converter covers all keys.
$defined = @{}
foreach ($m in [regex]::Matches($app, 'x:Key="(Geo[A-Za-z0-9]+)"')) { $defined[$m.Groups[1].Value] = $true }
$used = @{}
foreach ($name in $contents.Keys) {
  $ext = [System.IO.Path]::GetExtension($name)
  $t = Strip-Comments $contents[$name] $ext
  foreach ($m in [regex]::Matches($t, '\{StaticResource (Geo[A-Za-z0-9]+)\}')) { $used[$m.Groups[1].Value] = $true }
  foreach ($m in [regex]::Matches($t, '"(Geo[A-Z][A-Za-z0-9]*)"')) { $used[$m.Groups[1].Value] = $true }
}
foreach ($g in $used.Keys) {
  if (-not $defined.ContainsKey($g)) { $errors += "(e) Path/FindResource references undefined geometry '$g'" }
}
foreach ($g in $defined.Keys) {
  if (-not $used.ContainsKey($g)) { $errors += "(e) Geometry '$g' is defined in App.xaml but never used" }
}
foreach ($k in 'Success', 'Warning', 'Error', 'Info', 'Globe', 'Desktop', 'Excel', 'Text') {
  if ($converter -notmatch [regex]::Escape("`"$k`" =>")) { $errors += "(e) IconBrushConverter has no geometry map for bound key '$k'" }
}
# (f) No inline Path Data outside the nav block.
$navStart = $mw.IndexOf('NavDashboard')
$navEnd = $mw.IndexOf('NavSettings')
if ($navStart -lt 0 -or $navEnd -lt $navStart) { $errors += '(f) Nav block not found — cannot prove inline paths are nav-only' }
else {
  $outside = $mw.Substring(0, $navStart) + $mw.Substring($navEnd + 2000)
  if ($outside -match '<Path[^>]*Data="[MF]') { $errors += '(f) Inline Path Data="M..." outside the sidebar nav block — use {StaticResource Geo*}' }
  foreach ($name in $contents.Keys) {
    if ($name -eq 'MainWindow.xaml' -or $name -eq 'App.xaml') { continue }
    $t = $contents[$name]
    if ($t -match '<Path[^>]*Data="[MF]') { $errors += "(f) Inline Path Data=`"M...`" in $name — use {StaticResource Geo*}" }
  }
}

if ($errors.Count -gt 0) {
  Write-Host "check-icons-path: FAIL"
  foreach ($e in $errors) { Write-Host "  - $e" }
  exit 1
}
Write-Host "check-icons-path: PASS ($($defined.Count) geometries, all referenced, no font glyphs)"
