# Search/query scroll audit (v0.29, Item 6, part of the local-first
# gate). Catches regressions in the account-list filtering at build
# time instead of on the user's PC. Verified trace (0.29 tree):
#   - SearchBox (Accounts page) + DashSearchBox (Dashboard) fired
#     TextChanged -> ApplyFilter() on EVERY keystroke, and
#     ApplyFilter() replaced BOTH grids' ItemsSource with a fresh
#     list each time — the grids rebuilt, their scroll reset, and
#     MainScrollViewer snapped back to the top while the user was
#     typing. Scroll position was never saved or restored anywhere.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. The grids filter IN PLACE: two ICollectionViews (one per grid,
#     each its own CollectionViewSource over _accounts) with the
#     AccountFilter predicate; the ItemsSource is set ONCE in
#     BindAccountGrids (called from the constructor) and never
#     replaced — no `ItemsSource = result` anywhere in the file.
#  2. ApplyFilter refreshes the views (Refresh, not re-assign) and
#     saves + restores MainScrollViewer.VerticalOffset around the
#     refresh (restored after layout settles, clamped by the scroll
#     viewer itself when the filtered list is shorter).
#  3. Sort is view-based (ApplyAccountSort with SortDescriptions —
#     Name A-Z, Last Login desc, Status, Date Added desc — the same
#     order as the old LINQ sorts).
#  4. The filter predicate keeps the old semantics (query over
#     ClientName + AccountName + Email, status combo, browser combo).
#  5. Typing is debounced (~250 ms DispatcherTimer via
#     ScheduleFilterRefresh): SearchBox + DashSearchBox schedule,
#     they never call ApplyFilter() directly on a keystroke; the
#     filter PILL handler still applies immediately (a deliberate
#     selection gets immediate feedback; v0.42 — FilterCombo is
#     pills now).
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - ItemsSource replaced per keystroke, no debounce.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Simulate the pre-0.29 pattern: ItemsSource replaced with a fresh
  # list, and the search box calls ApplyFilter() on every keystroke.
  $mw = $mw + "`n// _neg: DashboardGrid.ItemsSource = result; AccountsGrid.ItemsSource = result;`n"
  $mw = $mw.Replace('SearchBox_TextChanged(object s, TextChangedEventArgs e) { if (!_initialized) return; ScheduleFilterRefresh(); }', 'SearchBox_TextChanged(object s, TextChangedEventArgs e) { if (!_initialized) return; ApplyFilter(); }')
  $mw = $mw.Replace('TimeSpan.FromMilliseconds(250)', 'TimeSpan.FromMilliseconds(0)')
}

# 1. In-place views: two CollectionViewSources over _accounts, one
# per grid, Filter = AccountFilter, ItemsSource set once.
if (-not $mw.Contains('new CollectionViewSource { Source = _accounts }.View')) { $errors += 'MainWindow: no CollectionViewSource views over _accounts (grids do not filter in place)' }
if (($mw.Split('new CollectionViewSource { Source = _accounts }.View').Count - 1) -ne 2) { $errors += 'MainWindow: expected exactly 2 CollectionViewSource views over _accounts (one per grid)' }
if (-not $mw.Contains('_dashboardAccountsView.Filter = AccountFilter;')) { $errors += 'MainWindow: dashboard view has no AccountFilter predicate' }
if (-not $mw.Contains('_accountsView.Filter = AccountFilter;')) { $errors += 'MainWindow: accounts view has no AccountFilter predicate' }
if (-not $mw.Contains('DashboardGrid.ItemsSource = _dashboardAccountsView;')) { $errors += 'MainWindow: DashboardGrid is not bound to its view (BindAccountGrids)' }
if (-not $mw.Contains('AccountsGrid.ItemsSource = _accountsView;')) { $errors += 'MainWindow: AccountsGrid is not bound to its view (BindAccountGrids)' }
if ($mw.Contains('DashboardGrid.ItemsSource = result;') -or $mw.Contains('AccountsGrid.ItemsSource = result;')) { $errors += 'MainWindow: ApplyFilter still replaces a grid ItemsSource with a fresh list (the page-jump regression)' }
if (-not $mw.Contains('SafeStartupStep("BindAccountGrids", BindAccountGrids);')) { $errors += 'MainWindow: BindAccountGrids is not called from the constructor' }

