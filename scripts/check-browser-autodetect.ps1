# Browser auto-detect audit (v0.29, Item 1, part of the local-first gate).
# Shoaib's order: the laptop's installed browsers must detect
# themselves — the Create / Bulk / Multi-Window browser dropdowns
# were a FIXED list (BuiltIn / Edge / Chrome / Firefox) while the
# Browser Options page already detected what is installed.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Detection is GENERIC, not a name list: BrowserService scans
#     the StartMenuInternet registry (HKLM + HKCU — every browser
#     Windows knows about, named or unknown) AND the install roots
#     (Program Files / Program Files (x86) / LocalAppData /
#     LocalAppData\Programs) for the Chromium layout. BOTH sources
#     are called from DetectInstalled.
#  2. The named list still covers Brave, Opera (+ Opera GX), Vivaldi,
#     Arc and Dodo (standard install paths) — identification only.
#  3. The browser pickers carry NO fixed XAML items: CrBrowserCombo,
#     BulkBrowserCombo, LaunchBrowserCombo (scoped) + AddBrowserCombo,
#     DefaultBrowserCombo, SetDefaultBrowser are filled from
#     detection (RefreshBrowserCombos, called from RefreshBrowsers,
#     BuiltIn first).
#  4. An UNKNOWN Chromium browser passes: the generic scan enumerates
#     *.exe under an Application folder and ClassifyExe gives an
#     unknown exe a Kind from its own filename instead of dropping
#     it — but only REAL browsers reach the list: every candidate
#     passes IsRealBrowser (known browser exe name, or "browser" in
#     the version resource) — check-browser-realonly.ps1 owns that
#     rule (v0.29 fix: VLC/WinRAR/OneDrive/dotnet/Wispr Flow/IE were
#     listing as browsers).
#  5. No-browser fallback: CrNoBrowserNote + BulkNoBrowserNote exist
#     in the XAML (Collapsed by default) and the Cr_NoBrowserNote key
#     exists in all four Strings files; i18n counts identical.
#  6. Flow wiring: OpenAccountAsync routes CDP fill AND the extension
#     pending-fill through BrowserService.IsExternalBrowser (any
#     detected browser, not the old Edge/Chrome/Firefox trio); the
#     CDP launcher and BrowserService.OpenAccount match a browser by
#     Kind OR Name, so an unknown Kind resolves to its exe.
#  7. Recommendation order is Firefox -> Edge -> Chrome -> Brave ->
#     Opera -> Vivaldi -> Arc -> Dodo -> first other detected.
#  8. Firefox stays the BiDi route: only firefox.exe classifies as
#     the Firefox engine, and the CDP launcher still launches it with
#     -no-remote (BiDi discovery, v0.28) — a new Chromium Kind must
#     never be mistaken for Firefox.
#  9. Faded "Not detected" rows for the 7 logo kinds ONLY (v0.42 —
#     Shoaib's order, 2026-12-01; SUPERSEDES v0.33's "no rows ever"):
#     the Browsers list shows Built-in + detected browsers, then the
#     seven logo kinds (Firefox, Edge, Chrome, Brave, Opera, Vivaldi,
#     DuckDuckGo) that are NOT installed as faded rows — greyed logo
#     (BrowserLogoService.GetLogo(kind, detected: false)), "Not
#     detected" pill (Br_NotDetected key in all 4 Strings files),
#     IsDetected = false, em-dash path. The rows come from
#     BrowserLogoService.LogoKinds — NEVER from a KnownBrowserCatalog
#     (that method must not exist in BrowserService). Kinds without a
#     logo asset (Opera GX, Arc, ...) get NO faded row.
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern — fixed XAML items back in CrBrowserCombo, the registry
# scan unplugged from DetectInstalled, a named Brave path removed,
# the generic Application-folder scan removed, the old 3-name
# gate back in OpenAccountAsync, and the v0.33 pattern (faded rows
# removed, Br_NotDetected key removed, KnownBrowserCatalog back).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$svc = Get-Content -Raw (Join-Path $src 'Services/BrowserService.cs')
$cdp = Get-Content -Raw (Join-Path $src 'Services/CdpBrowserService.cs')
$main = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$xaml = Get-Content (Join-Path $src 'MainWindow.xaml')
$sxEn = Get-Content -Raw (Join-Path $src 'Strings/Strings.en.xaml')

