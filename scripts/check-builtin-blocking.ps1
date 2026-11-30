# Built-in blocking gate (v0.16 Task 8).
# Shoaib, 14:33 EST: installed Edge mein creation ratio SAHI hai
# (suspend/block nahi), built-in (WebView2) mein 2 try dono block.
# Dono ka core ek hi Chromium hai — farq profile/flags/state ka hai.
# The fix brings the built-in path as close to installed Edge as the
# app can, and falls back to installed Edge when built-in still blocks.
#
# Honest boundaries (NOT fixes, never to be "done" here): the built-in
# browser is ALREADY 100% Microsoft Edge engine (WebView2 = Edge
# Chromium runtime) — there is no Chrome engine to swap in, Firefox
# Gecko cannot be embedded on desktop, and NO 90% promise: a block is
# Microsoft-side signals, only his PC proves the rate.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. UA DYNAMIC: the UA comes from the version actually on this PC
#     (WebView2 runtime first, installed Edge second, frozen 158 only
#     as last resort) — Services/DesktopUserAgent.Resolve picks it and
#     BrowserWindow calls GetAvailableBrowserVersionString. No frozen
#     "Chrome/158" literal may live in BrowserWindow.xaml.cs (the
#     frozen string lives ONLY in DesktopUserAgent.cs as the fallback).
#  2. UA SINGLE SOURCE: ApplyDesktopUserAgent is the only setter and
#     is called on all 3 init paths (new tab, proxy-fallback recreate,
#     lazy init) — exactly 3 ApplyDesktopUserAgent(wv) call sites.
#  3. PER-ACCOUNT PROFILE: ProfileDirFor isolates by the account's
#     email; a blank email gets a unique "_blank-<guid>" session dir
#     (never the bare Profiles\<Browser>\ parent, never shared);
#     EnvProfileDir only appends "-px<hash>" to THIS account's own
#     folder (never another account's).
#  4. PER-ACCOUNT IP ON BUILT-IN: the proxy is resolved BEFORE the
#     window is created (OpenAccountAsync), from the per-attempt IP
#     mode (single: CrIpModeCombo, bulk: entry.IpMode), and the
#     WebView2 env args carry it (--proxy-server= / --no-proxy-server).
#  5. NO AUTOMATION TELLS in the built-in path: no remote-debugging
#     port, no --headless, no --disable-blink-features, no
#     AutomationControlled, no AdditionalBrowserArguments — the env
#     args are proxy-only. (The CDP path DOES use --remote-debugging-
#     port — documented infobar, expected, and out of scope here.)
#  6. PACING JITTERED everywhere: built-in tick re-rolls 1700 +
#     Random(0,900) ms after every tick; CDP TickMinMs 1700 +
#     TickJitterMs 900; engine paceReady 900 + random*1600 ms before
#     Next. No fixed cadence anywhere.
#  7. BLOCK DETECTION + HONEST REPORTING: the engine's findBlockError
#     (+ BLOCK_RE) reports the page's own wording; BrowserWindow raises
#     FillBlocked with it; every MainWindow blocked log line names the
#     setup (BlockedContext: browser + UA version + IP mode); the
#     status text shows Bw_BlockedFmt with the exact text.
#  8. FIREFOX-FIRST creation order (0.08, verified): the recommended
#     browser is Firefox, then Edge, then Chrome, then BuiltIn;
#     ApplyRecommendedCreateBrowser runs at startup and single +
#     bulk creates read their own browser combos.
#  9. FALLBACK built-in -> installed Edge: a built-in FillBlocked
#     falls back to installed Edge (single: FallbackBuiltInBlockToEdge-
#     SingleAsync re-runs StartSignupAsync with "Edge"; bulk: the row
#     becomes Edge and StartBulkEntry re-runs), ONLY when Edge is
#     installed (IsEdgeInstalled guard), tells the user with the exact
#     block text (Msg_BuiltinBlockFallbackFmt + Title_BuiltinBlock-
#     Fallback dialog), and closes the dead built-in window (bulk:
#     the Closed hook skips OnBulkWindowClosed for fallback closes).
# 10. i18n: the 3 new keys exist in all 4 languages and the 4 files
#     have identical key counts.
# 11. The code-path test links the REAL DesktopUserAgent.cs (no copy).
# Negative test: run with -Negative to verify the script FAILs on
# the pre-Task-8 pattern (frozen UA, shared blank profile, fixed
# cadence, no fallback, no block context).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')
$bs = Get-Content -Raw (Join-Path $src 'Services/BrowserService.cs')
$mwcs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$ua = Get-Content -Raw (Join-Path $src 'Services/DesktopUserAgent.cs')
$cdp = Get-Content -Raw (Join-Path $src 'Services/CdpBrowserService.cs')
$engine = Get-Content -Raw (Join-Path $Root 'extension/fill-engine.js')