# 2. ApplyFilter refreshes the views and preserves the page offset.
if (-not $mw.Contains('_dashboardAccountsView.Refresh();')) { $errors += 'MainWindow: ApplyFilter does not refresh the dashboard view' }
if (-not $mw.Contains('_accountsView.Refresh();')) { $errors += 'MainWindow: ApplyFilter does not refresh the accounts view' }
if (-not $mw.Contains('var offset = MainScrollViewer?.VerticalOffset ?? 0;')) { $errors += 'MainWindow: ApplyFilter does not save MainScrollViewer.VerticalOffset before the refresh' }
if (-not $mw.Contains('MainScrollViewer?.ScrollToVerticalOffset(offset);')) { $errors += 'MainWindow: ApplyFilter does not restore MainScrollViewer.VerticalOffset after the refresh' }

# 3. Sort is view-based with the same four orders.
if (-not $mw.Contains('private void ApplyAccountSort()')) { $errors += 'MainWindow: ApplyAccountSort missing (sort is not view-based)' }
foreach ($sort in 'nameof(Account.LastAccessed), ListSortDirection.Descending', 'nameof(Account.Status), ListSortDirection.Ascending', 'nameof(Account.CreatedAt), ListSortDirection.Descending', 'nameof(Account.ClientName), ListSortDirection.Ascending') {
  if (-not $mw.Contains($sort)) { $errors += "MainWindow: SortDescription missing: $sort" }
}

# 4. The filter predicate keeps the old semantics.
if (-not $mw.Contains('private bool AccountFilter(object item)')) { $errors += 'MainWindow: AccountFilter predicate missing' }
foreach ($sem in '(a.ClientName + " " + a.AccountName + " " + a.Email).ToLowerInvariant().Contains(q)', 'a.Status != LoginStatus.Active', 'a.Status != LoginStatus.LoginRequired', 'a.Browser != "Chrome"', 'a.Browser != "BuiltIn"') {
  if (-not $mw.Contains($sem)) { $errors += "MainWindow: AccountFilter lost the old semantics: $sem" }
}

# 5. Typing is debounced; pills still apply immediately.
# v0.42: FilterCombo is GONE (4 MgrPill* filter pills) — the
# immediate-apply pin moves to MgrPill_Click (Tag -> index +
# SetManagerPillVisuals + ApplyFilter, no debounce).
if (-not $mw.Contains('TimeSpan.FromMilliseconds(250)')) { $errors += 'MainWindow: filter debounce is not ~250 ms' }
if (-not $mw.Contains('private void ScheduleFilterRefresh()')) { $errors += 'MainWindow: ScheduleFilterRefresh missing (no debounce)' }
if (-not $mw.Contains('SearchBox_TextChanged(object s, TextChangedEventArgs e) { if (!_initialized) return; ScheduleFilterRefresh(); }')) { $errors += 'MainWindow: SearchBox_TextChanged still calls ApplyFilter() on every keystroke (no debounce)' }
if (-not $mw.Contains('so schedule here too; a restart is harmless.')) { $errors += 'MainWindow: DashSearchBox_TextChanged does not schedule a debounced refresh (falls back to an immediate ApplyFilter on the dashboard search box)' }
if (-not $mw.Contains('private void MgrPill_Click(object s, RoutedEventArgs e)')) { $errors += 'MainWindow: MgrPill_Click missing (v0.42 — filter pills must apply immediately, no debounce)' }
if (-not $mw.Contains('_managerFilterIndex = idx;')) { $errors += 'MainWindow: MgrPill_Click does not store the pill Tag index' }
if ($mw.Contains('private void FilterCombo_Changed(')) { $errors += 'MainWindow: FilterCombo_Changed must be gone in v0.42 (replaced by MgrPill_Click)' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-search-scroll NEGATIVE TEST FAILED: script passed on the old (pre-0.29) pattern'; exit 1 }
  Write-Host "check-search-scroll negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-search-scroll FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-search-scroll OK (in-place ICollectionView filter + sort per grid, ItemsSource set once, offset save/restore around refresh, ~250 ms debounce on typing, combos apply immediately).'
