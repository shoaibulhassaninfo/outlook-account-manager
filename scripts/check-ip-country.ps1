# IP-country auto-detect audit (v0.43, Item 15, part of the local-first gate).
# Shoaib's order (2026-12-01): Microsoft detects the country from the
# IP the signup runs on — so the tool detects the country from that
# SAME IP and uses it as the account's country.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Setting: AppSettings.AutoDetectCountry exists, default ON (true)
#     — old settings.json files without the key deserialize to true.
#     The checkbox exists on the Create form, the Bulk form AND in
#     Settings (parity rule), all three mirroring the one setting.
#  2. Country combos offer Bangladesh + India (Free IP only offers
#     US/GB/BD/IN, so a detected BD/IN country must be selectable).
#  3. Detection reflects the IP the browser will actually use:
#     System -> direct lookup; Custom -> lookup THROUGH the proxy
#     (HTTP(S) only — SOCKS5 short-circuits, HttpClient cannot speak
#     it); Free -> the proxy list's country, NO lookup.
#  4. Lookup: ip-api.com free endpoint, HTTP (NOT HTTPS — the free
#     tier answers {"status":"fail"} on HTTPS, verified 2026-12-01),
#     5 s timeout, one bare GET. PRIVACY: the request URL is exactly
#     the LookupUrl constant — no account data (no email, name, or
#     account fields) is ever sent; the service sees only the egress
#     IP it must see to geolocate.
#  5. Wiring: the detected country becomes data.country at Start
#     (OpenAccountAsync, after the proxy is resolved) and the forms
#     show it (detected label + combo set). Fallback: a failed lookup
#     keeps the manual/default country (United States) — creation is NEVER
#     blocked on a failed lookup.
#  6. Cache: detected countries are cached per session; a new IP mode
#     re-detects (new cache key); toggling the setting ON clears it.
#  7. IpCountryTest runs green (stubbed lookup, no network).
#  8. i18n: the 5 IpCountry_ keys exist in en (counts are pinned at
#     800 x 4 by check-license / check-vpn-tip / test-v042-ui.js).
# Negative test: run with -Negative to verify the script FAILS on the
# pre-0.43 pattern (no AutoDetectCountry setting, no lookup URL).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$svc = Get-Content -Raw (Join-Path $src 'Services/IpCountryService.cs')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$en = Get-Content -Raw (Join-Path $src 'Strings/Strings.en.xaml')

if ($Negative) {
  # Simulate the pre-0.43 tree: no auto-detect setting, no lookup.
  $models = $models.Replace('public bool AutoDetectCountry { get; set; } = true;', '')
  $svc = $svc.Replace('public const string LookupUrl = "http://ip-api.com/json/?fields=status,countryCode";', '')
  $svc = $svc.Replace('public static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(5);', '')
}

