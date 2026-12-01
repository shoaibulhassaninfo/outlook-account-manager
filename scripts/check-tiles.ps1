# Quick Access tiles gate (v0.18 Item 3).
#
# Shoaib's 0.17 screenshot (Screenshot_2026-11-29_002521.png) showed:
# the "(Chrome / Edge / Firefox)" subtitle clipped at the right edge,
# the "Coming Soon" badge overlapping the phone icon, and the 112px
# tiles cramped once titles wrap to 2 lines in ur/es/bn.
# Fix: tiles 112 -> 148 tall, icons 30 -> 28, subtitles wrap, badge
# in-flow below the subtitle, icons colourful in the HTML palette.
# scripts/render-tiles.py does the real-pixel measurement (all 4
# languages, wrapped lines, centring bands); this script pins the fix
# in the XAML so a regression fails the local-first gate.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. All 4 TileButtons are Height="148" (uniform).
#  2. v0.42: 3 tile Path icons are 28x28 — the Installed tile's
#     GeoGlobe is GONE, replaced by 3 real browser logo Images
#     (chrome/edge/firefox, 24x24, HTML .tic-logos).
#  3. All 4 tile subtitles carry TextWrapping="Wrap" (the Installed
#     subtitle is 150px in a 128px content width — without wrap it
#     clips, as on the screenshot).
#  4. No negative-margin badge anywhere in the tile grid (the old
#     overlaid badge, Margin 0,-8,-6,0, sat on the phone icon), and
#     the badge Border follows the Mobile Tab subtitle inside the same
#     StackPanel (in-flow, cannot overlap).
#  5. Icon fills are the HTML palette, one each in the tile grid:
#     GeoDesktop GreenLightBrush, GeoPhone OrangeBrush, GeoMinWindow
#     PurpleBrush — not one blue for all three. v0.18 (Item 8):
#     fills are brush references now (LightBlue values pinned by
#     check-appearance Rule 2), not literal hexes.
#     v0.42: GeoGlobe is GONE from the grid — the Installed tile
#     shows 3 real browser logos instead (rule 5b).
#  6. TileButton Padding is 10,12 (the 148px height leaves room for
#     the 3-line worst-case title + 2-line subtitle with even bands).
#  7. scripts/render-tiles.py exists (the visual proof for this fix).
#
# Negative test: run with -Negative to verify the script FAILS on the
# old patterns (tiles back to 112, one subtitle unwrapped, badge
# overlaid again).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$app = Get-Content -Raw (Join-Path $src 'App.xaml')

if ($Negative) {
  # Old patterns: 112px tiles, Installed subtitle unwrapped, badge overlaid.
  $mw = $mw -replace 'Style="\{StaticResource TileButton\}" Height="148"', 'Style="{StaticResource TileButton}" Height="112"'
  $mw = $mw -replace 'Text="\{DynamicResource Dash_QAInstalledSub\}" FontSize="12" Foreground="\{DynamicResource MutedBrush\}" TextAlignment="Center" TextWrapping="Wrap"',
    'Text="{DynamicResource Dash_QAInstalledSub}" FontSize="12" Foreground="{DynamicResource MutedBrush}" TextAlignment="Center"'
  # v0.19 (Item 1): the badge radius is 5 now, not 999 — the injected
  # fault here is the POSITION (top-right overlap), not the radius.
  # (The search pattern uses the NoteAmberBorderBrush — the live badge
  # border since v0.18 Item 8, not the literal #F5D48B.)
  $mw = $mw -replace 'HorizontalAlignment="Center" CornerRadius="5" Background="\{DynamicResource PillOrangeBgBrush\}" BorderBrush="\{DynamicResource NoteAmberBorderBrush\}" BorderThickness="1" Padding="8,3" Margin="0,8,0,0"',
    'HorizontalAlignment="Right" VerticalAlignment="Top" CornerRadius="5" Background="{DynamicResource PillOrangeBgBrush}" BorderBrush="{DynamicResource NoteAmberBorderBrush}" BorderThickness="1" Padding="8,3" Margin="0,-8,-6,0"'
}

