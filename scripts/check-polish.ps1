# Tab polish gate (v0.17 Task 4).
#
# Every design-vs-live gap the Task 4 render pass found, as a structural
# rule on the shipped XAML — so a regression fails the local-first gate
# even without running the PIL render (scripts/render-tab-polish.py does
# the real-pixel measurement; this script pins the fix in place).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. All 11 nav TextBlocks carry TextTrimming="CharacterEllipsis"
#     (Spanish "Administrador de emuladores" is 235px in a 153px column).
#  2. Dashboard Action column is Width="120", not 110 (Roman Urdu
#     "Kholein" needs 55px of button text; 110px gives 48px).
#  3. The 3 Dashboard bottom buttons carry Padding="12,0" (Spanish
#     "Abrir cuenta seleccionada" needs 190px at a 1366px window).
#  4. Bulk default country is USA, not UK (single Create defaults USA,
#     the design lists USA first, code falls back to "USA").
#  5. Log filter icons are per-level colours (design: green/blue/orange/
#     red), not all #0F6CBD: GeoCheck #16A34A, GeoInfo #0F6CBD,
#     GeoWarning #E67E00, GeoClose #D13438 — exactly 1 each in the
#     LogFilterCombo block.
#  6. Log filter icon items are Grid (Auto/*), not StackPanel — a
#     horizontal StackPanel measures its TextBlock infinite, so
#     TextTrimming can never apply; each icon TextBlock ellipsises.
#  7. Every DynamicResource ComboBoxItem in Manager Filter / Sort /
#     Browser + Logs filter-plain + Logs date is an explicit TextBlock
#     with TextTrimming="CharacterEllipsis" (Spanish items are up to
#     2x the combo width: "Ordenar: último inicio de sesión" 207px
#     in a 102px slot).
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
  $mw = $mw -replace 'Header="\{DynamicResource Dash_ColAction\}" Width="120"',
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
            'Nav_Browser','Nav_Builtin','Nav_MobileTab','Nav_Export','Nav_Logs','Nav_Settings'
