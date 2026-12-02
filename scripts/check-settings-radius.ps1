# Settings radius gate (v0.18 Item 5).
#
# Shoaib said the Settings boxes look "bilkul gol" (completely round).
# Audit of the whole PageSettings subtree (v0.18): the ONLY fully-round
# elements are the 5 Settings sub-tab pills (SettingsTabButton template,
# CornerRadius 9 at MinHeight 34 — HTML .subtab, v0.43). Everything else
# was already lightly rounded — cards 12 (HTML .card), About logo tile
# 14, TextBox/ComboBox 8 — and stays as it is.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. SettingsTabButton template CornerRadius is 9 (HTML .subtab
#     radius 9, v0.43 — was 10; the old 999px claim was wrong,
#     mockup CSS says radius 9).
#  2. No CornerRadius above 14 anywhere in the PageSettings subtree
#     (cards 12, logo tile 14 — pins the audit so no new fully-round
#     box can creep back into Settings).
#  3. CardBorderStyle stays 12 (regression pin — the fix flattens the
#     pills, not the cards).
#
# Negative test: run with -Negative to verify the script FAILS on the
# old patterns (pills back to 19).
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
  # Old pattern: pills fully round again.
  $app = $app -replace '(<Style x:Key="SettingsTabButton"[\s\S]*?CornerRadius=")9(")', '${1}19${2}'
}

$tabStyle = [regex]::Match($app, '<Style x:Key="SettingsTabButton"[\s\S]*?</Style>')
if (-not $tabStyle.Success) { $errors += 'SettingsTabButton style not found in App.xaml' }
elseif ($tabStyle.Value -notmatch 'CornerRadius="9"') { $errors += 'SettingsTabButton CornerRadius is not 9 (pills are fully round again)' }

$setStart = $mw.IndexOf('x:Name="PageSettings"')
if ($setStart -lt 0) { $errors += 'PageSettings not found' }
else {
  $settings = $mw.Substring($setStart)
  $radii = [regex]::Matches($settings, 'CornerRadius="(\d+)"') | ForEach-Object { [int]$_.Groups[1].Value }
  $big = $radii | Where-Object { $_ -gt 14 }
  if ($big.Count -gt 0) { $errors += "PageSettings has CornerRadius above 14: $($big -join ',') (max allowed 14, the About logo tile)" }
}

$cardStyle = [regex]::Match($app, '<Style x:Key="CardBorderStyle"[\s\S]*?</Style>')
if (-not $cardStyle.Success) { $errors += 'CardBorderStyle not found in App.xaml' }
elseif ($cardStyle.Value -notmatch 'CornerRadius" Value="12"') { $errors += 'CardBorderStyle CornerRadius is not 12 (cards were over-flattened)' }

if ($errors.Count -gt 0) {
  Write-Host "check-settings-radius FAILED:"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-settings-radius OK'
exit 0
