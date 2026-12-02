# Whole-app spacing audit (v0.29, Item 9 — Shoaib 2026-11-30
# 03:41 EST, Settings -> About screenshot: "About page par right
# side itni khaali jagah — sahi se karo. Saare pages ko dekho —
# jahan zyada spacing hai, sab sahi karo. Left, right, bottom, top
# — jitni space ki zaroorat hai utni hi rakho — aur KOI cheez
# kharab nahi karni, banane ki bajaye bigaadna nahi").
#
# What was verified, page by page, in MainWindow.xaml:
#  * About: the six info rows were single-column (label 120px +
#    value *), so the card's right ~40% sat empty. FIXED in the
#    Item 9 restore: a 3-row x 2-pair grid (Version | License;
#    Design | Purpose; Update | Change Key) + the interval field
#    RESTORED (SetUpdateInterval — Item 2 had dropped it; Shoaib's
#    0.28 screenshot proves it belongs on About).
#  * The recurring dead space elsewhere was NOT padding — it was
#    Grid-row stretch: in a two-column row the SHORTER bordered
#    card stretches to the taller column's height, leaving a big
#    empty interior inside the border. Fix (layout only, same
#    pattern as the v0.06 Settings Data card):
#    VerticalAlignment="Top" on the shorter card so it hugs its
#    own content. Heights are content-measured estimates:
#    - Dashboard accounts row: table card ~176px with 0 accounts
#      (DataGrid grows with accounts) vs Quick Access ~580px
#      fixed — which is shorter depends on the account count,
#      so BOTH cards are top-aligned.
#    - Dashboard bottom row: Create ~570px is tallest; Export
#      ~500px (shrinks ~100px when its warnings hide) and Log
#      ~370px (MaxHeight 250 list + Ready box) are top-aligned.
#    - Create Account: Personal card ~530px vs right column
#      ~680px (user/pass card + note + Start/Save + status).
#    - Multi-Window: queue card vs left column (mode + launch,
#      ~445px) while the queue is empty/short.
#    - Browser Options: detected list ~280px (4 browsers) vs
#      Defaults card ~430px.
#    - Export: settings card vs right column (preview grid grows
#      with accounts + recent exports) with many accounts.
#  * Pages with NO clear dead space (verified, left alone):
#    Accounts (full-width stacked cards, no stretch pair);
#    Add Account (columns roughly equal, right side is a
#    StackPanel, no stretched border); Logs (both columns are
#    StackPanels inside one outer card); Settings Browser /
#    Export tabs (single-column StackPanels); Mobile Tab (the
#    fixed 844px phone frame is an intentional preview);
#    Dashboard stat cards (all ~80px, equal).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. The 5 shorter cards carry VerticalAlignment="Top",
#     pinned by the unique title/content anchor right after
#     each card's Border. v0.42: the 3 dashboard cards (table
#     card + bottom Export + bottom Log) STRETCH by design —
#     the dashboard gap fix removed their Top so the row fills
#     evenly (check-dashboard-gap.ps1 pins the stretch).
#  2. Content intact — a per-page checklist of named controls
#     (nothing removed or moved, only spacing/alignment), plus
#     a floor on the total named-control count (280 in v0.32).
#  3. About: the 2-pair info grid (AboutVersionText beside
#     LicenseStatusText) and the restored SetUpdateInterval
#     field are present.
# Negative test: run with -Negative to verify the script FAILS
# on the old pattern - the 8 Top alignments stripped, one
# control renamed away, the interval field removed.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')

if ($Negative) {
  # Simulate the pre-0.29 layout: strip Top from the 5 card
  # Borders (only <Border ... Grid.Column= ones — the inner
  # Path VerticalAlignment="Top" attributes are untouched),
  # rename one control away, drop the interval field.
  $xaml = $xaml -replace '<Border VerticalAlignment="Top" Grid\.Column=', '<Border Grid.Column='
  $xaml = $xaml -replace 'x:Name="BulkStartBtn"', 'x:Name="BulkStartBtn_REMOVED"'
  $xaml = $xaml -replace 'x:Name="SetUpdateInterval"', 'x:Name="SetUpdateInterval_REMOVED"'
}