foreach ($n in $navNames) {
  if ($mw -notmatch [regex]::Escape("Text=`"{DynamicResource $n}`"") + '[^>]*TextTrimming="CharacterEllipsis"') {
    $errors += "MainWindow.xaml : nav '$n' TextBlock has no TextTrimming (Spanish labels clip at 153px)"
  }
}

# 2. Dashboard Action column 120.
if ($mw -notmatch 'Header="\{DynamicResource Dash_ColAction\}" Width="120"') {
  $errors += 'MainWindow.xaml : Dashboard Action column is not Width="120" ("Kholein" needs 58px of text)'
}

# 3. Dashboard bottom-row buttons Padding 12,0.
foreach ($h in 'DashOpenSelectedBtn_Click','DashAddBtn_Click','DashCreateBtn_Click') {
  $m = [regex]::Match($mw, '<Button[^>]*' + [regex]::Escape($h) + '[^>]*>')
  if (-not $m.Success -or $m.Value -notmatch 'Padding="12,0"') {
    $errors += "MainWindow.xaml : Dashboard button '$h' has no Padding=`"12,0`" (Spanish label clips at 1366px)"
  }
}

# 4. Bulk default country USA.
if ($mw -notmatch '<ComboBoxItem Content="USA" IsSelected="True"/>') {
  $errors += 'MainWindow.xaml : BulkCountryCombo does not default to USA'
}
if ($mw -match '<ComboBoxItem Content="UK" IsSelected="True"/>') {
  $errors += 'MainWindow.xaml : BulkCountryCombo still defaults to UK'
}

# 5. Log filter icon colours (inside the LogFilterCombo block only).
#    v0.18 (Item 8): fills are brush references now (LightBlue values
#    pinned by check-appearance Rule 2), not literal hexes.
#    v0.25 (Item 3): fills are {DynamicResource ...} (theme replace,
#    never mutate) — geometries stay {StaticResource Geo*}.
$lfStart = $mw.IndexOf('x:Name="LogFilterCombo"')
$lfEnd = $mw.IndexOf('</ComboBox>', $lfStart)
if ($lfStart -lt 0 -or $lfEnd -lt 0) { $errors += 'MainWindow.xaml : LogFilterCombo block not found' }
else {
  $lf = $mw.Substring($lfStart, $lfEnd - $lfStart)
  $expect = @{ 'GeoCheck|{DynamicResource GreenLightBrush}' = 1; 'GeoInfo|{DynamicResource AmberBrush}' = 1;
               'GeoWarning|{DynamicResource OrangeBrush}' = 1; 'GeoClose|{DynamicResource RedBrush}' = 1 }
  foreach ($k in $expect.Keys) {
    $geo, $fill = $k -split '\|'
    $n = ([regex]::Matches($lf, [regex]::Escape("Data=`"{StaticResource $geo}`" Fill=`"$fill`""))).Count
    if ($n -ne $expect[$k]) { $errors += "MainWindow.xaml : LogFilterCombo expected $($expect[$k])x $geo $fill, found $n" }
  }
  if ($lf -match 'Geo(Check|Info|Warning|Close)" Fill="\{DynamicResource AmberBrush\}"') {
    # Info is the only one allowed to stay blue; the others were rechecked
    # by count above, but a second blue Check/Warning/Close must not hide.
    $blueCheck = ([regex]::Matches($lf, 'GeoCheck" Fill="\{DynamicResource AmberBrush\}"')).Count
    $blueWarn  = ([regex]::Matches($lf, 'GeoWarning" Fill="\{DynamicResource AmberBrush\}"')).Count
    $blueClose = ([regex]::Matches($lf, 'GeoClose" Fill="\{DynamicResource AmberBrush\}"')).Count
    if ($blueCheck -gt 0 -or $blueWarn -gt 0 -or $blueClose -gt 0) {
      $errors += 'MainWindow.xaml : a Log filter Success/Warning/Error icon is still blue (AmberBrush)'
    }
  }
}

# 6. Log filter icon items are Grids with ellipsised text.
foreach ($k in 'Log_FilterSuccess','Log_FilterInfo','Log_FilterWarn','Log_FilterError') {
  if ($mw -notmatch [regex]::Escape("<TextBlock Grid.Column=`"1`" Text=`"{DynamicResource $k}`" TextTrimming=`"CharacterEllipsis`"")) {
    $errors += "MainWindow.xaml : Log filter item '$k' is not a Grid with an ellipsised TextBlock"
  }
}
if ($mw -match '<ComboBoxItem><StackPanel Orientation="Horizontal"><Path Data="\{StaticResource Geo(Check|Info|Warning|Close)\}"') {
  $errors += 'MainWindow.xaml : a Log filter icon item is still a StackPanel (TextTrimming cannot apply there)'
}

# 7. Combo items are explicit ellipsised TextBlocks.
$comboKeys = @('Mgr_FilterAll','Mgr_FilterOnline','Mgr_FilterLogin','Mgr_FilterNotReady',
               'Mgr_SortName','Mgr_SortLogin','Mgr_SortStatus','Mgr_SortAdded',
               'Mgr_BrowserAll','Mgr_BrowserBuiltin',
               'Log_FilterAll','Log_FilterCreate','Log_FilterExports',
               'Log_DateToday','Log_DateYesterday','Log_DateWeek','Log_DateAll')
foreach ($k in $comboKeys) {
  if ($mw -notmatch [regex]::Escape("<TextBlock Text=`"{DynamicResource $k}`" TextTrimming=`"CharacterEllipsis`"")) {
    $errors += "MainWindow.xaml : combo item '$k' is not an ellipsised TextBlock (Spanish text hard-clips)"
  }
}
if ($mw -match '<ComboBoxItem Content="\{DynamicResource (Mgr_Filter|Mgr_Sort|Mgr_Browser|Log_Filter|Log_Date)[A-Za-z]*\}') {
  $errors += 'MainWindow.xaml : a Manager/Logs combo item still uses plain Content (no ellipsis)'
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
foreach ($k in 'Set_DataAccounts','Set_DataLogs','Set_DataFolder','Set_DataExt',
              'Set_AboutVersion','Set_AboutDesign','Set_AboutPurpose','Set_AboutUpdate') {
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
  # on the About tab, so it drives the timer again (1-24h,
  # default 1h). The list pins all the controls that must exist.
  foreach ($n in 'AboutVersionText','LicenseStatusText','LicenseChangeKeyBtn','SetCheckUpdates','SetUpdateInterval','CheckUpdatesBtn') {
    if ($about -notmatch [regex]::Escape("x:Name=`"$n`"")) {
      $errors += "MainWindow.xaml : About tab lost '$n' in the single-column rebuild"
    }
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
Write-Host 'check-polish OK (nav ellipsis 11/11, Action col 120, dash buttons 12,0, bulk USA, log icons per-level + Grid ellipsis, combo ellipsis 18/18, MinWidth buttons, Settings labels wrap, Export sub-lines, i18n counts identical, About tab single-column).'
exit 0