# 1. Setting exists, default ON; checkboxes on both forms + Settings.
if (-not $models.Contains('public bool AutoDetectCountry { get; set; } = true;')) { $errors += 'Models: AppSettings.AutoDetectCountry missing or not default-true (the setting must exist and default ON)' }
foreach ($box in 'CrAutoDetectCountry', 'BulkAutoDetectCountry', 'SetAutoDetectCountry') {
  if (-not $xaml.Contains("x:Name=`"$box`"")) { $errors += "MainWindow.xaml: $box checkbox missing (the auto-detect setting must exist on Create + Bulk + Settings)" }
}
if (-not $xaml.Contains('AutoDetectCountry_Checked')) { $errors += 'MainWindow.xaml: no AutoDetectCountry_Checked handler wired (the three checkboxes never sync the setting)' }
if (-not $mw.Contains('SetAutoDetectCountry.IsChecked = s.AutoDetectCountry;')) { $errors += 'MainWindow: LoadSettingsIntoUi does not set the Settings checkbox from the setting' }
if (-not $mw.Contains('CrAutoDetectCountry.IsChecked = s.AutoDetectCountry;')) { $errors += 'MainWindow: LoadSettingsIntoUi does not set the Create checkbox from the setting' }
if (-not $mw.Contains('BulkAutoDetectCountry.IsChecked = s.AutoDetectCountry;')) { $errors += 'MainWindow: LoadSettingsIntoUi does not set the Bulk checkbox from the setting' }
if (-not $mw.Contains('st.AutoDetectCountry = SetAutoDetectCountry.IsChecked == true;')) { $errors += 'MainWindow: SaveSettingsFromUi does not save AutoDetectCountry' }

# 2. Bangladesh + India are selectable on both country combos.
foreach ($combo in 'CrCountryCombo', 'BulkCountryCombo') {
  $start = $xaml.IndexOf("x:Name=`"$combo`"")
  if ($start -lt 0) { $errors += "MainWindow.xaml: $combo missing"; continue }
  $seg = $xaml.Substring($start, [Math]::Min(600, $xaml.Length - $start))
  foreach ($item in 'Bangladesh', 'India') {
    if (-not $seg.Contains("Content=`"$item`"")) { $errors += "MainWindow.xaml: $combo has no $item item (a detected BD/IN country cannot be the account country)" }
  }
  # 2b. (v0.44 Item 8, CORRECTED per Shoaib 2026-12-02) The combos
  # offer the FULL names Microsoft's DOB form shows — "United States"
  # / "United Kingdom" — NEVER the abbreviations "USA"/"UK".
  foreach ($item in 'United States', 'United Kingdom') {
    if (-not $seg.Contains("Content=`"$item`"")) { $errors += "MainWindow.xaml: $combo has no $item item (v0.44 Item 8 — the combo must offer the full name Microsoft's form shows)" }
  }
  if ($seg.Contains('Content="USA"') -or $seg.Contains('Content="UK"')) { $errors += "MainWindow.xaml: $combo still offers an abbreviated country (v0.44 Item 8 — USA/UK must not be offered)" }
}
foreach ($label in 'CrIpCountryText', 'BulkIpCountryText') {
  if (-not $xaml.Contains("x:Name=`"$label`"")) { $errors += "MainWindow.xaml: $label label missing (the detected country is never shown on the form)" }
}

# 3. Per-IP-mode detection.
if (-not $svc.Contains('mode.Equals("Free", StringComparison.OrdinalIgnoreCase)')) { $errors += 'IpCountryService: no Free-mode branch (the proxy list country must be used without a lookup)' }
if (-not $svc.Contains('return new DetectedCountry(freeName, "free-proxy", null);')) { $errors += 'IpCountryService: Free mode does not return the proxy-list country as free-proxy' }
if (-not $svc.Contains('StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)) return null;')) { $errors += 'IpCountryService: no SOCKS5 short-circuit (HttpClient cannot fetch through SOCKS — a fake country would be worse than none)' }
if (-not $svc.Contains('public static async Task<DetectedCountry?> DetectForStartAsync(')) { $errors += 'IpCountryService: DetectForStartAsync missing (Start-time resolution on the resolved proxy)' }
if (-not $svc.Contains('if (string.IsNullOrWhiteSpace(proxyArg)) mode = "System";')) { $errors += 'IpCountryService: a dead proxy does not fall back to a direct lookup (the browser uses System IP then — detection must match the IP actually used)' }

# 4. Lookup: HTTP ip-api, 5 s timeout, bare GET, privacy.
if (-not $svc.Contains('public const string LookupUrl = "http://ip-api.com/json/?fields=status,countryCode";')) { $errors += 'IpCountryService: LookupUrl is not the HTTP ip-api.com free endpoint (HTTPS answers {"status":"fail"} on the free tier — verified 2026-12-01)' }
# NOTE: the header comment mentions the HTTPS endpoint in prose (no
# quotes) — this pin only matches a QUOTED https://ip-api.com string
# literal in code, which would be a live HTTPS lookup.
if ($svc -match '"https://ip-api\.com') { $errors += 'IpCountryService: an HTTPS ip-api.com URL literal is present in code (the free tier fails on HTTPS — use the HTTP LookupUrl constant)' }
if (-not $svc.Contains('public static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(5);')) { $errors += 'IpCountryService: LookupTimeout is not 5 s (the item-15 spec timeout)' }
if (-not $svc.Contains('await http.GetAsync(LookupUrl, ct)')) { $errors += 'IpCountryService: the lookup does not GET exactly the LookupUrl constant (privacy: no account data may be added to the request)' }
if ($svc.Contains('LookupUrl + ') -or $svc.Contains('LookupUrl +')) { $errors += 'IpCountryService: the lookup URL is built up with extra data (privacy: the request must be the bare LookupUrl)' }

# 5. Wiring: Start-time override + form display.
if (-not $mw.Contains('IpCountryService.DetectForStartAsync(')) { $errors += 'MainWindow: OpenAccountAsync does not resolve the IP country at Start (the detected country never becomes data.country)' }
if (-not $mw.Contains('fill.Country = detected.DisplayName;')) { $errors += 'MainWindow: the detected country is never assigned to fill.Country' }
if (-not $mw.Contains('IP country could not be detected (')) { $errors += 'MainWindow: no fallback log line when detection fails (the user never learns the manual country was used)' }
if (-not $mw.Contains('RefreshIpCountryDisplayAsync')) { $errors += 'MainWindow: no form-display refresh (the detected country is never shown / never sets the combo)' }
if (-not ($mw -match 'if \(name == "CreateAccount"\) \{[^}]*RefreshIpCountryDisplayAsync\(\)')) { $errors += 'MainWindow: ShowPage does not refresh the IP country on the CreateAccount page' }
if (-not $mw.Contains('IpCountryService.DetectAsync(mode, proxyArg, proxyUser, proxyPass, freeCountry)')) { $errors += 'MainWindow: the form refresh does not call DetectAsync with the form IP mode' }

# 6. Cache: per-session, cleared on toggle-ON.
if (-not $svc.Contains('private static readonly Dictionary<string, DetectedCountry?> _cache')) { $errors += 'IpCountryService: no per-session cache (every tab show would re-run the lookup)' }
if (-not $svc.Contains('public static void ClearCache()')) { $errors += 'IpCountryService: ClearCache missing (toggling the setting ON cannot force a fresh attempt)' }
if (-not $mw.Contains('IpCountryService.ClearCache();')) { $errors += 'MainWindow: toggling auto-detect ON does not clear the cache' }

# 7. IpCountryTest runs green (skipped in negative mode — the static
#    replacements above are in-memory only, the files on disk are unchanged).
if (-not $Negative) {
  $testProj = Join-Path $Root 'tests\IpCountryTest\IpCountryTest.csproj'
  if (-not (Test-Path $testProj)) { $errors += 'tests/IpCountryTest/IpCountryTest.csproj missing' }
  else {
    $testOut = & dotnet run --project $testProj -c Release 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { $errors += "tests/IpCountryTest FAILED (see output above)`n$testOut" }
    elseif ($testOut -notmatch 'IpCountryTest OK') { $errors += "tests/IpCountryTest did not report OK`n$testOut" }
  }
}

# 8. i18n keys.
foreach ($key in 'IpCountry_AutoDetect', 'IpCountry_DetectedFmt', 'IpCountry_FailedFmt', 'IpCountry_RandomFree', 'IpCountry_UnsupportedFmt') {
  if (-not $en.Contains("x:Key=`"$key`"")) { $errors += "Strings.en: item-15 key $key missing (i18n count must be 800, not 795)" }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-ip-country NEGATIVE TEST FAILED: script passed on the pre-0.43 pattern'; exit 1 }
  Write-Host "check-ip-country negative test OK (script correctly fails on the pre-0.43 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-ip-country FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-ip-country OK (AutoDetectCountry default ON + checkboxes on Create/Bulk/Settings + BD/IN in both combos + per-IP-mode detection (System direct / Custom through-proxy / Free proxy-list country, no lookup) + SOCKS5 short-circuit + HTTP ip-api lookup, 5 s timeout, bare GET, no account data + Start-time wiring (fill.Country) + form display + per-session cache + IpCountryTest green + 5 i18n keys x4).'