if ($Negative) {
  # Old pattern: fixed items back in the Create combo.
  $xaml = @($xaml | ForEach-Object {
    if ($_ -match 'x:Name="CrBrowserCombo"') { $_ -replace '<ComboBox x:Name="CrBrowserCombo"/>', '<ComboBox x:Name="CrBrowserCombo"><ComboBoxItem Content="BuiltIn" IsSelected="True"/><ComboBoxItem Content="Edge"/><ComboBoxItem Content="Chrome"/><ComboBoxItem Content="Firefox"/></ComboBox>' }
    else { $_ }
  })
  # Old pattern: registry scan unplugged from DetectInstalled.
  $svc = $svc -replace 'foreach \(var b in DetectFromStartMenuInternet\(\)\) Add\(b\);', '// registry scan removed (old pattern)'
  # Old pattern: Brave path gone from the named list.
  $svc = $svc -replace 'BraveSoftware\\Brave-Browser\\Application\\brave\.exe', 'BraveSoftware\REMOVED.exe'
  # Old pattern: generic Application-folder scan removed.
  $svc = $svc -replace 'Directory\.GetFiles\(appDir, "\*\.exe"\)', 'new string[0]'
  # Old pattern: the 3-name gate back in OpenAccountAsync (CDP site).
  $main = $main -replace 'BrowserService\.IsExternalBrowser\(a\.Browser\)', '(a.Browser == "Edge" || a.Browser == "Chrome" || a.Browser == "Firefox")'
  # Old pattern (v0.33 rule 9, superseded by v0.42): the faded
  # not-detected rows removed, the Br_NotDetected key removed, and
  # the KnownBrowserCatalog method back in BrowserService.
  $main = $main -replace 'foreach \(var kind in BrowserLogoService\.LogoKinds\)', '// faded rows removed (old v0.33 pattern)'
  $sxEn = $sxEn -replace 'x:Key="Br_NotDetected"', 'x:Key="Br_NotDetected_REMOVED"'
  $svc = $svc -replace 'public static string DisplayNameForKind\(string kind\)', 'public static List<object> KnownBrowserCatalog() { return null; } public static string DisplayNameForKind(string kind)'
}