$qaStart = $mw.IndexOf('UniformGrid Columns="2"')
$qaEnd = $mw.IndexOf('</UniformGrid>', $qaStart)
if ($qaStart -lt 0 -or $qaEnd -lt 0) { $errors += 'Quick Access tile grid not found' }
else {
  $qa = $mw.Substring($qaStart, $qaEnd - $qaStart)
  $heights = [regex]::Matches($qa, 'Style="\{StaticResource TileButton\}" Height="(\d+)"') | ForEach-Object { $_.Groups[1].Value }
  if ($heights.Count -ne 4 -or ($heights | Select-Object -Unique).Count -ne 1 -or $heights[0] -ne '148') {
    $errors += "Tile heights are not uniform 148 (found: $($heights -join ','))"
  }
  $icons = [regex]::Matches($qa, 'Data="\{StaticResource (Geo\w+)\}" Fill="(\{DynamicResource [A-Za-z]+Brush\})" Width="(\d+)" Height="(\d+)"')
  if ($icons.Count -ne 3) { $errors += "Expected 3 tile icons, found $($icons.Count) (v0.42 — Installed tile uses 3 logo Images, not a GeoGlobe Path)" }
  foreach ($ic in $icons) {
    if ($ic.Groups[3].Value -ne '28' -or $ic.Groups[4].Value -ne '28') {
      $errors += "Tile icon $($ic.Groups[1].Value) is not 28x28 ($($ic.Groups[3].Value)x$($ic.Groups[4].Value))"
    }
  }
  $wantFill = @{ GeoDesktop = '{DynamicResource GreenLightBrush}'; GeoPhone = '{DynamicResource OrangeBrush}'; GeoMinWindow = '{DynamicResource PurpleBrush}' }
  # 5b. v0.42: the Installed tile shows 3 real browser logos (24x24).
  foreach ($logo in 'chrome','edge','firefox') {
    if ($qa -notmatch [regex]::Escape("Source=`"pack://application:,,,/Assets/BrowserLogos/$logo.png`" Width=`"24`" Height=`"24`"")) {
      $errors += "Installed tile is missing the real $logo logo Image (24x24, v0.42 — GeoGlobe replaced by .tic-logos)"
    }
  }
  if ($qa -match 'GeoGlobe') { $errors += 'GeoGlobe must be gone from the tile grid in v0.42 (Installed tile shows real browser logos)' }
  foreach ($geo in $wantFill.Keys) {
    $m = [regex]::Match($qa, "Data=`"\{StaticResource $geo\}`" Fill=`"(\{DynamicResource [A-Za-z]+Brush\})`"")
    if (-not $m.Success) { $errors += "Tile icon $geo not found in the tile grid" }
    elseif ($m.Groups[1].Value -ne $wantFill[$geo]) {
      $errors += "Tile icon $geo Fill is $($m.Groups[1].Value), want $($wantFill[$geo])"
    }
  }
  $subs = [regex]::Matches($qa, 'Dash_QA\w+Sub\}" FontSize="12"[^>]*>')
  if ($subs.Count -ne 4) { $errors += "Expected 4 tile subtitles, found $($subs.Count)" }
  foreach ($s in $subs) {
    if ($s.Value -notmatch 'TextWrapping="Wrap"') { $errors += "Tile subtitle does not wrap: $($s.Value.Substring(0, [Math]::Min(80, $s.Value.Length)))" }
  }
  if ($qa -match 'Margin="0,-') { $errors += 'Negative-margin badge still in the tile grid (overlaid badge overlaps the icon)' }
  if ($qa -notmatch 'Dash_QAMobileTabSub[\s\S]*?Dash_QAMobileTabBadge') { $errors += 'Mobile Tab badge does not follow the subtitle (not in-flow)' }
}

$tileStyle = [regex]::Match($app, '<Style x:Key="TileButton"[\s\S]*?</Style>')
if (-not $tileStyle.Success) { $errors += 'TileButton style not found in App.xaml' }
elseif ($tileStyle.Value -notmatch 'Padding" Value="10,12"') { $errors += 'TileButton Padding is not 10,12' }

if (-not (Test-Path (Join-Path $Root 'scripts/render-tiles.py'))) { $errors += 'scripts/render-tiles.py is missing (visual proof for the tile fix)' }

if ($errors.Count -gt 0) {
  Write-Host "check-tiles FAILED:"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-tiles OK'
exit 0
