# Browser startup-setup screens audit (v0.21, Item 2, part of the local-first gate).
# Shoaib's live test: bulk-create from Edge opens Edge's own startup-setup
# screens (profile setup, Continue, permissions) before the signup page —
# the tool must handle them itself, then normal signup auto-fill runs.
# Two layers, both pinned here:
#   (1) LAUNCH FLAGS — first-run suppress flags wherever the app launches
#       a browser (BrowserService x3 sites + CDP launcher); Firefox has
#       no CLI flag, so its suppression is profile prefs (user.js).
#   (2) ENGINE — shared fill-engine.js 'setup' step: the browsers' own
#       welcome pages (edge://welcome, chrome://welcome, about:welcome)
#       are recognised and their Continue/Skip clicked (max 3, then
#       setupStuck so the user clicks by hand). URL-gated: a Continue /
#       Next on a Microsoft signup page is NEVER setup.
# BOUNDARY (standing): only the BROWSER's own setup screens. Microsoft
# human-verification steps (CAPTCHA / phone / OTP) stay MANUAL — no
# rule here may ever touch them, and the engine never clicks a
# Microsoft-page button as setup.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Chromium first-run flags: the shared ChromiumFirstRunFlags const
#     defines --no-first-run + --no-default-browser-check (+ the
#     --disable- spelling, ignored if unknown), and ALL FOUR launch
#     sites reference it: BrowserService OpenAccount, OpenBrowserToUrl,
#     OpenBrowserWithExtension, and CdpBrowserService LaunchAttemptAsync
#     (between --user-data-dir and --remote-debugging-port, so the
#     pinned substrings in check-cdp.ps1 still match).
#  2. Firefox prefs: WriteFirefoxFirstRunPrefs writes the three prefs
#     (homepage_override.mstone=ignore, homepage_welcome_url="", 
#     checkDefaultBrowser=false) to user.js, and is called from
#     BrowserService (OpenAccount + OpenBrowserToUrl) and the CDP
#     launcher — never overwriting an existing user.js value.
#  2b. Test stub mirror: tests/CdpAttachStage/Stubs.cs carries the
#     same const value + the prefs writer (the test links the real
#     CdpBrowserService.cs against that stub).
#  3. Engine: isSetupPage URL-gates on the three welcome pages ONLY;
#     findSetupButton prefers Continue over Skip; fillStep('setup')
#     caps at 3 clicks and reports setupStuck; detectStep returns
#     'setup' FIRST; isSetupPage + findSetupButton are exported.
#  4. No false positive: the setup URL regex names only the browsers'
#     welcome pages (no live.com / microsoft host in it), and the
#     node test covers signup/login pages carrying Continue/Next.
#  5. Both driver scripts (CDP + built-in) carry setupClicked /
#     setupStuck in R and handle step 'setup' via fillStep before
#     the watch-mode return.
#  6. C# tick handling: both drivers raise FillSetupHandled /
#     FillSetupStuck once each (reported flags), and MainWindow wires
#     both events at all four sites (single window + single CDP +
#     bulk window + bulk CDP).
#  7. i18n: Bw_SetupHandled + Bw_SetupStuck exist in all four
#     Strings files.
#  8. Node test: test-browser-setup.js runs green (12 cases: detect +
#     click + 3-click cap + Skip fallback + Continue-over-Skip +
#     no-button stuck + no false positive on signup/login/inbox +
#     nav-link guard + counter reset).
#  9. Mobile size (v0.21, Item 3): every browser window opens
#     phone-sized (360x780 portrait) — launch flags at all launch
#     sites (Chromium --window-size, Firefox -width/-height),
#     mobile portrait rects for the creation batch (TilingMath
#     ComputeMobileRects + TileMixedDetailed mobileRects on both
#     passes), built-in default 360x780. BOUNDARY: size only — the
#     desktop user agent never changes (no mobile UA string
#     anywhere); the stub mirror must match the real size consts.
# Negative test: run with -Negative to verify the script FAILS on
# the old pattern - no setup detection, no flags, no driver branch,
# no wiring, no mobile size flags, no mobile rects, built-in still
# 1100x750.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$engine = Get-Content -Raw (Join-Path $Root 'extension/fill-engine.js')
$browserSvc = Get-Content -Raw (Join-Path $src 'Services/BrowserService.cs')
$cdp = Get-Content -Raw (Join-Path $src 'Services/CdpBrowserService.cs')
$builtIn = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$tilingMath = Get-Content -Raw (Join-Path $src 'Services/TilingMath.cs')
$tilingSvc = Get-Content -Raw (Join-Path $src 'Services/WindowTilingService.cs')
$bwXaml = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml')
$bwCs = $builtIn
$ua = Get-Content -Raw (Join-Path $src 'Services/DesktopUserAgent.cs')
$test = Join-Path $Root 'scripts/test-browser-setup.js'