if ($Negative) {
  # Simulate the pre-Task-8 pattern: frozen UA only, no runtime
  # detection, blank email sharing the parent folder, a fixed 2.0 s
  # fill cadence, no block context, no Edge fallback.
  $bw = $bw.Replace('GetAvailableBrowserVersionString()', 'XXXNoRuntimeVersionXXX')
  $bw = $bw.Replace('DesktopUserAgent.Resolve(runtime, edge)', 'XXXNoResolveXXX')
  $bw = $bw.Replace('1700 + Random.Shared.Next(0, 900)', '2000')
  $bs = $bs.Replace('"_blank-" + Guid.NewGuid().ToString("N")[..8]', '""')
  $mwcs = $mwcs.Replace('BlockedContext(browser, ipModeOverride)', 'XXXNoContextXXX')
  $mwcs = $mwcs.Replace('FallbackBuiltInBlockToEdgeSingleAsync(window, ev, fill, displayName, browser, ipModeOverride, resolvedProxy, proxyResolved, warnOnFreeFailure)', 'XXXNoFallbackXXX')
  $mwcs = $mwcs.Replace('entry.Browser = "Edge";', 'XXXNoBulkFallbackXXX')
  $mwcs = $mwcs.Replace('OnBulkWindowClosed(entry, window.Outcome)', 'OnBulkWindowClosed(entry)')
  $ua = $ua.Replace('public static (string UserAgent, string Version, string Source) Resolve', 'XXXNoResolveMethodXXX')
}

# 1. UA dynamic — runtime version read, resolver used, frozen string
#    only in the service (never a Chrome/158 literal in BrowserWindow).
if ($bw -notmatch 'GetAvailableBrowserVersionString\(\)') {
  $errors += "BrowserWindow.xaml.cs : must read the WebView2 runtime version (CoreWebView2Environment.GetAvailableBrowserVersionString) — a frozen UA + a newer runtime is a mismatch tell"
}
if ($bw -notmatch 'DesktopUserAgent\.Resolve\(runtime, edge\)') {
  $errors += "BrowserWindow.xaml.cs : must resolve the UA through DesktopUserAgent.Resolve(runtime, edge) (runtime first, installed Edge second, frozen last)"
}
if ($bw -match 'Chrome/158') {
  $errors += "BrowserWindow.xaml.cs : frozen 'Chrome/158' literal must not live here — the frozen 158 string belongs ONLY in DesktopUserAgent.cs as the last-resort fallback"
}
if ($ua -notmatch 'public static \(string UserAgent, string Version, string Source\) Resolve\(string\? runtimeVersion, string\? installedEdgeVersion\)') {
  $errors += "DesktopUserAgent.cs : Resolve(runtimeVersion, installedEdgeVersion) missing (runtime -> edge -> frozen pick)"
}
if ($ua -notmatch 'FrozenVersion = "158\.0\.0\.0"') {
  $errors += "DesktopUserAgent.cs : frozen fallback version must stay 158.0.0.0 (the 0.13 value)"
}
if ($ua -notmatch 'IsFourPartVersion') {
  $errors += "DesktopUserAgent.cs : IsFourPartVersion missing — an invalid version must never build a broken UA"
}

