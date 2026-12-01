# Dashboard gap gate (v0.42 — Shoaib's screenshot image-3d0c9e31,
# 2026-12-01: the bottom cards — Quick Create / Export Account
# Details / Automation Log — sat far below the accounts table and
# the Open/Add/Create buttons, with a big empty beige gap between
# them).
#
# ROOT CAUSE (code, verified): the middle Grid row's height was
# driven by the Quick Access card (~580px: 2x148px tiles + tip +
# Resource Monitor) while the accounts table card was only ~300px
# AND pinned VerticalAlignment="Top" (v0.29 Item 9) — ~280px of
# empty beige sat under the table before the bottom row.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. The table card STRETCHES: its Border (Grid.Column="0" of the
#     middle Grid) has NO VerticalAlignment="Top".
#  2. The table card's inner layout is a Grid with rows
#     Auto / * / Auto — header Row 0, the DataGrid's Border Row 1
#     (the * row, so the grid fills the middle), the buttons Row 2
#     (pinned at the card bottom).
#  3. The bottom-row cards (Quick Create / Export / Automation Log)
#     have NO VerticalAlignment="Top" — the row is equal-height
#     (HTML .columns align-items:stretch).
#  4. Nothing was removed to "fix" the gap: the table card still
#     holds DashboardGrid + the Open/Add/Create buttons, the Quick
#     Access card still holds its 4 tiles + tip + Resource Monitor,
#     and the bottom row still holds Quick Create + Export + Log
#     (incl. the "Open Logs" button).
#  5. The Quick Access card keeps VerticalAlignment="Top" BY DESIGN
#     (v0.29: it is the height driver of the middle row; stretching
#     it would leave a big empty interior inside the card itself).
#
# Negative test: run with -Negative. It mutates an in-memory copy
# (VerticalAlignment="Top" back on the table card, the * row back
# to Auto) and expects the gate to catch both (>= 2 errors).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')

function Test-DashboardGap([string]$xaml) {
  $errs = @()

  # The middle Grid: table card (Column 0) + Quick Access (Column 1).
  $midStart = $xaml.IndexOf('<!-- Accounts table + Quick Access (HTML layout-main) -->')
  $midEnd = $xaml.IndexOf('<!-- Bottom row: Create / Export / Log (HTML layout-bottom) -->', $midStart)
  if ($midStart -lt 0 -or $midEnd -le $midStart) { $errs += 'Dashboard: middle Grid (table + Quick Access) not found — the section markers moved'; return $errs }
  $mid = $xaml.Substring($midStart, $midEnd - $midStart)

  # 1. Table card stretches (no VerticalAlignment="Top" on its Border).
  $tableStart = $mid.IndexOf('<Border Grid.Column="0" Style="{StaticResource CardBorderStyle}"')
  if ($tableStart -lt 0) { $errs += 'Dashboard: table card Border not found in the middle Grid' }
  else {
    $tableOpen = $mid.Substring($tableStart, $mid.IndexOf('>', $tableStart) - $tableStart)
    if ($tableOpen -match 'VerticalAlignment="Top"') { $errs += 'Dashboard: table card still has VerticalAlignment="Top" — the ~280px beige gap under the table is back (v0.42 fix)' }
  }

  # 2. Inner Grid rows Auto / * / Auto; DataGrid Border in the * row.
  if ($mid -notmatch '<Grid\.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="\*"/><RowDefinition Height="Auto"/></Grid\.RowDefinitions>') {
    $errs += 'Dashboard: table card inner Grid must be rows Auto / * / Auto (the DataGrid fills the middle, buttons pinned at the bottom) — v0.42 fix'
  }
  if ($mid -notmatch '<Border Grid\.Row="1" CornerRadius="10"') { $errs += 'Dashboard: the DataGrid Border must sit in Grid.Row="1" (the * row) — v0.42 fix' }
  if ($mid -notmatch '<Grid Grid\.Row="2" Margin="0,14,0,0">') { $errs += 'Dashboard: the Open/Add/Create buttons must sit in Grid.Row="2" (pinned at the card bottom) — v0.42 fix' }

  # 4. Nothing removed: table + buttons + QA tiles + bottom cards.
  foreach ($n in 'DashboardGrid', 'DashOpenSelectedBtn_Click', 'DashAddBtn_Click', 'DashCreateBtn_Click',
              'TileInstalledBtn_Click', 'TileBuiltInBtn_Click', 'TileMobileTabBtn_Click', 'TileBackgroundBtn_Click',
              'DashCrStartBtn_Click', 'DashExportBtn_Click', 'DashOpenLogsBtn_Click', 'CpuBar', 'RamBar') {
    if ($xaml -notmatch [regex]::Escape($n)) { $errs += "Dashboard: $n is gone — the gap fix must not remove content" }
  }

  # 3. Bottom-row cards stretch (no VerticalAlignment="Top" on any).
  $botStart = $xaml.IndexOf('<!-- Bottom row: Create / Export / Log (HTML layout-bottom) -->')
  $botEnd = $xaml.IndexOf('<!-- 2. ACCOUNT MANAGER -->', $botStart)
  if ($botStart -lt 0 -or $botEnd -le $botStart) { $errs += 'Dashboard: bottom row not found — the section markers moved'; return $errs }
  $bot = $xaml.Substring($botStart, $botEnd - $botStart)
  $cards = [regex]::Matches($bot, '<Border Grid\.Column="[012]"[^>]*>')
  if ($cards.Count -ne 3) { $errs += "Dashboard: expected 3 bottom-row cards, found $($cards.Count)" }
  foreach ($c in $cards) {
    if ($c.Value -match 'VerticalAlignment="Top"') { $errs += 'Dashboard: a bottom-row card still has VerticalAlignment="Top" — the row must be equal-height (HTML align-items:stretch, v0.42)' }
  }

  # 5. Quick Access keeps VerticalAlignment="Top" by design (it is the
  # height driver; stretching it would hollow out the card itself).
  if ($mid -notmatch '<Border VerticalAlignment="Top" Grid.Column="1" Style="\{StaticResource CardBorderStyle\}"') {
    $errs += 'Dashboard: Quick Access card lost its VerticalAlignment="Top" — it is the middle-row height driver by design (v0.29), do not stretch it'
  }
  return $errs
}

if ($Negative) {
  $mwNeg = $mw -replace '<Border Grid.Column="0" Style="\{StaticResource CardBorderStyle\}" Margin="0,0,7,0">',
    '<Border Grid.Column="0" Style="{StaticResource CardBorderStyle}" Margin="0,0,7,0" VerticalAlignment="Top">'
  $mwNeg = $mwNeg -replace '<Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="\*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>',
    '<Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>'
  $negErrors = Test-DashboardGap $mwNeg
  if ($negErrors.Count -ge 2) {
    Write-Host "check-dashboard-gap NEGATIVE OK: gate caught $($negErrors.Count) errors on bad input (table card Top-aligned again, * row back to Auto)."
    exit 0
  }
  Write-Host "check-dashboard-gap NEGATIVE FAILED: gate caught only $($negErrors.Count) errors on bad input (expected >= 2):"
  $negErrors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}

$errors = Test-DashboardGap $mw

if ($errors.Count -gt 0) {
  Write-Host "check-dashboard-gap FAILED:"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-dashboard-gap OK (table card stretches + inner Grid Auto/* /Auto with the DataGrid filling the middle + bottom row equal-height + all cards/content intact + Quick Access stays Top by design)."