if ($Negative) {
  # Simulate the pre-0.21 pattern: no setup detection, no flags,
  # no driver branch, no wiring.
  $engine = $engine.Replace("if (isSetupPage()) return 'setup';", "if (false) return 'setup';")
  $browserSvc = $browserSvc.Replace('ChromiumFirstRunFlags} --new-window', 'ChromiumFirstRunFlagsX} --new-window')
  $cdp = $cdp.Replace('R.setupClicked=!!sr.setupClicked', 'R.setupClicked=false')
  $mw = $mw.Replace('FillSetupHandled +=', 'FillSetupHandledX +=')
  # Simulate the pre-Item-3 pattern: no mobile size flags, no
  # mobile rects, built-in still 1100x750.
  $browserSvc = $browserSvc.Replace('ChromiumMobileSizeFlags', 'ChromiumMobileSizeFlagsX')
  $cdp = $cdp.Replace('BrowserService.ChromiumMobileSizeFlags', 'BrowserService.ChromiumMobileSizeFlagsX')
  $tilingMath = $tilingMath.Replace('public static List<Rectangle> ComputeMobileRects', 'XXXNoMobileRectsXXX')
  $bwXaml = $bwXaml.Replace('Width="360" Height="780"', 'Width="1100" Height="750"')
  $mw = $mw.Replace('mobileRects: true', 'mobileRects: false')
}

# 1. Chromium first-run flags: const + all four launch sites.
# Count-based: the const reference must appear at all three
# BrowserService sites and the one CDP site (a plain -match would
# pass if only ONE site kept the flags).
if ($browserSvc -notmatch 'public const string ChromiumFirstRunFlags\s*=\s*"\s*--no-first-run --no-default-browser-check --disable-default-browser-check"') {
  $errors += 'BrowserService.ChromiumFirstRunFlags const missing or wrong (expected --no-first-run + --no-default-browser-check + --disable-default-browser-check)'
}
$bsFlagCount = ([regex]::Matches($browserSvc, '\{ChromiumFirstRunFlags\}')).Count
if ($bsFlagCount -ne 5) { $errors += "BrowserService references ChromiumFirstRunFlags at $bsFlagCount site(s), expected 5 (OpenAccount alias + OpenAccount default + OpenBrowserToUrl alias + OpenBrowserToUrl default + OpenBrowserWithExtension)" }
$cdpFlagCount = ([regex]::Matches($cdp, '\{BrowserService\.ChromiumFirstRunFlags\}')).Count
if ($cdpFlagCount -ne 2) { $errors += "CdpBrowserService references BrowserService.ChromiumFirstRunFlags at $cdpFlagCount site(s), expected 2 (LaunchAttemptAsync + BuildDuckDuckGoLaunchArgs, v0.38)" }