# 2. UA single source — exactly 3 init paths pin it.
$uaCalls = ([regex]::Matches($bw, 'ApplyDesktopUserAgent\(wv\)')).Count
if ($uaCalls -ne 3) {
  $errors += "BrowserWindow.xaml.cs : ApplyDesktopUserAgent(wv) must be called on exactly 3 init paths (new tab, proxy-fallback recreate, lazy init) — found $uaCalls"
}
if ($bw -notmatch 'wv\.CoreWebView2\.Settings\.UserAgent = ResolveDesktopEdgeUserAgent\(\)') {
  $errors += "BrowserWindow.xaml.cs : ApplyDesktopUserAgent must set Settings.UserAgent from the resolved (dynamic) UA"
}

# 3. Per-account profile — email-isolated, blank unique, proxy
#    suffix only on the account's own folder.
if ($bs -notmatch 'Profiles", a\.Browser, safe') {
  $errors += "BrowserService.cs : ProfileDirFor must isolate by the account email (Profiles\<Browser>\<safe-email>)"
}
if ($bs -notmatch '"_blank-" \+ Guid\.NewGuid\(\)') {
  $errors += "BrowserService.cs : a blank email must get a unique '_blank-<guid>' session dir — the bare Profiles\<Browser>\ folder is the parent of every per-account profile and must never be a profile itself"
}
if ($bw -notmatch 'return _profileDir \+ "-px" \+ hex;') {
  $errors += "BrowserWindow.xaml.cs : EnvProfileDir must only append '-px<hash>' to THIS account's own folder (same account + same proxy = same folder, never another account's)"
}

# 4. Per-account IP on built-in — resolved before the window, from
#    the per-attempt mode, carried into the env args.
if ($mwcs -notmatch 'proxy = await ResolveProxyArgAsync\(ipModeOverride \?\? a\.IpMode\);') {
  $errors += "MainWindow.xaml.cs : OpenAccountAsync must resolve the proxy BEFORE creating the BrowserWindow, from ipModeOverride ?? a.IpMode"
}
if ($mwcs -notmatch 'StartSignupAsync\(fill, CrFirstName\.Text\.Trim\(\) \+ " " \+ CrLastName\.Text\.Trim\(\), ComboText\(CrBrowserCombo\), ComboText\(CrIpModeCombo\)\)') {
  $errors += "MainWindow.xaml.cs : single create must pass its own IP mode (ComboText(CrIpModeCombo)) into StartSignupAsync"
}
if ($mwcs -notmatch 'StartSignupAsync\(fill, entry\.DisplayName, entry\.Browser, (ipModeOverride \?\? )?entry\.IpMode,') {
  $errors += "MainWindow.xaml.cs : bulk entries must pass their own IP mode (entry.IpMode) into StartSignupAsync"
}
if ($bw -notmatch '"--proxy-server=" \+ _proxyArg') {
  $errors += "BrowserWindow.xaml.cs : the WebView2 env args must carry the per-account proxy (--proxy-server=<arg>)"
}
if ($bw -notmatch '"--no-proxy-server"') {
  $errors += "BrowserWindow.xaml.cs : System IP must pass an explicit --no-proxy-server (a stale OS proxy must never leak in)"
}

# 5. No automation tells in the built-in path (env args proxy-only).
foreach ($tell in 'remote-debugging', '--headless', 'disable-blink-features', 'AutomationControlled', 'AdditionalBrowserArguments') {
  if ($bw -match [regex]::Escape($tell)) {
    $errors += "BrowserWindow.xaml.cs : automation tell '$tell' must not appear in the built-in path (installed Edge runs without it — the built-in window must too)"
  }
}

# 6. Pacing jittered everywhere (no fixed cadence).
if ($bw -notmatch '1700 \+ Random\.Shared\.Next\(0, 900\)') {
  $errors += "BrowserWindow.xaml.cs : the fill tick must re-roll to 1700 + Random(0,900) ms after every tick (a fixed cadence is a machine tell)"
}
if ($cdp -notmatch 'TickMinMs = 1700' -or $cdp -notmatch 'TickJitterMs = 900') {
  $errors += "CdpBrowserService.cs : CDP ticks must jitter the same way (TickMinMs 1700 + TickJitterMs 900)"
}
if ($engine -notmatch 'paceMs = 900 \+ Math\.floor\(Math\.random\(\) \* 1600\)') {
  $errors += "fill-engine.js : paceReady must wait a random 900-2500 ms after a field write before Next (fixed timing is a machine tell)"
}

