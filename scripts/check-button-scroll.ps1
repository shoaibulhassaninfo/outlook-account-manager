# Button-click scroll audit (v0.29, Item 10 — GENERAL RULE, part of
# the local-first gate). Catches regressions at build time instead of
# on the user's PC. Verified trace (0.29 tree):
#   - SaveSettingsBtn_Click did _settings.Save() -> create forms sync
#     -> ApplyUpdateTimerInterval() -> LanguageService.Apply (a full
#     DynamicResource reload: the whole visual tree re-evaluates, the
#     layout pass re-measures, MainScrollViewer offset resets to the
#     top) -> LoadBrowserOptions() (another page re-bound) ->
#     DialogService.Toast -> _logs.Log (log auto-follow). The button's
#     own work was fine; the reload/re-bind/toast/follow steps after
#     it moved the page up. Same class on every page (Items 6 + 8 were
#     two instances of it: search typing, Clear Logs).
#
# The fix has two layers, both pinned here:
#  Layer A — the reload METHODS preserve the offset themselves
#    (LoadSettingsIntoUi, LoadBrowserOptions, LoadAccounts,
#    RefreshBrowsers), so every caller — present or future — is
#    covered.
#  Layer B — every same-page button handler that reloads, re-binds,
#    toasts, dialogs or follows wraps itself in a ScrollGuard
#    (offset saved at entry, restored after the handler finishes and
#    layout settles). `using var` disposes at the end of the handler,
#    including after awaits in async handlers and on early returns.
#  Navigation handlers (ShowPage/ShowSettingsTab) are DELIBERATELY
#  unguarded: switching pages/tabs starts at the top by design.
#  ClearLogsBtn_Click is unguarded too — it has its OWN Item 8
#  mechanism (suppress flag + offset save/restore, check-clear-logs).
#  The filter/sort combos + select-all checks are covered by Item 6
#  (in-place views, check-search-scroll), not by the guard.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. ScrollGuard exists: saves MainScrollViewer.VerticalOffset at
#     entry, restores via Dispatcher BeginInvoke at Loaded priority.
#  2. Layer A: all four reload methods contain the guard.
#  3. Layer B: every listed same-page handler contains the guard
#     (per-button checklist below — Settings, Browser Options,
#     Accounts, Create/Bulk, Multi-Window, Export, Logs, Dashboard).
#  4. Navigation handlers contain NO guard (a guard there would
#     fight the deliberate scroll-to-top on a page switch).
# Negative test: run with -Negative to verify the script FAILS when
# the guards are stripped and a navigation handler is guarded.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mwPath = Join-Path $src 'MainWindow.xaml.cs'
$mw = Get-Content -Raw $mwPath
$lines = Get-Content $mwPath

# Returns $true when the method's OWN body (definition line up to
# the next method definition) contains the guard, $false when it
# does not, $null when the method is not found at all.
function Test-Guarded($name) {
  for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match "^\s*private (async )?void $name\(") {
      for ($j = $i + 1; $j -lt $lines.Count; $j++) {
        if ($lines[$j] -match '^\s*(private|public|internal|protected)\s') { return $false }
        if ($lines[$j] -match '_scrollGuard = new ScrollGuard\(this\)') { return $true }
      }
      return $false
    }
  }
  return $null
}

if ($Negative) {
  # Simulate the pre-0.29 pattern: all guards stripped, and a
  # navigation handler guarded (which would fight the page switch).
  $mw = $mw.Replace('using var _scrollGuard = new ScrollGuard(this);', '')
  $lines = $mw -split "`n"
  $mw = $mw.Replace('private void Nav_Click(object s, RoutedEventArgs e) => ShowPage((string)((System.Windows.Controls.Button)s).Tag);', "private void Nav_Click(object s, RoutedEventArgs e)`n    {`n        using var _scrollGuard = new ScrollGuard(this);`n        ShowPage((string)((System.Windows.Controls.Button)s).Tag);`n    }")
  $lines = $mw -split "`n"
}

# 1. ScrollGuard exists with save + Loaded-priority restore.
if (-not $mw.Contains('private sealed class ScrollGuard : IDisposable')) { $errors += 'MainWindow: ScrollGuard class missing' }
if (-not $mw.Contains('_offset = window.MainScrollViewer?.VerticalOffset ?? 0;')) { $errors += 'MainWindow: ScrollGuard does not save MainScrollViewer.VerticalOffset at entry' }
if (-not $mw.Contains('DispatcherPriority.Loaded')) { $errors += 'MainWindow: ScrollGuard does not restore at Loaded priority (after the layout pass)' }
if (-not $mw.Contains('MainScrollViewer?.ScrollToVerticalOffset(_offset);')) { $errors += 'MainWindow: ScrollGuard does not restore the saved offset' }

# 2. Layer A: the reload methods preserve the offset themselves.
foreach ($m in 'LoadSettingsIntoUi', 'LoadBrowserOptions', 'LoadAccounts', 'RefreshBrowsers') {
  $g = Test-Guarded $m
  if ($g -eq $null) { $errors += "MainWindow: reload method $m not found" }
  elseif (-not $g) { $errors += "MainWindow: reload method $m has no ScrollGuard (every caller would move the page)" }
}

