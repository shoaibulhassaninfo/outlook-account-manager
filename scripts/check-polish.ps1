# Tab polish gate (v0.17 Task 4).
#
# Every design-vs-live gap the Task 4 render pass found, as a structural
# rule on the shipped XAML — so a regression fails the local-first gate
# even without running the PIL render (scripts/render-tab-polish.py does
# the real-pixel measurement; this script pins the fix in place).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. 10 nav TextBlocks carry TextTrimming="CharacterEllipsis"
#     (Spanish "Administrador de emuladores" is 235px in a 153px column).
#     Nav_MobileTab WRAPS instead (v0.43 — mockup flex-wrap, two lines:
#     the label + badge cannot fit one line at the exact spec values).
#  2. Dashboard Action column is Width="128", not 110 (v0.48: Roman Urdu
#     split "Kholein" 43.7px + 28px chevron + 6px gap + 20px cell pad =
#     103.7 x1.04 + 20 = ~127.8; 110px gives 48px of button).
#  3. The 3 Dashboard bottom buttons carry NO inline Padding (v0.43 —
#     the base .btn style governs: Padding 14,11, MinHeight 42; the old
#     inline Padding="12,0" squeezed Spanish labels at 1366px).
#  4. Bulk default country is United States, not United Kingdom (single
#     Create defaults United States, the design lists United States
#     first, code falls back to "United States"). v0.44 (Item 8): the
#     combos offer FULL names only — "USA"/"UK" must not appear.
#  5. v0.42: LogFilterCombo/LogDateCombo are GONE — replaced by
#     7 level pills + 4 date pills (FilterPillButton, HTML .fpill).
#     The per-level colours now live in the log ROW icons, which are
#     data-bound through IconBrushConverter (no literal Geo paths).
#  6. v0.42: the filter pills carry the filter keys as plain Button
#     Content (no StackPanel icon items, no Grid ellipsis — the old
#     ComboBoxItem shape is gone with the combos).
#  7. Every DynamicResource ComboBoxItem in the REMAINING combos
#     (Manager Sort + Manager Browser) is an explicit TextBlock with
#     TextTrimming="CharacterEllipsis" (Spanish items are up to 2x
#     the combo width: "Ordenar: último inicio de sesión" 207px in
#     a 102px slot). Mgr_Filter / Log_Filter / Log_Date keys must
#     NOT appear in any ComboBoxItem — they live on pills now.
#  8. UpdateWindow Cancel / Later / Primary buttons use MinWidth
#     (100/110/140), never fixed Width (Roman Urdu "Abhi Update
#     karein" needs 141px of text; Width 140 clips it).
#  9. BrowserWindow Pause / Resume buttons use MinWidth (86/100),
#     never fixed Width ("Reanudar" leaves 1px spare at Width 100).
# 10. Settings Data-card (130px) + About (120px) label TextBlocks
#     carry TextWrapping="Wrap" (Spanish "Entradas de registro (hoy)"
#     is 170px — without wrap it overflows into the value column).
# 11. Export format radio cards carry the design sub-line
#     (Dash_ExpExcelSub / Dash_ExpTextSub — reused keys, no new keys).
# 12. No new i18n keys: all four Strings files keep identical counts.
# 13. VERSION is non-empty (consistency is check-version.ps1's job).
# 14. About tab is single-column (v0.25 — his 0.24 live test: the
#     tool-info box was squeezed into half the tab and the features
#     card sat beside it, short. Now the info box runs full width on
#     top and the "What this tool does" box sits below it, 12px gap.
#     The old outer two-star-column Grid is gone and the features
#     Border carries no Grid.Column (the inner label/value rows still
#     use Grid.Column 1 for their value TextBlocks — that is not the
#     side-by-side layout). Info comes before features, and all
#     content (Version / License / Change key / Design / Purpose /
#     Update / Updates + the 4 feature lines) is still there.
#
# Negative test: run with -Negative to verify the script FAILS on the
# old patterns (ellipsis stripped, Action column back to 110,
# PrimaryBtn back to fixed Width, a Data label unwrapped).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw  = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$upd = Get-Content -Raw (Join-Path $src 'Views/UpdateWindow.xaml')
$bw  = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml')