# 7. Block detection + honest reporting.
if ($engine -notmatch 'function findBlockError\(\)' -or $engine -notmatch 'BLOCK_RE = /') {
  $errors += "fill-engine.js : findBlockError + BLOCK_RE missing (the block must be detected from the page's own wording)"
}
if ($bw -notmatch 'FillBlocked\?\.Invoke\(this, new FillBlockedEventArgs\(_originalEmail, blocked\)\)') {
  $errors += "BrowserWindow.xaml.cs : a detected block must raise FillBlocked with the exact page text (once per window)"
}
if ($mwcs -notmatch 'BlockedContext\(browser, ipModeOverride\)') {
  $errors += "MainWindow.xaml.cs : the single-create blocked log must name the setup via BlockedContext(browser, ipModeOverride)"
}
if ($mwcs -notmatch 'BlockedContext\("BuiltIn", entry\.IpMode\)' -and $mwcs -notmatch 'BlockedContext\(entry\.Browser, entry\.IpMode\)') {
  $errors += "MainWindow.xaml.cs : the bulk blocked log must name the setup via BlockedContext (browser + UA + IP mode)"
}
if ($mwcs -notmatch 'private static string BlockedContext\(string browser, string\? ipMode\)') {
  $errors += "MainWindow.xaml.cs : BlockedContext(browser, ipMode) helper missing (browser + desktop Edge UA version + IP mode)"
}
if ($mwcs -notmatch 'Built-in browser opened for \{a\.Email\} \(desktop Edge UA \{BrowserWindow\.EffectiveEdgeVersion\}\)') {
  $errors += "MainWindow.xaml.cs : the built-in open log must record the UA version in effect (BrowserWindow.EffectiveEdgeVersion)"
}