# 3. Layer B: per-button checklist — every listed same-page handler.
$guardedHandlers = @(
  # Settings (the Item 10 complaint itself).
  'SaveSettingsBtn_Click', 'RestoreDefaultsBtn_Click', 'CheckUpdatesBtn_Click',
  # Browser Options (all buttons).
  'BrowserSaveBtn_Click', 'RefreshBrowsersBtn_Click', 'IpSaveBtn_Click', 'IpTestBtn_Click', 'IpFindFreeBtn_Click',
  'ExtRegisterBtn_Click', 'ExtAutoInstallBtn_Click', 'ExtAutoRemoveBtn_Click', 'ExtOpenWithExtBtn_Click',
  'IpMode_Checked', 'IpModeCombo_Changed',
  # Accounts (reload/toast/dialog handlers; filter/sort combos + select-all are Item 6).
  'RemoveBtn_Click', 'ChangeProfileBtn_Click', 'TestLoginBtn_Click', 'OpenBtn_Click', 'DashRowMenuBtn_Click',
  # Create/Bulk (Generate/Suggest + queue actions + start/retry/next/skip).
  'CrGenerateBtn_Click', 'CrGenUserBtn_Click', 'CrSuggestNamesBtn_Click', 'BulkGenPassBtn_Click',
  'BulkSuggestNamesBtn_Click', 'BulkRegenRowBtn_Click', 'BulkAddBtn_Click', 'BulkDeleteSelectedBtn_Click',
  'BulkClearBtn_Click', 'BulkStartBtn_Click', 'BulkRetryBtn_Click', 'BulkNextBtn_Click', 'BulkSkipBtn_Click',
  'SaveCreatedBtn_Click', 'OpenSignupBtn_Click',
  # Multi-Window.
  'TileWindowsBtn_Click', 'TileInstalledBtn_Click', 'StopAllBrowsersBtn_Click',
  # Export.
  'ExportSelectedBtn_Click', 'DoExportBtn_Click', 'DashExportBtn_Click',
  # Logs (Clear has its own Item 8 mechanism; Export is guarded here).
  'ExportLogsBtn_Click',
  # Dashboard quick actions (same-page ones; navigation tiles are rule 4).
  'DashCrStartBtn_Click', 'DashBrowseBtn_Click', 'ResumeBtn_Click',
  # Add/Edit form + license (dialog/toast handlers).
  'CopyTwoFactorKeyBtn_Click', 'AddSetupTwoFactorBtn_Click', 'LicenseChangeKeyBtn_Click',
  # Theme/font change (a Changed handler, not a button — same class as
  # LanguageService.Apply: a full resource reload).
  # v0.42: BulkConcurrencyCombo_Changed is GONE (the 2/3/4/5 seg
  # control calls BulkSeg_Click instead). BulkSeg_Click only sets
  # a field + seg visuals + the low-resource note — it never reloads
  # a list, shows a toast/dialog, or touches the ScrollViewer, so
  # it cannot move the page and is NOT listed here (same as the
  # filter-combo handlers, which were never listed either — their
  # offset handling lives in ApplyFilter/ApplyLogFilter).
  'AppearanceCombo_Changed'
)
foreach ($h in $guardedHandlers) {
  $g = Test-Guarded $h
  if ($g -eq $null) { $errors += "MainWindow: handler $h not found" }
  elseif (-not $g) { $errors += "MainWindow: handler $h has no ScrollGuard (its click can move the page)" }
}

# 4. Navigation handlers contain NO guard (page switch starts at top).
$navigationHandlers = @(
  'Nav_Click', 'SettingsTabBtn_Click', 'HeaderSettingsBtn_Click', 'HeaderAboutBtn_Click',
  'DashAddBtn_Click', 'DashCreateBtn_Click', 'TileMobileTabBtn_Click',
  'EmuGotoBrowserBtn_Click', 'MobGotoBrowserBtn_Click', 'EmuGotoBuiltinBtn_Click', 'MobGotoBuiltinBtn_Click',
  'SaveAccountBtn_Click', 'AddSaveOpenBtn_Click', 'EditBtn_Click',
  'LaunchWindowsBtn_Click', 'TileBuiltInBtn_Click', 'NavBuiltin_Click', 'TileBackgroundBtn_Click',
  'DashRowOpenBtn_Click'
)
foreach ($h in $navigationHandlers) {
  $g = Test-Guarded $h
  if ($g -eq $null) { $errors += "MainWindow: navigation handler $h not found" }
  elseif ($g) { $errors += "MainWindow: navigation handler $h has a ScrollGuard (it would fight the deliberate scroll-to-top on a page switch)" }
}

# Clear Logs has its own Item 8 mechanism, not the guard.
$cl = Test-Guarded 'ClearLogsBtn_Click'
if ($cl -eq $null) { $errors += 'MainWindow: ClearLogsBtn_Click not found' }
elseif ($cl) { $errors += 'MainWindow: ClearLogsBtn_Click uses ScrollGuard instead of its own Item 8 mechanism (suppress flag + offset save/restore — see check-clear-logs)' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-button-scroll NEGATIVE TEST FAILED: script passed with the guards stripped'; exit 1 }
  Write-Host "check-button-scroll negative test OK (script correctly fails with the guards stripped: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-button-scroll FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-button-scroll OK (ScrollGuard + 4 reload methods + 49 same-page handlers guarded + 19 navigation handlers unguarded + Clear Logs on its Item 8 mechanism).'
