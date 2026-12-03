# Selection colour audit (v0.51, Item 4 — the v0.50 live failure).
#
# ROOT CAUSE (Shoaib, 2026-12-03, screenshot): selected DataGrid rows
# render solid Windows BLUE (#0078D7-ish). The row style already sets
# TintBgBrush on IsSelected (App.xaml DarkGridRow), but the selection
# itself is painted by the SYSTEM HighlightBrush at the cell/selection
# layer, which the row trigger never reaches — so the blue survived
# every earlier "selection" fix.
# FIX (v0.51 item 4): override the four system selection brushes with
# the theme's own tint + text colours in ThemeService.Apply (runs on
# every theme change, so every theme selects in the clean design:
# Amber #FFF7E8, Light Blue #F4F9FF, Dark #202634, Green #EFF7F3),
# AND tint the cell itself on IsSelected (DarkGridCell). The mockup
# already had the cream selected row (tbody tr.selected td
# background #FFF7E8) — no mockup change was needed for selection.
# The live WPF proof is his screenshot (PC-only); the mockup rule is
# pinned here.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. ThemeService.Apply overrides all four system selection brushes
#     from the theme's TintBgBrush / TextBrush.
#  2. App.xaml DarkGridCell tints its own background on IsSelected.
#  3. The mockup keeps the cream selected row (rule + a selected row).
#     CI SKIP (v0.51 CI fix, run #142): the mockup lives OUTSIDE the
#     repo (../your_files/), so CI can never see it — when the file is
#     absent, rule 3 is SKIPPED loudly (exit 0) and rules 1-2 stay
#     enforced. Same lesson as v0.48 (test-v048-open-buttons.js):
#     a gate invoked by build.ps1 must never FAIL on a file that
#     only exists on the dev machine.
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.51 pattern (system-brush override neutered).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

$theme = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Services/ThemeService.cs')
$appx = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/App.xaml')
$mockupPath = Join-Path $Root '..' 'your_files' 'dashboard-clean-redesign' 'dashboard-clean-redesign.html'
$mockupMissing = -not (Test-Path $mockupPath)
$mockup = if ($mockupMissing) { '' } else { Get-Content -Raw $mockupPath }
if ($mockupMissing) { Write-Host 'check-selection-color SKIP: mockup not found at ../your_files/dashboard-clean-redesign/dashboard-clean-redesign.html — it lives outside the repo so CI cannot see it; mockup rules skipped, repo rules still enforced (v0.51 Item 4).' }

if ($Negative) {
  $theme = $theme.Replace("SystemColors.HighlightBrushKey", "SystemColors.HighlightBrushKeyX")
}

# 1. ThemeService.Apply overrides the system selection brushes.
foreach ($key in @('SystemColors.HighlightBrushKey', 'SystemColors.HighlightTextBrushKey', 'SystemColors.InactiveSelectionHighlightBrushKey', 'SystemColors.InactiveSelectionHighlightTextBrushKey')) {
  if (-not $theme.Contains("app.Resources[$key]")) { $errors += "ThemeService: no override for $key (v0.51 Item 4 — the Windows blue selection survives)" }
}
if (-not $theme.Contains('palette["TintBgBrush"]')) { $errors += 'ThemeService: selection background is not taken from the theme TintBgBrush (v0.51 Item 4)' }
if (-not $theme.Contains('palette["TextBrush"]')) { $errors += 'ThemeService: selection foreground is not taken from the theme TextBrush (v0.51 Item 4)' }

# 2. DarkGridCell tints its own background on selection.
$cellIdx = $appx.IndexOf('x:Key="DarkGridCell"')
if ($cellIdx -lt 0) { $errors += 'App.xaml: DarkGridCell style missing' }
else {
  $cellBlock = $appx.Substring($cellIdx, [Math]::Min(2500, $appx.Length - $cellIdx))
  if ($cellBlock.IndexOf('<Trigger Property="IsSelected" Value="True"><Setter Property="Background" Value="{DynamicResource TintBgBrush}"/>') -lt 0) { $errors += 'App.xaml: DarkGridCell has no IsSelected Background trigger (v0.51 Item 4 — the cell paints its own blue)' }
}

# 3. The mockup keeps the cream selected row (skipped on CI — see header).
if (-not $mockupMissing) {
  if (-not $mockup.Contains('tbody tr.selected td{ background:#FFF7E8; }')) { $errors += 'Mockup: selected-row rule is not the cream #FFF7E8 (v0.51 Item 4 — mockup must stay equal to the live tool)' }
  if (-not $mockup.Contains('<tr class="selected"')) { $errors += 'Mockup: no selected row to show the rule on (v0.51 Item 4)' }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-selection-color NEGATIVE TEST FAILED: script passed on the pre-v0.51 pattern'; exit 1 }
  Write-Host "check-selection-color negative test OK (script correctly fails on the pre-v0.51 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-selection-color FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
if ($mockupMissing) { Write-Host 'check-selection-color OK (system selection brushes overridden theme-aware in ThemeService.Apply, DarkGridCell tints on IsSelected; mockup rules SKIPPED — mockup absent on this machine).' }
else { Write-Host 'check-selection-color OK (system selection brushes overridden theme-aware in ThemeService.Apply, DarkGridCell tints on IsSelected, mockup selected row cream #FFF7E8).' }