# 2. Firefox prefs: helper + three prefs + all three call sites.
if ($browserSvc -notmatch 'public static void WriteFirefoxFirstRunPrefs\(string profileDir\)') {
  $errors += 'BrowserService.WriteFirefoxFirstRunPrefs helper missing'
}
foreach ($pref in @('browser\.startup\.homepage_override\.mstone', 'startup\.homepage_welcome_url', 'browser\.shell\.checkDefaultBrowser')) {
  if ($browserSvc -notmatch $pref) { $errors += "Firefox first-run pref missing from WriteFirefoxFirstRunPrefs: $pref" }
}
if ($browserSvc -notmatch 'WriteFirefoxFirstRunPrefs\(profile\)') {
  $errors += 'BrowserService never calls WriteFirefoxFirstRunPrefs(profile) (Firefox launch sites)'
}
$bsPrefCalls = ([regex]::Matches($browserSvc, 'WriteFirefoxFirstRunPrefs\(profile\)')).Count
if ($bsPrefCalls -ne 2) { $errors += "BrowserService calls WriteFirefoxFirstRunPrefs(profile) at $bsPrefCalls site(s), expected 2 (OpenAccount + OpenBrowserToUrl)" }
if ($cdp -notmatch 'BrowserService\.WriteFirefoxFirstRunPrefs\(attemptDir\)') {
  $errors += 'CdpBrowserService never calls WriteFirefoxFirstRunPrefs(attemptDir) (CDP Firefox launch)'
}
# 2b. Test stub mirror: tests/CdpAttachStage links the REAL
# CdpBrowserService.cs against a STUB BrowserService — the stub's
# ChromiumFirstRunFlags value must equal the real const and the stub
# must carry WriteFirefoxFirstRunPrefs, or the attach-stage test
# compiles different launch args than the shipped app.
$stub = Get-Content -Raw (Join-Path $Root 'tests/CdpAttachStage/Stubs.cs')
if ($stub -notmatch 'public const string ChromiumFirstRunFlags =\s*"\s*--no-first-run --no-default-browser-check --disable-default-browser-check"') {
  $errors += 'tests/CdpAttachStage/Stubs.cs ChromiumFirstRunFlags does not match the real BrowserService const (stub drift — the attach-stage test would compile different launch args)'
}
if ($stub -notmatch 'public static void WriteFirefoxFirstRunPrefs\(string profileDir\)') {
  $errors += 'tests/CdpAttachStage/Stubs.cs lacks WriteFirefoxFirstRunPrefs (stub drift — the linked CdpBrowserService.cs would not compile in the test)'
}

# 3. Engine: URL gate, button finder, fillStep branch, detectStep first, exports.
# NOTE: the gate is checked with literal Contains() on the extracted
# SETUP_URL_RE line, not a backslash regex — the line's own text is
# full of escaped slashes (:\/\/) and a regex here is a quoting trap.
$setupLine = ($engine -split "`n" | Where-Object { $_ -match 'var SETUP_URL_RE =' }) -join ' '
if (-not $setupLine) {
  $errors += 'fill-engine.js SETUP_URL_RE line not found'
} else {
  if (-not $setupLine.Contains('edge') -or -not $setupLine.Contains('chrome')) {
    $errors += 'fill-engine.js SETUP_URL_RE does not gate on edge://welcome / chrome://welcome'
  }
  if (-not $setupLine.Contains('about:welcome')) {
    $errors += 'fill-engine.js SETUP_URL_RE does not gate on about:welcome'
  }
  # 4. No false positive: the setup URL regex must name only the
  # browsers' welcome pages — never a Microsoft host.
  foreach ($bad in @('live.com', 'microsoft', 'outlook')) {
    if ($setupLine.Contains($bad)) { $errors += "SETUP_URL_RE matches a Microsoft host ($bad) — a signup Continue could be clicked as setup" }
  }
}
if ($engine -notmatch 'function isSetupPage\(\)') { $errors += 'fill-engine.js isSetupPage() missing' }
if ($engine -notmatch 'function findSetupButton\(\)') { $errors += 'fill-engine.js findSetupButton() missing' }
if ($engine -notmatch "if \(isSetupPage\(\)\) return 'setup';") {
  $errors += "fill-engine.js detectStep() does not return 'setup' first (setup page could be mistaken for a signup step)"
}
if ($engine -notmatch "if \(step === 'setup'\)") { $errors += "fill-engine.js fillStep() has no 'setup' branch" }
if ($engine -notmatch 'if \(setupClicks >= 3\)') { $errors += "fill-engine.js setup branch has no 3-click cap" }
if ($engine -notmatch 'res\.setupStuck = true') { $errors += 'fill-engine.js setup branch never reports setupStuck' }
if ($engine -notmatch 'SETUP_CONTINUE_RE') { $errors += 'fill-engine.js has no Continue-first button pattern' }
if ($engine -notmatch 'SETUP_SKIP_RE') { $errors += 'fill-engine.js has no Skip fallback pattern' }
if ($engine -notmatch 'isSetupPage: isSetupPage') { $errors += 'fill-engine.js does not export isSetupPage' }
if ($engine -notmatch 'findSetupButton: findSetupButton') { $errors += 'fill-engine.js does not export findSetupButton' }
# v0.34 (REBUILD): the typing chain is DELETED, so there is no
# typing-chain wait at all — no step (setup included) can ever wait
# on a chain. The pin below proves no isTypingActive remnant survives
# in the engine; the v0.27 scoped-guard pin is retired with the chain.
if ($engine -match 'isTypingActive') { $errors += "fill-engine.js still contains isTypingActive (the typing chain is deleted in v0.34 — no step may wait on it)" }