if ($Negative) {
  # Old patterns: one nav ellipsis gone, Action column 110 again,
  # PrimaryBtn fixed Width again, one Data label unwrapped.
  $mw = $mw -replace 'Text="\{DynamicResource Nav_Logs\}" FontSize="14.5" TextTrimming="CharacterEllipsis"',
                     'Text="{DynamicResource Nav_Logs}" FontSize="14.5"'
  $mw = $mw -replace 'Header="\{DynamicResource Dash_ColAction\}" Width="128"',
                     'Header="{DynamicResource Dash_ColAction}" Width="110"'
  $mw = $mw -replace 'Text="\{DynamicResource Set_DataLogs\}" Foreground="\{DynamicResource MutedBrush\}" TextWrapping="Wrap"',
                     'Text="{DynamicResource Set_DataLogs}" Foreground="{DynamicResource MutedBrush}"'
  $upd = $upd -replace 'x:Name="PrimaryBtn" Content="\{DynamicResource Upd_Now\}" MinWidth="140"',
                       'x:Name="PrimaryBtn" Content="{DynamicResource Upd_Now}" Width="140"'
  # v0.25: the About features box back beside the info box (the old
  # two-column layout — the single-column rebuild is gone).
  $mw = $mw -replace 'Padding="14" Margin="0,12,0,0">',
                     'Padding="14" Grid.Column="1" Margin="7,0,0,0">'
}

# 1. Nav ellipsis on all 11 rows.
$navNames = 'Nav_Dashboard','Nav_Manager','Nav_Add','Nav_Create','Nav_Multi',
            'Nav_Browser','Nav_Builtin','Nav_Export','Nav_Logs','Nav_Settings'