# 8. Firefox-first creation order (0.08, verified — not changed here).
$rec = [regex]::Match($mwcs, 'private string RecommendedCreateBrowser\(\)\s*\{.*?\n    \}', [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
if ($rec -eq '') {
  $errors += "MainWindow.xaml.cs : RecommendedCreateBrowser() not found"
} else {
  $fi = $rec.IndexOf('"Firefox"'); $ei = $rec.IndexOf('"Edge"'); $ci = $rec.IndexOf('"Chrome"'); $bi = $rec.IndexOf('"BuiltIn"')
  if ($fi -lt 0 -or $ei -lt 0 -or $ci -lt 0 -or $bi -lt 0 -or -not ($fi -lt $ei -and $ei -lt $ci -and $ci -lt $bi)) {
    $errors += "MainWindow.xaml.cs : RecommendedCreateBrowser must order Firefox, then Edge, then Chrome, then BuiltIn (his test: Firefox blocked least)"
  }
}
if ($mwcs -notmatch 'SafeStartupStep\("RecommendedBrowser", \(\) => \{ ApplyRecommendedCreateBrowser\(\);') {
  $errors += "MainWindow.xaml.cs : ApplyRecommendedCreateBrowser must run at startup (the Firefox-first default must actually land in the Create combos)"
}
if ($mwcs -notmatch 'SetComboByContent\(CrBrowserCombo, rec\);') {
  $errors += "MainWindow.xaml.cs : ApplyRecommendedCreateBrowser must set the single-create browser combo"
}
if ($mwcs -notmatch 'SetComboByContent\(BulkBrowserCombo, rec\);') {
  $errors += "MainWindow.xaml.cs : ApplyRecommendedCreateBrowser must set the bulk browser combo"
}

# 9. Fallback built-in -> installed Edge (single + bulk).
if ($mwcs -notmatch 'private bool IsEdgeInstalled\(\)') {
  $errors += "MainWindow.xaml.cs : IsEdgeInstalled() guard missing — the fallback must only run when Edge is actually installed"
}
if ($mwcs -notmatch 'FallbackBuiltInBlockToEdgeSingleAsync\(window, ev, fill, displayName, browser, ipModeOverride, resolvedProxy, proxyResolved, warnOnFreeFailure\)') {
  $errors += "MainWindow.xaml.cs : a built-in block on a single create must call FallbackBuiltInBlockToEdgeSingleAsync"
}
if ($mwcs -notmatch 'await StartSignupAsync\(fill, displayName, "Edge", ipModeOverride, resolvedProxy, proxyResolved, warnOnFreeFailure\);') {
  $errors += 'MainWindow.xaml.cs : the single fallback must re-run the SAME creation in installed Edge (StartSignupAsync with "Edge")'
}
if ($mwcs -notmatch 'if \(!isBulk\) _ = FallbackBuiltInBlockToEdgeSingleAsync') {
  $errors += "MainWindow.xaml.cs : the single fallback must be skipped for bulk rows (bulk has its own fallback in StartBulkEntry — no double fallback)"
}
if ($mwcs -notmatch 'entry\.Browser = "Edge";') {
  $errors += "MainWindow.xaml.cs : the bulk fallback must set the row's browser to Edge (visible in the queue)"
}
if ($mwcs -notmatch '_ = StartBulkEntry\(entry, null, false\);') {
  $errors += "MainWindow.xaml.cs : the bulk fallback must re-run the entry through StartBulkEntry (same details, IP re-resolved from the entry's own mode)"
}
if ($mwcs -notmatch 'Msg_BuiltinBlockFallbackFmt') {
  $errors += "MainWindow.xaml.cs : the fallback must tell the user with the exact block text (Msg_BuiltinBlockFallbackFmt)"
}
if ($mwcs -notmatch 'Title_BuiltinBlockFallback') {
  $errors += "MainWindow.xaml.cs : the fallback dialog must use Title_BuiltinBlockFallback"
}
if ($mwcs -notmatch 'if \(_bulkFallbackClosing\.Remove\(window\)\) return; OnBulkWindowClosed\(entry, window\.Outcome\);') {
  $errors += "MainWindow.xaml.cs : a bulk window closed BY the fallback must not run OnBulkWindowClosed (that would mark the entry Failed while its Edge retry is Creating)"
}
if ($mwcs -notmatch 'no installed Edge was found, so there is no fallback') {
  $errors += "MainWindow.xaml.cs : no Edge installed must mean no fallback, logged plainly (never a silent dead end)"
}

# 10. i18n: the 3 new keys exist in all 4 languages, key counts identical.
$counts = @{}
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  $counts[$lang] = ([regex]::Matches($dict, 'x:Key="')).Count
  foreach ($key in 'Bulk_BlockedEdgeFallbackFmt', 'Msg_BuiltinBlockFallbackFmt', 'Title_BuiltinBlockFallback') {
    if ($dict -notmatch [regex]::Escape("x:Key=`"$key`"")) {
      $errors += "Strings.$lang.xaml : missing key $key (all 3 new keys must exist in all 4 languages)"
    }
  }
}
$distinct = ($counts.Values | Select-Object -Unique).Count
if ($distinct -ne 1) {
  $errors += "Strings : key counts differ across languages ($($counts['en'])/$($counts['ur'])/$($counts['bn'])/$($counts['es']) en/ur/bn/es)"
}

# 11. The code-path test links the REAL DesktopUserAgent.cs (no copy).
$testCsproj = Get-Content -Raw (Join-Path $Root 'tests/BuiltinBlockingTest/BuiltinBlockingTest.csproj')
if ($testCsproj -notmatch 'Services\\DesktopUserAgent\.cs') {
  $errors += "tests/BuiltinBlockingTest : the test project must link the real Services/DesktopUserAgent.cs (no copies)"
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-builtin-blocking NEGATIVE TEST FAILED: script passed on the pre-Task-8 pattern'; exit 1 }
  Write-Host "check-builtin-blocking negative test OK (script correctly fails on the pre-Task-8 pattern: $($errors.Count) error(s))."
  exit 0
}

if ($errors.Count -gt 0) {
  Write-Host "check-builtin-blocking FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-builtin-blocking OK (dynamic UA from runtime/Edge/frozen-158, single UA source on 3 init paths, per-account profiles + unique blank dirs, per-account IP on built-in, no automation tells, jittered pacing on all 3 drivers, block detection + BlockedContext reporting, Firefox-first order verified, built-in -> installed Edge fallback single + bulk with user notice, i18n $($counts['en']) keys x 4 identical, test links real DesktopUserAgent.cs)."
