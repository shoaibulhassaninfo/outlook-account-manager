# v0.48 (item 2) — the FULL Open button + FULL chevron are visible, vertically
# centered, on Dashboard AND Account Manager, both themes; no horizontal
# scrollbar when the columns fit.
#
# Why (pixel-measured from his live 0.47 screenshot image-fd38b886.png,
# 1053x454 — NOT guessed): row pitch 40px, orange button bands y=199-215
# (17px of a 28px button, top ~60%, "Open" text half-sliced), chevron NOT
# visible at all. ROOT CAUSE: global DataGrid RowHeight="40" + DarkGridCell
# Padding="10,11" (22px vertical inset) -> only 40-22 = 18px of content
# height for a 28px button/chevron. The v0.47 column math (762 <= 767) was
# ALSO wrong: it measured only the table's minimum column total, never the
# row-height slot.
#
# Fix: RowHeight 40 -> 52 (slot 52-22 = 30 >= 28, 1px breathing room each
# side; mockup row pitch ~51). Action column 120 -> 128 on BOTH grids
# (Urdu split "Kholein" 43.7px + 28px chevron + 6px gap + 20px cell pad =
# 103.7 x1.04 + 20 = ~127.8). The Manager grid had NO chevron at all —
# it gets the Dashboard split. FLAT PILL (v0.49 item 1 — his 08:43 EST
# order, FINAL: the v0.47 orange gradient is GONE; Open buttons are the
# mockup flat pills again, exactly per .open-btn CSS, via the theme-aware
# OpenBtn*Brush tokens); the HTML mockup is reverted to the flat pill too.
#
# The measured JS test runs here (not in -Negative mode: it reads the
# files, and the Negative reversions below are in-memory only).
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.48 pattern (RowHeight 40, Action 120/90, Manager lone button,
# Status 108, flat Open buttons).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')

if ($Negative) {
  # Simulate the pre-v0.48 (v0.47) pattern (in-memory only; tree untouched).
  # (a) RowHeight back to 40 (the clip: slot 40-22 = 18px).
  $app = $app.Replace('Property="RowHeight" Value="52"', 'Property="RowHeight" Value="40"')
  # (b) Action columns back to the clipping widths (Dashboard 120, Manager 90).
  $mw = $mw.Replace('Header="{DynamicResource Dash_ColAction}" Width="128"', 'Header="{DynamicResource Dash_ColAction}" Width="120"')
  # (c) Dashboard columns back to the v0.47 widths.
  $mw = $mw.Replace('Binding="{Binding Id}" Width="32"', 'Binding="{Binding Id}" Width="36"')
  $mw = $mw.Replace('MinWidth="115"', 'MinWidth="118"')
  $mw = $mw.Replace('MinWidth="207"', 'MinWidth="215"')
  $mw = $mw.Replace('Header="{DynamicResource Col_Status}" Width="118"', 'Header="{DynamicResource Col_Status}" Width="108"')
  # (d) Manager chevron gone (lone button again).
  $mw = $mw.Replace('<Button Margin="6,0,0,0" Style="{StaticResource TableOpenChevronButton}" Click="MgrRowMenuBtn_Click">', '<Button Margin="6,0,0,0" Style="{StaticResource TableOpenChevronButton}" Click="MgrRowMenuBtn_Click" Visibility="Collapsed">')
  # (e) Orange gradient back (the v0.48 pattern his 08:43 EST order reverted).
  # Inject the v0.48 orange gradient into the Open styles (the old
  # pattern his 08:43 EST order reverted) — targeted at the style
  # blocks, not the whole file (PrimaryButton legitimately uses it).
  foreach ($key in 'TableOpenButton', 'TableOpenChevronButton') {
    $oStart = $app.IndexOf("x:Key=`"$key`"")
    $oEnd = $app.IndexOf('</Style>', $oStart)
    $oBlock = $app.Substring($oStart, $oEnd - $oStart)
    $oBlock = $oBlock.Replace('Background" Value="{DynamicResource OpenBtnBgBrush}"', 'Background" Value="{StaticResource PrimaryGradientBrush}"')
    $oBlock = $oBlock.Replace('BorderBrush" Value="{DynamicResource OpenBtnBorderBrush}"', 'BorderBrush" Value="#B34F0C"')
    $oBlock = $oBlock.Replace('Foreground" Value="{DynamicResource OpenBtnFgBrush}"', 'Foreground" Value="#FFFFFF"')
    $oBlock = $oBlock.Replace('Background" Value="{DynamicResource OpenBtnHoverBrush}"', 'Background" Value="{StaticResource PrimaryHoverGradientBrush}"')
    $app = $app.Substring(0, $oStart) + $oBlock + $app.Substring($oEnd)
  }
  # (f) Chevron 28 -> 34 (joined shape again).
  $app = $app.Replace('<Setter Property="Width" Value="28"/>', '<Setter Property="Width" Value="34"/>')
}

# 1. Row height fits the button (the root cause).
$gridStart = $app.IndexOf('<Style TargetType="DataGrid">')
if ($gridStart -lt 0) { $errors += 'App.xaml : global DataGrid style missing (v0.48 item 2)' }
else {
  $gridEnd = $app.IndexOf('</Style>', $gridStart)
  $grid = $app.Substring($gridStart, $gridEnd - $gridStart)
  if (-not $grid.Contains('Property="RowHeight" Value="52"')) { $errors += 'DataGrid RowHeight must be 52 (v0.48 item 2 — 40 gave an 18px slot for a 28px button, clipped live to ~17px)' }
}
$cellStart = $app.IndexOf('x:Key="DarkGridCell"')
if ($cellStart -lt 0) { $errors += 'App.xaml : DarkGridCell missing (v0.48 item 2)' }
else {
  $cellEnd = $app.IndexOf('</Style>', $cellStart)
  $cell = $app.Substring($cellStart, $cellEnd - $cellStart)
  if (-not $cell.Contains('Property="Padding" Value="10,11"')) { $errors += 'DarkGridCell Padding must stay 10,11 (the slot math 52-22=30 assumes it) (v0.48 item 2)' }
}

# 2. Button + chevron sizes.
$openStart = $app.IndexOf('x:Key="TableOpenButton"')
if ($openStart -lt 0) { $errors += 'TableOpenButton missing (v0.48 item 2)' }
else {
  $openEnd = $app.IndexOf('</Style>', $openStart)
  $open = $app.Substring($openStart, $openEnd - $openStart)
  if (-not $open.Contains('Property="MinHeight" Value="28"')) { $errors += 'TableOpenButton MinHeight must be 28 (v0.48 item 2)' }
  if (-not $open.Contains('Property="Padding" Value="12,4"')) { $errors += 'TableOpenButton Padding must be 12,4 (v0.48 item 2)' }
  if (-not $open.Contains('Background" Value="{DynamicResource OpenBtnBgBrush}"')) { $errors += 'TableOpenButton Background must be OpenBtnBgBrush (flat pill, v0.49 item 1)' }
  if (-not $open.Contains('Foreground" Value="{DynamicResource OpenBtnFgBrush}"')) { $errors += 'TableOpenButton text must be OpenBtnFgBrush (flat pill, v0.49 item 1)' }
  if (-not $open.Contains('BorderBrush" Value="{DynamicResource OpenBtnBorderBrush}"')) { $errors += 'TableOpenButton border must be OpenBtnBorderBrush (flat pill, v0.49 item 1)' }
  if (-not $open.Contains('Background" Value="{DynamicResource OpenBtnHoverBrush}"')) { $errors += 'TableOpenButton hover must be OpenBtnHoverBrush (flat pill, v0.49 item 1)' }
}
$splitStart = $app.IndexOf('x:Key="TableOpenSplitButton"')
if ($splitStart -lt 0) { $errors += 'TableOpenSplitButton missing (v0.48 item 2)' }
elseif (-not $app.Substring($splitStart, 300).Contains('BasedOn="{StaticResource TableOpenButton}"')) { $errors += 'TableOpenSplitButton must inherit TableOpenButton (MinHeight 28 + Padding 12,4 via BasedOn) (v0.48 item 2)' }
$chevStart = $app.IndexOf('x:Key="TableOpenChevronButton"')
if ($chevStart -lt 0) { $errors += 'TableOpenChevronButton missing (v0.48 item 2)' }
else {
  $chevEnd = $app.IndexOf('</Style>', $chevStart)
  $chev = $app.Substring($chevStart, $chevEnd - $chevStart)
  if (-not $chev.Contains('Property="Width" Value="28"')) { $errors += 'TableOpenChevronButton Width must be 28 (v0.48 item 2)' }
  if (-not $chev.Contains('Background" Value="{DynamicResource OpenBtnBgBrush}"')) { $errors += 'TableOpenChevronButton background must be OpenBtnBgBrush (same flat pill as Open, v0.49 item 1)' }
  if (-not $chev.Contains('BorderBrush" Value="{DynamicResource OpenBtnBorderBrush}"')) { $errors += 'TableOpenChevronButton border must be OpenBtnBorderBrush (v0.49 item 1)' }
  if (-not $chev.Contains('Foreground" Value="{DynamicResource OpenBtnFgBrush}"')) { $errors += 'TableOpenChevronButton glyph must be OpenBtnFgBrush (v0.49 item 1)' }
}

# 3. Both grids: Action 128 + split + chevron + 6px gap.
$actionCount = ([regex]::Matches($mw, [regex]::Escape('Header="{DynamicResource Dash_ColAction}" Width="128"'))).Count
if ($actionCount -ne 2) { $errors += "Dashboard AND Manager Action columns must both be Width 128 — got $actionCount (v0.48 item 2 — Urdu split needs ~127.8)" }
$gapCount = ([regex]::Matches($mw, [regex]::Escape('Margin="6,0,0,0" Style="{StaticResource TableOpenChevronButton}"'))).Count
if ($gapCount -ne 2) { $errors += "Both grids must have the chevron with a 6px gap — got $gapCount (v0.48 item 2)" }
if (-not $mw.Contains('Click="MgrRowMenuBtn_Click"')) { $errors += 'Manager chevron must wire MgrRowMenuBtn_Click (v0.48 item 2 — the handler existed in code-behind)' }
$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
if (-not $cs.Contains('void MgrRowMenuBtn_Click')) { $errors += 'MainWindow.xaml.cs must define MgrRowMenuBtn_Click (v0.48 item 2 — the Manager chevron wires it; check-xaml also enforces this)' }
if (-not $mw.Contains('Click="DashRowMenuBtn_Click"')) { $errors += 'Dashboard chevron must wire DashRowMenuBtn_Click (v0.48 item 2)' }

# 4. Dashboard columns: # 32 / Client 115 / Email 207 / Status 118 / Last Login 165.
if (-not $mw.Contains('Binding="{Binding Id}" Width="32"')) { $errors += 'Dashboard # column must be Width 32 (v0.48 item 2)' }
if (-not $mw.Contains('MinWidth="115"')) { $errors += 'Dashboard Client column must be MinWidth 115 (v0.48 item 2)' }
if (-not $mw.Contains('MinWidth="207"')) { $errors += 'Dashboard Email column must be MinWidth 207 (v0.48 item 2)' }
if (-not $mw.Contains('Header="{DynamicResource Col_Status}" Width="118"')) { $errors += 'Dashboard Status column must be Width 118 (v0.48 item 2 — v0.47 108 clipped the "Login Required" pill)' }
if (-not $mw.Contains('MinWidth="165"')) { $errors += 'Last Login columns must stay MinWidth 165 (v0.46 item 3 — do not regress) (v0.48 item 2)' }

# The measured JS test runs here (not in -Negative mode: it reads the
# files, and the Negative reversions above are in-memory only).
if (-not $Negative) {
  $tp = Join-Path $Root 'scripts/test-v048-open-buttons.js'
  if (-not (Test-Path $tp)) { $errors += 'scripts/test-v048-open-buttons.js missing' }
  else {
    & node $tp
    if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-v048-open-buttons.js FAILED (see output above)' }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-open-buttons-visible NEGATIVE TEST FAILED: script passed on the old (pre-v0.48) pattern'; exit 1 }
  Write-Host "check-open-buttons-visible negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) { $errors | ForEach-Object { Write-Host "FAIL: $_" }; exit 1 }
Write-Host 'check-open-buttons-visible OK (RowHeight 52, slot 30 >= 28, Action 128 on both grids, split + chevron + 6px gap, FLAT-PILL Open (v0.49 item 1), columns 765 <= 767 / 973 <= 1019).'
