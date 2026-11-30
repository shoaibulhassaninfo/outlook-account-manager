# Logs gate (v0.18 Item 4).
#
# Shoaib's 0.17 screenshot (Screenshot_2026-11-29_002547.png) showed the
# Dashboard "Automation Log" card growing with all 41+ entries and every
# row a single string cut at the right edge ("Outlc...", "Browse...").
# Root cause: DashLogsList had no MaxHeight, no scroll and no
# ItemTemplate — it rendered LogEntry.Display (one long string) via
# DisplayMemberPath, which can neither wrap nor ellipsise.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. DashLogsList is capped at MaxHeight="250" (~10 rows at the 12.5px
#     row height) and scrolls internally (VerticalScrollBarVisibility
#     Auto, Horizontal disabled).
#  2. DashLogsList has an ItemTemplate whose TextBlock binds Display with
#     TextTrimming="CharacterEllipsis" and a ToolTip bound to Display
#     (full text on hover).
#  3. No DashLogsList.DisplayMemberPath anywhere (the template takes over;
#     leaving it is dead config that hides the template).
#  4. MainWindow.xaml.cs subscribes to _logs.Entries.CollectionChanged and
#     calls ScrollLogListToNewest for BOTH lists on every new entry.
#  5. ScrollLogListToNewest exists with the at-bottom guard for the Logs
#     page (only follows when VerticalOffset is within 40px of the
#     bottom, so reading older rows is never yanked away) and the
#     dashboard feed always follows; plus an initial Loaded scroll
#     (history loads before binding, so the lists would otherwise open
#     on the oldest row). v0.29 (Item 8): the follow scrolls ONLY the
#     inner ScrollViewer (ScrollToVerticalOffset on the viewer found
#     by FindScrollViewer) — the old list.ScrollIntoView(last) bubbled
#     RequestBringIntoView to MainScrollViewer and moved the WHOLE
#     page down on Clear Logs, so ScrollIntoView is banned here
#     (check-clear-logs.ps1 pins the ban; this rule pins the
#     replacement).
#  6. LogsList keeps its wrapping message template (TextWrapping="Wrap"
#     on the message TextBlock) — regression pin for the Logs page.
#
# Negative test: run with -Negative to verify the script FAILS on the
# old patterns (MaxHeight gone, ellipsis gone, subscription gone).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Old patterns: no cap, no ellipsis, no auto-follow subscription.
  $mw = $mw -replace 'MaxHeight="250" ScrollViewer.VerticalScrollBarVisibility="Auto"', 'ScrollViewer.VerticalScrollBarVisibility="Auto"'
  $mw = $mw -replace 'TextTrimming="CharacterEllipsis" ToolTip="\{Binding Display, Mode=OneWay\}"', 'ToolTip="{Binding Display, Mode=OneWay}"'
  $cs = $cs -replace '_logs\.Entries\.CollectionChanged \+=', '_logs.Entries.CollectionChangedX +='
  # v0.29 (Item 8): the pre-fix follow — ScrollIntoView back in
  # place of the inner-only scroll (trips the replacement pin).
  $cs = $cs.Replace('sv.ScrollToVerticalOffset(sv.ScrollableHeight);', 'list.ScrollIntoView(list.Items[list.Items.Count - 1]);')
}

# The dashboard list block (DashLogsList ... </ListBox>).
$dashStart = $mw.IndexOf('x:Name="DashLogsList"')
$dashEnd = $mw.IndexOf('</ListBox>', $dashStart)
if ($dashStart -lt 0 -or $dashEnd -lt 0) { $errors += 'DashLogsList block not found' }
else {
  $dash = $mw.Substring($dashStart, $dashEnd - $dashStart)
  if ($dash -notmatch 'MaxHeight="250"') { $errors += 'DashLogsList has no MaxHeight="250" cap (~10 rows)' }
  if ($dash -notmatch 'ScrollViewer\.VerticalScrollBarVisibility="Auto"') { $errors += 'DashLogsList has no vertical ScrollViewer' }
  if ($dash -notmatch 'ScrollViewer\.HorizontalScrollBarVisibility="Disabled"') { $errors += 'DashLogsList horizontal scroll is not disabled (rows could scroll sideways instead of ellipsising)' }
  if ($dash -notmatch 'Text="\{Binding Display, Mode=OneWay\}" TextTrimming="CharacterEllipsis"') { $errors += 'DashLogsList rows do not ellipsise the Display text' }
  if ($dash -notmatch 'ToolTip="\{Binding Display, Mode=OneWay\}"') { $errors += 'DashLogsList rows have no full-text ToolTip' }
}

if ($mw -match 'DashLogsList\.DisplayMemberPath' -or $cs -match 'DashLogsList\.DisplayMemberPath') {
  $errors += 'DashLogsList.DisplayMemberPath is still set (dead config — the ItemTemplate takes over)'
}

if ($cs -notmatch '_logs\.Entries\.CollectionChanged \+=') { $errors += 'No CollectionChanged subscription on _logs.Entries (no auto-follow on new rows)' }
if ($cs -notmatch 'ScrollLogListToNewest\(DashLogsList, always: true\)') { $errors += 'Dashboard feed does not always follow new rows' }
if ($cs -notmatch 'ScrollLogListToNewest\(LogsList, always: false\)') { $errors += 'Logs page does not follow new rows with the at-bottom guard' }
if ($cs -notmatch 'DispatcherPriority\.Loaded') { $errors += 'No initial Loaded scroll (history loads before binding — lists would open on the oldest row)' }
if ($cs -notmatch 'sv\.ScrollableHeight - 40') { $errors += 'ScrollLogListToNewest has no at-bottom guard (ScrollableHeight - 40)' }
if ($cs -notmatch 'sv\.ScrollToVerticalOffset\(sv\.ScrollableHeight\)') { $errors += 'ScrollLogListToNewest does not scroll the inner ScrollViewer to the bottom (v0.29 Item 8: ScrollIntoView was the Clear-Logs page-jump bug — see check-clear-logs.ps1)' }

$logsStart = $mw.IndexOf('x:Name="LogsList"')
$logsEnd = $mw.IndexOf('</ListBox>', $logsStart)
if ($logsStart -lt 0 -or $logsEnd -lt 0) { $errors += 'LogsList block not found' }
else {
  $logs = $mw.Substring($logsStart, $logsEnd - $logsStart)
  if ($logs -notmatch 'Text="\{Binding Message, Mode=OneWay\}" TextWrapping="Wrap"') { $errors += 'LogsList message no longer wraps (regression)' }
}

if ($errors.Count -gt 0) {
  Write-Host "check-logs FAILED:"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-logs OK'
exit 0