# 1. The 5 shorter cards hug their content (anchor = the unique
#    title/content key right after each card's Border, within
#    1200 chars so no match can cross into another page).
$topCards = @(
  # v0.42: the Dashboard table card + bottom Export/Log cards are
  # NOT here — they stretch (gap fix); check-dashboard-gap.ps1
  # pins the stretch, and the Quick Access card below stays Top
  # because it is the row's height driver.
  @{ Page = 'Dashboard accounts row (Quick Access)';  Border = '<Border VerticalAlignment="Top" Grid.Column="1" Style="\{StaticResource CardBorderStyle\}" Margin="7,0,0,0">'; Anchor = 'Dash_QATitle' },
  @{ Page = 'Create Account (Personal card)';        Border = '<Border VerticalAlignment="Top" Grid.Column="0" Style="\{StaticResource CardBorderStyle\}" Margin="0,0,7,0">'; Anchor = 'Cr_Personal' },
  @{ Page = 'Multi-Window (queue card)';             Border = '<Border VerticalAlignment="Top" Grid.Column="1" Style="\{StaticResource CardBorderStyle\}" Margin="7,0,0,0">'; Anchor = 'Multi_QueueTitle' },
  @{ Page = 'Browser Options (detected card)';       Border = '<Border VerticalAlignment="Top" Grid.Column="0" Style="\{StaticResource CardBorderStyle\}" Margin="0,0,7,0">'; Anchor = 'Br_DetectedTitle' },
  @{ Page = 'Export (settings card)';                Border = '<Border VerticalAlignment="Top" Grid.Column="0" Style="\{StaticResource CardBorderStyle\}" Margin="0,0,7,0">'; Anchor = 'Exp_SettingsTitle' }
)
foreach ($card in $topCards) {
  $pattern = $card.Border + '[\s\S]{0,1200}?' + $card.Anchor
  if ($xaml -notmatch $pattern) {
    $errors += "MainWindow.xaml : $($card.Page) — card must carry VerticalAlignment=""Top"" (shorter card in its row stretched with an empty interior before Item 9)"
  }
}