# 1. Generic detection: registry + install-root scan, both wired in.
if ($svc -notmatch 'StartMenuInternet') { $errors += "BrowserService: no StartMenuInternet registry scan — unknown browsers are invisible (v0.29 Item 1)" }
if ($svc -notmatch 'SOFTWARE\\Clients\\StartMenuInternet') { $errors += "BrowserService: StartMenuInternet registry path missing" }
if ($svc -notmatch 'ScanInstallRootsForChromium') { $errors += "BrowserService: no generic install-root scan — unknown Chromium browsers are invisible (v0.29 Item 1)" }
$diStart = $svc.IndexOf('public List<InstalledBrowser> DetectInstalled()')
$diEnd = $svc.IndexOf('public string ProfileDirFor(', $diStart)
if ($diStart -lt 0 -or $diEnd -le $diStart) { $errors += "BrowserService: DetectInstalled body not found" }
else {
  $diBody = $svc.Substring($diStart, $diEnd - $diStart)
  if ($diBody -notmatch 'DetectFromStartMenuInternet\(\)') { $errors += "BrowserService: DetectInstalled never calls the registry scan — detection is name-list-only (v0.29 Item 1)" }
  if ($diBody -notmatch 'ScanInstallRootsForChromium\(\)') { $errors += "BrowserService: DetectInstalled never calls the install-root scan — detection is name-list-only (v0.29 Item 1)" }
  if ($diBody -notmatch 'CanonicalKindOrder') { $errors += "BrowserService: DetectInstalled does not order by CanonicalKindOrder (Firefox first, unknowns last)" }
}
# 2. Named browsers: Brave / Opera / Vivaldi / Arc / Dodo install paths present.
foreach ($p in 'Brave-Browser\\Application\\brave\.exe', 'Opera\\opera\.exe', 'Vivaldi\\Application\\vivaldi\.exe', 'Programs\\Arc\\Arc\.exe', 'Dodo\\Application\\dodo\.exe') {
  if ($svc -notmatch $p) { $errors += "BrowserService: named-browser install path '$p' missing (v0.29 Item 1)" }
}
# 3. No fixed items in the six browser pickers; filled from detection.
foreach ($n in 'CrBrowserCombo', 'BulkBrowserCombo', 'LaunchBrowserCombo', 'AddBrowserCombo', 'DefaultBrowserCombo', 'SetDefaultBrowser') {
  $line = @($xaml | Where-Object { $_ -match [regex]::Escape("x:Name=`"$n`"") })
  if ($line.Count -eq 0) { $errors += "MainWindow.xaml: combo '$n' not found" }
  elseif ($line -match 'ComboBoxItem') { $errors += "MainWindow.xaml: combo '$n' still carries fixed ComboBoxItems — it must be filled from detection (v0.29 Item 1)" }
}
if ($main -notmatch 'private void RefreshBrowserCombos\(') { $errors += "MainWindow: RefreshBrowserCombos missing — nothing fills the browser pickers from detection" }
$rbStart = $main.IndexOf('private void RefreshBrowsers()')
$fcStart = $main.IndexOf('private void RefreshBrowserCombos(', $rbStart)
if ($rbStart -lt 0 -or $fcStart -le $rbStart) { $errors += "MainWindow: RefreshBrowsers / RefreshBrowserCombos methods not found in expected order" }
elseif ($main.Substring($rbStart, $fcStart - $rbStart) -notmatch 'RefreshBrowserCombos\(detected\)') { $errors += "MainWindow: RefreshBrowsers does not call RefreshBrowserCombos — the pickers never refresh from detection" }
if ($main -notmatch 'var kinds = new List<string> \{ "BuiltIn" \}') { $errors += "MainWindow: RefreshBrowserCombos does not put BuiltIn first" }
foreach ($n in 'CrBrowserCombo', 'BulkBrowserCombo', 'LaunchBrowserCombo', 'AddBrowserCombo', 'DefaultBrowserCombo', 'SetDefaultBrowser') {
  if ($main -notmatch [regex]::Escape("FillBrowserCombo($n,")) { $errors += "MainWindow: RefreshBrowserCombos does not fill '$n'" }
}
# 4. Unknown Chromium passes: any exe under Application/, unknown exe gets a Kind.
if ($svc -notmatch 'Directory\.GetFiles\(appDir, "\*\.exe"\)') { $errors += "BrowserService: generic scan does not enumerate *.exe under an Application folder — unknown Chromium browsers are dropped (v0.29 Item 1)" }
if ($svc -notmatch '_ => \(DisplayNameForUnknownExe\(file\), KindForUnknownExe\(file\)\)') { $errors += "BrowserService: ClassifyExe has no unknown-exe arm — an unlisted Chromium browser gets no Kind (v0.29 Item 1)" }
# 5. No-browser fallback note.
foreach ($n in 'CrNoBrowserNote', 'BulkNoBrowserNote') {
  $line = @($xaml | Where-Object { $_ -match [regex]::Escape("x:Name=`"$n`"") })
  if ($line.Count -eq 0) { $errors += "MainWindow.xaml: note '$n' missing — no-browser state is silent (v0.29 Item 1)" }
  elseif ($line -notmatch 'Visibility="Collapsed"') { $errors += "MainWindow.xaml: note '$n' must start Collapsed (shown only when no browser is detected)" }
}
$counts = @{}
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  $counts[$lang] = ([regex]::Matches($dict, 'x:Key="')).Count
  if ($dict -notmatch 'x:Key="Cr_NoBrowserNote"') { $errors += "Strings.$lang.xaml: Cr_NoBrowserNote missing (v0.29 Item 1)" }
}
if (($counts.Values | Select-Object -Unique).Count -ne 1) { $errors += "i18n counts differ across languages: $(($counts.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ', ')" }
# 6. Flow wiring: any detected browser reaches CDP / extension fill.
$extUses = ([regex]::Matches($main, 'BrowserService\.IsExternalBrowser\(a\.Browser\)')).Count
if ($extUses -lt 2) { $errors += "MainWindow: IsExternalBrowser gate appears $extUses x in OpenAccountAsync — expected 2 (CDP + extension pending-fill)" }
if ($main -match '\(a\.Browser == "Edge" \|\| a\.Browser == "Chrome" \|\| a\.Browser == "Firefox"\)') { $errors += "MainWindow: old 3-name browser gate still present in OpenAccountAsync — new browsers never reach CDP/extension fill (v0.29 Item 1)" }
if ($cdp -notmatch 'b\.Name\.Equals\(browserKind') { $errors += "CdpBrowserService: LaunchAsync does not match by Name as well as Kind — an unknown Kind never resolves to its exe" }
if ($svc -notmatch 'b\.Name\.Equals\(a\.Browser') { $errors += "BrowserService: OpenAccount does not match by Name as well as Kind" }
# 7. Recommendation order: Firefox -> Edge -> Chrome -> Brave.
$recStart = $main.IndexOf('private string RecommendedCreateBrowser()')
$recEnd = $main.IndexOf('private bool IsEdgeInstalled()', $recStart)
if ($recStart -lt 0 -or $recEnd -le $recStart) { $errors += "MainWindow: RecommendedCreateBrowser body not found" }
else {
  $recBody = $main.Substring($recStart, $recEnd - $recStart)
  $order = @('"Firefox"', '"Edge"', '"Chrome"', '"Brave"')
  $prev = -1
  foreach ($k in $order) {
    $idx = $recBody.IndexOf($k)
    if ($idx -lt 0) { $errors += "MainWindow: RecommendedCreateBrowser never recommends $k" }
    elseif ($idx -le $prev) { $errors += "MainWindow: RecommendedCreateBrowser order wrong — $k is out of place (Firefox -> Edge -> Chrome -> Brave)" }
    $prev = $idx
  }
  if ($recBody -notmatch 'kinds\[0\]') { $errors += "MainWindow: RecommendedCreateBrowser has no first-other-detected fallback — an unknown-only install falls back to BuiltIn" }
}
# 8. Firefox stays the BiDi route.
if ($svc -notmatch 'IsFirefoxBrowser\(string\? browser\)') { $errors += "BrowserService: IsFirefoxBrowser helper missing" }
if ($cdp -notmatch '"Firefox" => \$"-no-remote') { $errors += "CdpBrowserService: Firefox launch lost its -no-remote BiDi args — a Chromium Kind could be mistaken for Firefox (v0.29 Item 1)" }
# 9. Faded "Not detected" rows for the 7 logo kinds ONLY (v0.42 —
# Shoaib's order, 2026-12-01; supersedes v0.33's "no rows ever").
$rbStart9 = $main.IndexOf('private void RefreshBrowsers()')
$fcStart9 = $main.IndexOf('private void RefreshBrowserCombos(', $rbStart9)
if ($rbStart9 -lt 0 -or $fcStart9 -le $rbStart9) { $errors += "MainWindow: RefreshBrowsers body not found for the not-detected check (v0.42 rule 9)" }
else {
  $rbBody = $main.Substring($rbStart9, $fcStart9 - $rbStart9)
  if ($rbBody -notmatch 'BrowserLogoService\.LogoKinds') { $errors += "MainWindow: RefreshBrowsers never iterates BrowserLogoService.LogoKinds — the faded not-detected rows are missing (v0.42 rule 9)" }
  if ($rbBody -notmatch 'Br_NotDetected') { $errors += "MainWindow: RefreshBrowsers never uses Br_NotDetected — the faded rows have no 'Not detected' pill (v0.42 rule 9)" }
  if ($rbBody -notmatch 'GetLogo\(kind, detected: false\)') { $errors += "MainWindow: faded rows must use the greyed logo (GetLogo(kind, detected: false)) — v0.42 rule 9" }
  if ($rbBody -notmatch 'IsDetected = false') { $errors += "MainWindow: faded rows must set IsDetected = false (the template fades them) — v0.42 rule 9" }
  if ($rbBody -match 'KnownBrowserCatalog') { $errors += "MainWindow: RefreshBrowsers still uses KnownBrowserCatalog — the not-detected rows must come from BrowserLogoService.LogoKinds (v0.42 rule 9)" }
}
if ($svc -match 'KnownBrowserCatalog') { $errors += "BrowserService: KnownBrowserCatalog still exists — it existed only to feed not-detected rows (v0.33 rule 9)" }
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  # 'en' uses the in-memory $sxEn (the -Negative mutation rewrites
  # it); the others are read fresh — the negative only mutates 'en'.
  $dict9 = if ($lang -eq 'en') { $sxEn } else { Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml") }
  if ($dict9 -notmatch 'x:Key="Br_NotDetected"') { $errors += "Strings.$lang.xaml: Br_NotDetected key missing — the faded 'Not detected' rows need it (v0.42 rule 9)" }
}

if ($errors.Count -gt 0) {
  Write-Host "check-browser-autodetect FAILED ($($errors.Count) error(s)):"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-browser-autodetect OK (detection is generic: StartMenuInternet registry + install-root scan, both wired in; named Brave/Opera/Vivaldi/Arc/Dodo present; six pickers filled from detection, BuiltIn first; unknown Chromium exe gets a Kind; no-browser note + i18n $($counts['en'])x4; CDP/extension gates use IsExternalBrowser; recommendation Firefox first; Firefox stays BiDi; faded 'Not detected' rows for the 7 logo kinds only, v0.42 rule 9)."
