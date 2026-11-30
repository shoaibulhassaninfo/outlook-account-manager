# Clear Logs scroll audit (v0.29, Item 8, part of the local-first
# gate). Catches regressions in the log-list follow at build time
# instead of on the user's PC. Verified trace (0.29 tree):
#   - ClearLogsBtn_Click prunes + reloads + logs ONE new entry
#     ("Log history cleared by user.").
#   - The CollectionChanged follow (BindLogLists) ran
#     ScrollLogListToNewest(LogsList, always: false) for that entry.
#     With 1 item ScrollableHeight ~0, the "near bottom" check
#     (VerticalOffset < ScrollableHeight - 40) trivially passed, and
#     list.ScrollIntoView(last) bubbled RequestBringIntoView to
#     MainScrollViewer — the WHOLE page scrolled down.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. ScrollLogListToNewest scrolls ONLY the list's own ScrollViewer
#     (ScrollToVerticalOffset on the inner viewer) — ScrollIntoView
#     is gone (it is what bubbled to the page).
#  2. A list with 0-1 items is never followed (nothing to follow to).
#  3. Clear Logs suppresses the follow for the one entry it adds:
#     the flag is set in ClearLogsBtn_Click before the Log call and
#     the CollectionChanged handler clears it when the Add arrives
#     (a Reset from the clear itself must not consume it).
#  4. ClearLogsBtn_Click saves + restores MainScrollViewer.
#     VerticalOffset around the clear (restored after layout).
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - ScrollIntoView back, 1-item follow back, flag gone.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Simulate the pre-0.29 pattern: ScrollIntoView back, the 1-item
  # follow back, the suppress flag gone.
  $mw = $mw.Replace('sv.ScrollToVerticalOffset(sv.ScrollableHeight);', 'list.ScrollIntoView(list.Items[list.Items.Count - 1]);')
  $mw = $mw.Replace('list.Items.Count <= 1', 'list.Items.Count == 0')
  $mw = $mw.Replace('_suppressLogFollowOnce = true;', '')
}

# 1. Inner-only scroll; ScrollIntoView is gone.
if (-not $mw.Contains('sv.ScrollToVerticalOffset(sv.ScrollableHeight);')) { $errors += 'MainWindow: ScrollLogListToNewest does not scroll the inner ScrollViewer (inner-only follow lost)' }
if ($mw.Contains('list.ScrollIntoView(')) { $errors += 'MainWindow: ScrollLogListToNewest still calls list.ScrollIntoView (it bubbles RequestBringIntoView to MainScrollViewer and moves the whole page)' }

# 2. 0-1 items are never followed.
if (-not $mw.Contains('list.Items.Count <= 1')) { $errors += 'MainWindow: ScrollLogListToNewest still follows a 1-item list (the clear-entry follow that moved the page)' }

# 3. Clear suppress flag: field + set before the Log call + handler clears it on Add.
if (-not $mw.Contains('private bool _suppressLogFollowOnce;')) { $errors += 'MainWindow: _suppressLogFollowOnce field missing (clear-entry follow cannot be suppressed)' }
if (-not $mw.Contains('_suppressLogFollowOnce = true;')) { $errors += 'MainWindow: ClearLogsBtn_Click does not set the suppress flag before the Log call' }
if (-not $mw.Contains('NotifyCollectionChangedAction.Add && _suppressLogFollowOnce')) { $errors += 'MainWindow: CollectionChanged handler does not honour + clear the suppress flag on Add' }

# 4. Offset save/restore around the clear.
if (-not $mw.Contains('var offset = MainScrollViewer?.VerticalOffset ?? 0;')) { $errors += 'MainWindow: ClearLogsBtn_Click does not save MainScrollViewer.VerticalOffset' }
if (-not $mw.Contains('MainScrollViewer?.ScrollToVerticalOffset(offset);')) { $errors += 'MainWindow: ClearLogsBtn_Click does not restore MainScrollViewer.VerticalOffset' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-clear-logs NEGATIVE TEST FAILED: script passed on the old (pre-0.29) pattern'; exit 1 }
  Write-Host "check-clear-logs negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-clear-logs FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-clear-logs OK (inner-only log follow + 1-item skip + clear suppress flag + offset save/restore).'