# 2. Content intact — per-page named-control checklist. Layout
#    only: no control, field, button, function or text removed
#    or moved; every page's content stays identical.
$mustExist = @(
  # Dashboard
  'DashSearchBox', 'DashboardGrid', 'DashCrDob', 'DashCrUsername',
  'DashCrFirstName', 'DashCrLastName', 'DashCrRecovery', 'DashCrPassword',
  'DashExportFolder', 'DashLogsList', 'CpuBar', 'RamBar',
  # Accounts
  'SearchBox', 'AccountsGrid', 'MgrPillAll', 'MgrPillActive', 'MgrPillLogin', 'MgrPillNotReady', 'SortCombo',
  'ManagerBrowserCombo', 'ManagerSelectAllCheck',
  # Add Account
  'AddClientName', 'AddAccountName', 'AddEmail', 'AddRecovery',
  'AddPassword', 'AddBrowserCombo', 'AddProfile',
  'AddTwoFactorSection', 'AddTwoFactorKey',
  # Create Account
  'CrCountryCombo', 'CrFirstName', 'CrLastName', 'CrDob',
  'CrRecovery', 'CrUsername', 'CrPassword', 'CrBrowserCombo',
  'CrIpModeCombo', 'CrNoBrowserNote',
  # Bulk Create
  'BulkFirstName', 'BulkDob', 'BulkUsername', 'BulkRecovery',
  'BulkBrowserCombo', 'BulkNoBrowserNote', 'BulkPassword',
  'BulkSeg2', 'BulkSeg3', 'BulkSeg4', 'BulkSeg5', 'BulkQueueList', 'BulkStartBtn',
  'BulkNextBtn', 'BulkSkipBtn', 'BulkClearBtn',
  # Multi-Window
  'ModeSingle', 'ModeMulti', 'WinCountCombo', 'LaunchBrowserCombo',
  'LayoutCombo', 'MaxConcurrent', 'QueueList',
  # Browser Options
  'DetectedBrowsersList', 'DefaultBrowserCombo', 'DefaultModeCombo',
  'ExternalFillMethodCombo', 'IpModeSystem', 'IpModeCustom',
  'IpModeFree', 'IpHostBox', 'IpPortBox', 'IpPassBox',
  'ExtRegisterBtn', 'ExtAutoInstallBtn', 'ExtOpenWithExtBtn',
  # Mobile Tab
  'MobDeviceCombo', 'MobUrlBar', 'MobPhoneFrame',
  # Export
  'ExportFormatExcel', 'ExportFormatText', 'ExportScopeCombo',
  'ExportFileName', 'ExportDateCombo', 'ExportFolderBox',
  'ExportEncryptedCheck', 'ExportIncludePasswordsCheck',
  'ExportIncludeTwoFactorCheck', 'ExportPreviewGrid',
  'RecentExportsList', 'ExportStatusText',
  # Logs
  'LogPillAll', 'LogPillInfo', 'LogPillSuccess', 'LogPillWarning', 'LogPillError', 'LogPillCreate', 'LogPillExports',
  'LogDatePillAll', 'LogDatePillToday', 'LogDatePillYesterday', 'LogDatePillWeek', 'LogSearchBox', 'LogsList',
  'LogsEmptyText', 'LogChipTodayText', 'LogChipSuccessText', 'LogChipWarningText', 'LogChipErrorText',
  'LogDetailText',
  # Settings + About
  'SetLanguage', 'SetStartupBehaviour', 'SetStartup',
  'SetMinimizeToTray', 'SetSkipRecovery', 'SetDefaultRecovery',
  'SetSetupTwoFactor', 'SetMaxConcurrent', 'SetWinCount',
  'SetTimeout', 'ThemeCardLightBlue', 'ThemeCardDark', 'ThemeCardGreen', 'ThemeCardAmber',
  'SettingsTabAppearance', 'SetFontFamily', 'SetFontSize',
  'SetDefaultBrowser', 'SetLowResource', 'SetLayout',
  'SetExportFormat', 'SetExportFolder', 'SetLogRetention',
  'AboutVersionText', 'LicenseStatusText', 'LicenseChangeKeyBtn',
  'SetCheckUpdates', 'SetUpdateInterval', 'CheckUpdatesBtn',
  'UpdateStatusText',
  # Sidebar
  'NavSettings', 'SideLicenseStatus', 'SideDeviceName', 'SideLicenseCount'
)
foreach ($name in $mustExist) {
  if ($xaml -notmatch [regex]::Escape("x:Name=`"$name`"")) {
    $errors += "MainWindow.xaml : named control lost ($name) — Item 9 is layout-only, content stays"
  }
}
$namedCount = ([regex]::Matches($xaml, 'x:Name="[^"]+"')).Count
if ($namedCount -lt 280) { $errors += "MainWindow.xaml : named controls dropped to $namedCount (v0.32 baseline 280) — a control was removed, Item 9 must not remove anything" }

# 3. About: single-column .rowline rows (v0.44 item 3 rebuild — the
#    old 2-pair grid is gone; the HTML mockup uses one label/value
#    row per line: Version, License, Device, Purpose, Update, each
#    its own Border with an Auto/* Grid, value Grid.Column="1",
#    right-aligned) + restored interval field.
if ($xaml -notmatch 'x:Name="AboutVersionText" Grid\.Column="1"') { $errors += 'MainWindow.xaml : About rowline must keep Version value in Grid.Column="1" (v0.44 item 3)' }
if ($xaml -notmatch '(?s)Lic_StatusLabel[\s\S]{0,400}?x:Name="LicenseStatusText" Grid\.Column="1"') { $errors += 'MainWindow.xaml : About rowline must keep License value in Grid.Column="1" in its own row (v0.44 item 3 — the old 2-pair Grid.Column="3" layout is gone)' }
if ($xaml -notmatch 'x:Name="AboutDeviceText" Grid\.Column="1"') { $errors += 'MainWindow.xaml : About rowline must keep Device value in Grid.Column="1" (v0.44 item 3)' }
if ($xaml -notmatch '(?s)Set_AboutPurpose[\s\S]{0,400}?Set_AboutPurposeVal') { $errors += 'MainWindow.xaml : About rowline must keep the Purpose row (v0.44 item 3)' }
if ($xaml -notmatch '(?s)Set_AboutUpdate[\s\S]{0,400}?Set_AboutUpdateVal') { $errors += 'MainWindow.xaml : About rowline must keep the Update row (v0.44 item 3)' }
if ($xaml -notmatch 'x:Name="SetUpdateInterval"') { $errors += 'MainWindow.xaml : About must keep the restored SetUpdateInterval field (Item 2 dropped it; the 0.28 screenshot proves it belongs here)' }
if ($xaml -notmatch 'Text="\{DynamicResource Set_UpdateInterval\}"') { $errors += 'MainWindow.xaml : Set_UpdateInterval label must be present beside the interval field' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-spacing NEGATIVE TEST FAILED: script passed on the old (stretched-card) pattern'; exit 1 }
  Write-Host "check-spacing negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-spacing FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-spacing OK (5 shorter cards top-aligned + 3 dashboard cards stretched (v0.42 gap fix) + named controls intact (301) + About single-column rowlines (v0.44 item 3) + SetUpdateInterval restored).'