# 5. Both driver scripts handle step 'setup' before watch mode.
foreach ($pair in @(@{ Name = 'CdpBrowserService.FillDriverScript'; Text = $cdp }, @{ Name = 'BrowserWindow.FillDriverScript'; Text = $builtIn })) {
  if ($pair.Text -notmatch 'setupClicked:false,setupStuck:false') {
    $errors += "$($pair.Name) R init lacks setupClicked/setupStuck"
  }
  if ($pair.Text -notmatch "if\(step==='setup'\)\{var sr=E\.fillStep\(step,d\);R\.setupClicked=!!sr\.setupClicked;R\.setupStuck=!!sr\.setupStuck;") {
    $errors += "$($pair.Name) has no 'setup' branch calling fillStep before the watch-mode return"
  }
}

# 6. C# tick handling: once-only raise on both drivers + wiring at all four MainWindow sites.
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $builtIn })) {
  if ($pair.Text -notmatch 'public event EventHandler\? FillSetupHandled;') {
    $errors += "$($pair.Name) FillSetupHandled event missing"
  }
  if ($pair.Text -notmatch 'public event EventHandler\? FillSetupStuck;') {
    $errors += "$($pair.Name) FillSetupStuck event missing"
  }
  if ($pair.Text -notmatch '_setupReported') { $errors += "$($pair.Name) has no _setupReported once-only flag" }
  if ($pair.Text -notmatch '_setupStuckReported') { $errors += "$($pair.Name) has no _setupStuckReported once-only flag" }
  if ($pair.Text -notmatch 'if \(step == "setup"\)') { $errors += "$($pair.Name) tick has no step == setup branch" }
}
# v0.43 (Item 11 — double-log dedupe): FillSetupHandled / FillSetupStuck
# are wired ONLY twice, in StartSignupAsync (single window + single CDP).
# Bulk calls StartSignupAsync(isBulk: true), so the same two handlers
# cover bulk too — the old bulk re-subscriptions logged every setup
# event twice. check-dob-fill.ps1 Rule 15 pins the exact counts.
$handledCount = ([regex]::Matches($mw, 'FillSetupHandled \+=')).Count
if ($handledCount -ne 2) { $errors += "MainWindow wires FillSetupHandled at $handledCount site(s), expected exactly 2 (single window + single CDP in StartSignupAsync; bulk reuses them — v0.43 Item 11 dedupe)" }
$stuckCount = ([regex]::Matches($mw, 'FillSetupStuck \+=')).Count
if ($stuckCount -ne 2) { $errors += "MainWindow wires FillSetupStuck at $stuckCount site(s), expected exactly 2 (single window + single CDP in StartSignupAsync; bulk reuses them — v0.43 Item 11 dedupe)" }