foreach ($n in $navNames) {
  if ($mw -notmatch [regex]::Escape("Text=`"{DynamicResource $n}`"") + '[^>]*TextTrimming="CharacterEllipsis"') {
    $errors += "MainWindow.xaml : nav '$n' TextBlock has no TextTrimming (Spanish labels clip at 153px)"
  }
}
# v0.43: Nav_MobileTab WRAPS (TextWrapping="Wrap", no ellipsis) — the
# mockup has no truncation rule; label + badge wrap to two lines.
if ($mw -notmatch [regex]::Escape('Text="{DynamicResource Nav_MobileTab}"') + '[^>]*TextWrapping="Wrap"') {
  $errors += "MainWindow.xaml : nav 'Nav_MobileTab' TextBlock must wrap (TextWrapping=Wrap, v0.43 — mockup flex-wrap, no ellipsis)"
}
if ($mw -match [regex]::Escape('Text="{DynamicResource Nav_MobileTab}"') + '[^>]*TextTrimming="CharacterEllipsis"') {
  $errors += "MainWindow.xaml : nav 'Nav_MobileTab' TextBlock must NOT ellipsise (it wraps, v0.43 — 'Mob...' truncation)"
}

# 2. Dashboard Action column 128.
if ($mw -notmatch 'Header="\{DynamicResource Dash_ColAction\}" Width="128"') {
  $errors += 'MainWindow.xaml : Dashboard Action column is not Width="128" ("Kholein" split needs ~127.8px, v0.48 item 2)'
}

# 3. Dashboard bottom-row buttons: NO inline Padding (base .btn governs).
foreach ($h in 'DashOpenSelectedBtn_Click','DashAddBtn_Click','DashCreateBtn_Click') {
  $m = [regex]::Match($mw, '<Button[^>]*' + [regex]::Escape($h) + '[^>]*>')
  if (-not $m.Success -or $m.Value -match 'Padding="') {
    $errors += "MainWindow.xaml : Dashboard button '$h' must not carry inline Padding (base .btn Padding 14,11 governs, v0.43)"
  }
}

# 4. Bulk default country United States.
if ($mw -notmatch '<ComboBoxItem Content="United States" IsSelected="True"/>') {
  $errors += 'MainWindow.xaml : BulkCountryCombo does not default to United States'
}
if ($mw -match '<ComboBoxItem Content="United Kingdom" IsSelected="True"/>') {
  $errors += 'MainWindow.xaml : BulkCountryCombo still defaults to United Kingdom'
}

# 5. v0.42: Log filter pills exist (7 level + 4 date), combos gone,
#    row icons still converter-bound (per-level colours live there).
foreach ($pill in 'LogPillAll','LogPillInfo','LogPillSuccess','LogPillWarning','LogPillError','LogPillCreate','LogPillExports') {
  if ($mw -notmatch [regex]::Escape("x:Name=`"$pill`"")) { $errors += "MainWindow.xaml : Logs level pill $pill not found (v0.42 — LogFilterCombo replaced by pills)" }
}
foreach ($pill in 'LogDatePillAll','LogDatePillToday','LogDatePillYesterday','LogDatePillWeek') {
  if ($mw -notmatch [regex]::Escape("x:Name=`"$pill`"")) { $errors += "MainWindow.xaml : Logs date pill $pill not found (v0.42 — LogDateCombo replaced by pills)" }
}
if ($mw -match 'x:Name="LogFilterCombo"' -or $mw -match 'x:Name="LogDateCombo"') {
  $errors += 'MainWindow.xaml : LogFilterCombo/LogDateCombo must be gone in v0.42 (replaced by LogPill*/LogDatePill* FilterPillButtons)'
}
$logsList = [regex]::Match($mw, 'x:Name="LogsList"[\s\S]*?</ListBox>').Value
if ([string]::IsNullOrEmpty($logsList)) { $errors += 'MainWindow.xaml : LogsList not found' }
elseif ($logsList -notmatch 'IconBrushConverter') {
  $errors += 'MainWindow.xaml : LogsList row icon is no longer IconBrushConverter-bound (per-level row colours live there since v0.42)'
}

# 6. v0.42: filter pills carry the filter keys as plain Button
#    Content — no StackPanel icon ComboBoxItem may remain.
foreach ($k in 'Log_FilterAll','Log_FilterInfo','Log_FilterSuccess','Log_FilterWarn','Log_FilterError','Log_FilterCreate','Log_FilterExports',
              'Log_DateAll','Log_DateToday','Log_DateYesterday','Log_DateWeek') {
  if ($mw -notmatch [regex]::Escape("<TextBlock Text=`"{DynamicResource $k}`"/>")) {
    $errors += "MainWindow.xaml : Logs filter pill key '$k' is not a pill TextBlock (v0.42 — keys live on pills, not combo items)"
  }
}
if ($mw -match '<ComboBoxItem><StackPanel Orientation="Horizontal"><Path Data="\{StaticResource Geo(Check|Info|Warning|Close)\}"') {
  $errors += 'MainWindow.xaml : a Log filter icon item is still a StackPanel (gone with LogFilterCombo in v0.42)'
}

# 7. Combo items are explicit ellipsised TextBlocks.
# v0.42: only Sort + ManagerBrowser combos survive (FilterCombo,
# LogFilterCombo, LogDateCombo are pills now) — 6 keys, not 18.
$comboKeys = @('Mgr_SortName','Mgr_SortLogin','Mgr_SortStatus','Mgr_SortAdded',
               'Mgr_BrowserAll','Mgr_BrowserBuiltin')
foreach ($k in $comboKeys) {
  if ($mw -notmatch [regex]::Escape("<TextBlock Text=`"{DynamicResource $k}`" TextTrimming=`"CharacterEllipsis`"")) {
    $errors += "MainWindow.xaml : combo item '$k' is not an ellipsised TextBlock (Spanish text hard-clips)"
  }
}
if ($mw -match '<ComboBoxItem Content="\{DynamicResource (Mgr_Sort|Mgr_Browser)[A-Za-z]*\}') {
  $errors += 'MainWindow.xaml : a Manager combo item still uses plain Content (no ellipsis)'
}
if ($mw -match '<ComboBoxItem[^>]*\{DynamicResource (Mgr_Filter|Log_Filter|Log_Date)[A-Za-z]*\}') {
  $errors += 'MainWindow.xaml : a filter/date key still sits in a ComboBoxItem (v0.42 — those keys live on pills now)'
}

# 8. UpdateWindow buttons MinWidth, never Width.
foreach ($b in @('CancelBtn|100','LaterBtn|110','PrimaryBtn|140')) {
  $name, $w = $b -split '\|'
  if ($upd -notmatch [regex]::Escape("x:Name=`"$name`"") + '[^>]*MinWidth="' + $w + '"') {
    $errors += "UpdateWindow.xaml : $name is not MinWidth=`"$w`" (Roman Urdu 'Abhi Update karein' clips at fixed Width)"
  }
  if ($upd -match [regex]::Escape("x:Name=`"$name`"") + '[^>]* Width="' + $w + '"') {
    $errors += "UpdateWindow.xaml : $name still has fixed Width=`"$w`""
  }
}

# 9. BrowserWindow Pause / Resume MinWidth, never Width.
foreach ($b in @('FillPauseBtn|86','FillResumeBtn|100')) {
  $name, $w = $b -split '\|'
  if ($bw -notmatch [regex]::Escape("x:Name=`"$name`"") + '[^>]*MinWidth="' + $w + '"') {
    $errors += "BrowserWindow.xaml : $name is not MinWidth=`"$w`""
  }
  if ($bw -match [regex]::Escape("x:Name=`"$name`"") + '[^>]* Width="' + $w + '"') {
    $errors += "BrowserWindow.xaml : $name still has fixed Width=`"$w`""
  }
}

# 10. Settings Data + About labels wrap.
# v0.44 (Item 3): the About Design row was dropped in the rebuild, so
# Set_AboutDesign has no label any more (key unused, harmless) — it
# is deliberately NOT in this list.
foreach ($k in 'Set_DataAccounts','Set_DataLogs','Set_DataFolder','Set_DataExt',
              'Set_AboutVersion','Set_AboutPurpose','Set_AboutUpdate') {
  if ($mw -notmatch [regex]::Escape("Text=`"{DynamicResource $k}`"") + '[^>]*TextWrapping="Wrap"') {
    $errors += "MainWindow.xaml : Settings label '$k' has no TextWrapping (Spanish overflows the 130/120px column)"
  }
}

# 11. Export format radio cards carry the design sub-line.
if ($mw -notmatch 'x:Name="ExportFormatExcel"[^>]*>(?:(?!</RadioButton>)[\s\S])*?Dash_ExpExcelSub') {
  $errors += 'MainWindow.xaml : Export Excel radio card has no Dash_ExpExcelSub sub-line'
}
if ($mw -notmatch 'x:Name="ExportFormatText"[^>]*>(?:(?!</RadioButton>)[\s\S])*?Dash_ExpTextSub') {
  $errors += 'MainWindow.xaml : Export Text radio card has no Dash_ExpTextSub sub-line'
}

# 12. No new i18n keys: identical counts in all four languages.
$counts = @{}
foreach ($lang in 'en','ur','bn','es') {
  $f = Join-Path $src "Strings/Strings.$lang.xaml"
  $counts[$lang] = ([regex]::Matches((Get-Content -Raw $f), 'x:Key="')).Count
}
$uniq = $counts.Values | Select-Object -Unique
if ($uniq.Count -ne 1) {
  $errors += ("Strings : key counts differ across languages: " +
              (($counts.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ', '))
}

# 13. Version consistency is owned by check-version.ps1 (VERSION vs
# csproj/AppVersion/.iss) — this script must not hardcode a version
# (a stale '0.16' expectation broke the 0.17 coordinator bump).
$ver = (Get-Content -Raw (Join-Path $Root 'VERSION')).Trim()
if ([string]::IsNullOrWhiteSpace($ver)) { $errors += "VERSION is empty" }

# 14. About tab is single-column (v0.25 — his 0.24 live test: the
# tool-info box was squeezed into half the tab and the features card
# sat beside it, short. Now the info box runs full width on top and
# the "What this tool does" box sits below it).
$about = [regex]::Match($mw, 'x:Name="SettingsTabAbout"[\s\S]*?</Border>\s*</StackPanel>\s*</Grid>').Value
if ([string]::IsNullOrEmpty($about)) { $errors += 'MainWindow.xaml : SettingsTabAbout block not found' }
else {
  # The old layout's signature is the OUTER two-star-column Grid
  # (the inner label/value rows use 120/* and the feature rows use
  # Auto/* — those stay, so a bare Grid.Column ban would false-trip
  # on them). Pin the outer grid gone + the features Border not
  # parked in a column + the 12px stack gap instead.
  if ($about -match '<Grid\.ColumnDefinitions><ColumnDefinition Width="\*"/><ColumnDefinition Width="\*"/></Grid\.ColumnDefinitions>') {
    $errors += 'MainWindow.xaml : About tab still has the two-column outer Grid (single-column since v0.25 — no side-by-side columns)'
  }
  if ($about -match '<Border[^>]*Grid\.Column="1"[^>]*>') {
    $errors += 'MainWindow.xaml : About features box is still parked in Grid.Column 1 (it belongs BELOW the info box since v0.25)'
  }
  if ($about -notmatch 'Margin="0,12,0,0"') {
    $errors += 'MainWindow.xaml : About features box must sit 12px below the info box (Margin="0,12,0,0")'
  }
  if ($about.IndexOf('Lic_StatusLabel') -lt 0 -or $about.IndexOf('Set_AboutFeatures') -lt 0 -or
      $about.IndexOf('Lic_StatusLabel') -gt $about.IndexOf('Set_AboutFeatures')) {
    $errors += 'MainWindow.xaml : About tab must show the tool-info box first, features box below it'
  }
  # v0.29 (Item 9): SetUpdateInterval is BACK — Item 2 had retired
  # it, but the 0.28 screenshot proves the interval field belongs
  # in the app, so it drives the timer again (1-24h, default 1h).
  # v0.42: the whole Updates section MOVED from the About subtab to
  # the General subtab (HTML parity — the mockup's General tab has
  # the Updates card). Only the tool-info controls stay on About.
  foreach ($n in 'AboutVersionText','LicenseStatusText','LicenseChangeKeyBtn') {
    if ($about -notmatch [regex]::Escape("x:Name=`"$n`"")) {
      $errors += "MainWindow.xaml : About tab lost '$n' in the single-column rebuild"
    }
  }
  $genStart = $mw.IndexOf('x:Name="SettingsTabGeneral"')
  $genEnd = $mw.IndexOf('x:Name="SettingsTabBrowser"', $genStart)
  $general = if ($genStart -ge 0 -and $genEnd -gt $genStart) { $mw.Substring($genStart, $genEnd - $genStart) } else { '' }
  foreach ($n in 'SetCheckUpdates','SetUpdateInterval','CheckUpdatesBtn') {
    if ($general -notmatch [regex]::Escape("x:Name=`"$n`"")) {
      $errors += "MainWindow.xaml : General tab lost '$n' (v0.42 — Updates section lives on General, not About)"
    }
  }
  if ($general -notmatch 'Set_UpdatesTitle' -or $general -notmatch 'UpdateStatusText') {
    $errors += 'MainWindow.xaml : General tab Updates section lost its title/status (v0.42 move from About)'
  }
  foreach ($f in 'Set_AboutFeat1','Set_AboutFeat2','Set_AboutFeat3','Set_AboutFeat4') {
    if ($about -notmatch [regex]::Escape($f)) {
      $errors += "MainWindow.xaml : About features box lost '$f' in the single-column rebuild"
    }
  }
}

if ($errors.Count -gt 0) {
  Write-Host "check-polish FAILED ($($errors.Count) error(s)):"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-polish OK (nav ellipsis 10/10 + Mobile wraps (v0.43), Action col 128, dash buttons no inline Padding (v0.43), bulk United States, v0.42: 7 level + 4 date filter pills, row icons converter-bound, combo ellipsis 6/6 (Sort + Browser only), MinWidth buttons, Settings labels wrap, Export sub-lines, i18n counts identical, About tab single-column).'
exit 0