# 7. i18n: both new keys in all four Strings files.
foreach ($lang in @('en', 'ur', 'bn', 'es')) {
  $strings = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($key in @('Bw_SetupHandled', 'Bw_SetupStuck')) {
    if ($strings -notmatch "x:Key=`"$key`"") { $errors += "Strings.$lang.xaml lacks $key" }
  }
}

# 8. Node test green.
if (-not (Test-Path $test)) {
  $errors += 'scripts/test-browser-setup.js missing'
} elseif (-not $Negative) {
  & node $test
  if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-browser-setup.js FAILED (see output above)' }
}

# 9. Mobile size (v0.21, Item 3): every browser window opens
#    phone-sized (360x780 portrait).
# 9a. Shared size consts in BrowserService.
if ($browserSvc -notmatch 'public const int MobileWindowWidth = 360;') {
  $errors += 'BrowserService.MobileWindowWidth missing or not 360'
}
if ($browserSvc -notmatch 'public const int MobileWindowHeight = 780;') {
  $errors += 'BrowserService.MobileWindowHeight missing or not 780'
}
if ($browserSvc -notmatch 'public const string ChromiumMobileSizeFlags\s*=\s*"\s*--window-size=360,780"') {
  $errors += 'BrowserService.ChromiumMobileSizeFlags missing or wrong (expected --window-size=360,780)'
}
if ($browserSvc -notmatch 'public const string FirefoxMobileSizeFlags\s*=\s*"\s*-width 360 -height 780"') {
  $errors += 'BrowserService.FirefoxMobileSizeFlags missing or wrong (expected -width 360 -height 780)'
}
# 9b. Count-based: the size flags must appear at ALL launch sites
#     (a plain -match would pass if only ONE site kept them).
$bsSizeCount = ([regex]::Matches($browserSvc, '\{ChromiumMobileSizeFlags\}')).Count
if ($bsSizeCount -ne 5) { $errors += "BrowserService references ChromiumMobileSizeFlags at $bsSizeCount site(s), expected 5 (OpenAccount alias + OpenAccount default + OpenBrowserToUrl alias + OpenBrowserToUrl default + OpenBrowserWithExtension)" }
$cdpSizeCount = ([regex]::Matches($cdp, '\{BrowserService\.ChromiumMobileSizeFlags\}')).Count
if ($cdpSizeCount -ne 2) { $errors += "CdpBrowserService references BrowserService.ChromiumMobileSizeFlags at $cdpSizeCount site(s), expected 2 (LaunchAttemptAsync + BuildDuckDuckGoLaunchArgs, v0.38)" }
$bsFfSizeCount = ([regex]::Matches($browserSvc, '\{FirefoxMobileSizeFlags\}')).Count
if ($bsFfSizeCount -ne 2) { $errors += "BrowserService references FirefoxMobileSizeFlags at $bsFfSizeCount site(s), expected 2 (OpenAccount + OpenBrowserToUrl)" }
if ($cdp -notmatch '\{BrowserService\.FirefoxMobileSizeFlags\}') {
  $errors += 'CdpBrowserService never references BrowserService.FirefoxMobileSizeFlags (CDP Firefox launch)'
}
# 9c. Stub mirror: tests/CdpAttachStage links the REAL
#     CdpBrowserService.cs against a STUB BrowserService — the
#     stub's size consts must equal the real ones, or the
#     attach-stage test compiles different launch args.
if ($stub -notmatch 'public const int MobileWindowWidth = 360;') {
  $errors += 'tests/CdpAttachStage/Stubs.cs MobileWindowWidth does not match the real BrowserService const (stub drift)'
}
if ($stub -notmatch 'public const int MobileWindowHeight = 780;') {
  $errors += 'tests/CdpAttachStage/Stubs.cs MobileWindowHeight does not match the real BrowserService const (stub drift)'
}
if ($stub -notmatch 'public const string ChromiumMobileSizeFlags =\s*"\s*--window-size=360,780"') {
  $errors += 'tests/CdpAttachStage/Stubs.cs ChromiumMobileSizeFlags does not match the real BrowserService const (stub drift)'
}
if ($stub -notmatch 'public const string FirefoxMobileSizeFlags =\s*"\s*-width 360 -height 780"') {
  $errors += 'tests/CdpAttachStage/Stubs.cs FirefoxMobileSizeFlags does not match the real BrowserService const (stub drift)'
}
# 9d. TilingMath mobile consts (same 360x780, never drifted from
#     BrowserService) + ComputeMobileRects (capped at 360 wide).
if ($tilingMath -notmatch 'public const int MobileWidth = 360;') {
  $errors += 'TilingMath.MobileWidth missing or not 360 (must match BrowserService.MobileWindowWidth)'
}
if ($tilingMath -notmatch 'public const int MobileHeight = 780;') {
  $errors += 'TilingMath.MobileHeight missing or not 780 (must match BrowserService.MobileWindowHeight)'
}
if ($tilingMath -notmatch 'public static List<Rectangle> ComputeMobileRects\(int count, int hSpace, int vSpace, int margin, Rectangle area\)') {
  $errors += 'TilingMath.ComputeMobileRects(count, hSpace, vSpace, margin, area) missing (creation batch needs portrait rects)'
}
if ($tilingMath -notmatch 'Math\.Min\(MobileWidth, usableW / count\)') {
  $errors += 'TilingMath.ComputeMobileRects does not cap the tile width at MobileWidth (360)'
}
if ($tilingSvc -notmatch 'public List<System\.Drawing\.Rectangle> ComputeMobileRects\(int count, int hSpace, int vSpace, int margin, int screenIndex\)') {
  $errors += 'WindowTilingService.ComputeMobileRects wrapper missing'
}
if ($tilingSvc -notmatch 'bool mobileRects = false') {
  $errors += 'WindowTilingService.TileMixedDetailed has no mobileRects flag (creation batch cannot ask for portrait rects)'
}
if ($tilingSvc -notmatch 'mobileRects\s*\?\s*ComputeMobileRects\(total, hSpace, vSpace, margin, screenIndex\)') {
  $errors += 'WindowTilingService.TileMixedDetailed does not use ComputeMobileRects when mobileRects is set'
}
# 9e. Creation batch uses the mobile layout (1 x total) + mobile
#     rects on BOTH passes (first pass + re-tile loop).
$mobileCalls = ([regex]::Matches($mw, 'mobileRects: true')).Count
if ($mobileCalls -ne 2) { $errors += "MainWindow passes mobileRects: true at $mobileCalls site(s), expected 2 (TileCreationBatch first pass + re-tile loop)" }
if ($mw -notmatch 'var layout = new TilingMath\.Layout\(1, total\);') {
  $errors += 'MainWindow.TileCreationBatch does not use the mobile portrait layout (1 x total) — the old 2x2 / 2x3 grid is wide, not phone-sized'
}
# 9f. Built-in default size 360x780, MinWidth at most 360 (a
#     MinWidth of 700 would force the window wider than a phone),
#     Loaded caps 360/780, no old 1100/750 cap left.
if ($bwXaml -notmatch 'Width="360" Height="780"') {
  $errors += 'Views/BrowserWindow.xaml default size is not 360x780 (built-in must open phone-sized)'
}
$minW = [regex]::Match($bwXaml, 'MinWidth="(\d+)"')
if (-not $minW.Success -or [int]$minW.Groups[1].Value -gt 360) {
  $errors += 'Views/BrowserWindow.xaml MinWidth must be at most 360 (a 700 MinWidth forces the window wider than a phone)'
}
if ($bwCs -notmatch 'Math\.Min\(360, wa\.Width \* 0\.95\)') {
  $errors += 'Views/BrowserWindow.xaml.cs Loaded does not cap the width at 360'
}
if ($bwCs -notmatch 'Math\.Min\(780, wa\.Height \* 0\.95\)') {
  $errors += 'Views/BrowserWindow.xaml.cs Loaded does not cap the height at 780'
}
if ($bwCs -match 'Math\.Min\(1100,') {
  $errors += 'Views/BrowserWindow.xaml.cs still has the old 1100 width cap'
}
if ($bwCs -match 'Math\.Min\(750,') {
  $errors += 'Views/BrowserWindow.xaml.cs still has the old 750 height cap'
}
# 9g. Boundary: SIZE only — no mobile user agent anywhere. A
#     mobile UA would change Microsoft's signup behaviour.
foreach ($pair in @(@{ Name = 'BrowserService'; Text = $browserSvc }, @{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'DesktopUserAgent'; Text = $ua })) {
  foreach ($bad in @('iPhone', 'Android', 'Mobile Safari')) {
    if ($pair.Text -match [regex]::Escape($bad)) {
      $errors += "$($pair.Name) mentions a mobile UA ($bad) — mobile SIZE only, the desktop user agent must not change"
    }
  }
}
# 9h. ExternalTilingTest green (links the real TilingMath.cs —
#     the mobile-rect cases prove the shipped rect math).
if (-not $Negative) {
  $tileOut = & dotnet run --project (Join-Path $Root 'tests/ExternalTilingTest/ExternalTilingTest.csproj') -c Release 2>&1 | Out-String
  Write-Host $tileOut
  if ($LASTEXITCODE -ne 0) { $errors += 'dotnet run tests/ExternalTilingTest FAILED (see output above)' }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-browser-setup NEGATIVE TEST FAILED: script passed on the old (pre-0.21) pattern'; exit 1 }
  Write-Host "check-browser-setup negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-browser-setup FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-browser-setup OK (launch flags x4 sites + Firefox user.js prefs x3 sites; engine setup step URL-gated + Continue-first + 3-click cap; both drivers + C# tick + MainWindow x2 wiring (single paths cover bulk, v0.43 Item 11); i18n x4; test-browser-setup.js green; mobile size 360x780 on all launch sites + creation-batch portrait rects + built-in default; desktop UA unchanged; ExternalTilingTest green).'
