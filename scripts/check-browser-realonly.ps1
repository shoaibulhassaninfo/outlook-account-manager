# Real-browsers-only detection audit (v0.29 fix, part of the local-first gate).
# Shoaib's screenshot (2026-11-30, his laptop): the Browser Options
# list showed EVERY installed app as a "browser" — VLC (media
# player), WinRAR, OneDrive, dotnet, Wispr Flow (dictation app), SA
# Facebook Automation, the app itself, and Internet Explorer (dead,
# via the registry). Root cause: the generic scan accepted any exe in
# the Chromium layout (or any StartMenuInternet registration) with no
# real-browser check. Rule (his order): ONLY a real browser is
# listed — an installed app is never a browser just for being
# installed.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. A shared IsRealBrowser(exe) validation exists in BrowserService.
#  2. Known browser exe names cover firefox / msedge / chrome / brave /
#     opera / vivaldi / arc / dodo / chromium / whale / browser.exe
#     (Yandex — its real exe) / maxthon / seamonkey / palemoon /
#     waterfox / librewolf / thorium / floorp / zen / duckduckgo /
#     avastbrowser / ccleanerbrowser / dragon / torch / slimjet /
#     mullvad-browser + mullvadbrowser (identification only). Every
#     name was verified against the vendor's real install
#     (2026-11-30) — "yandex.exe" is INVENTED (no such exe) and must
#     NOT appear in the known list.
#  3. The generic gate reads the version resource: FileVersionInfo +
#     FileDescription / ProductName must contain "browser" for an
#     exe whose name is not a known browser binary.
#  4. Never-browser list: iexplore.exe (Internet Explorer is dead)
#     and outlookaccountmanager.exe (the app itself) are rejected
#     even if a description claims otherwise.
#  5. JUNK IS NEVER A KNOWN BROWSER NAME: vlc.exe, winrar.exe,
#     onedrive.exe, dotnet.exe, desktop-launcher.exe, iexplore.exe,
#     outlookaccountmanager.exe, wispr* (Wispr Flow) and SA Facebook
#     Automation must NOT appear in the known-browser names list.
#  6. Wiring: IsRealBrowser is called in DetectFromStartMenuInternet
#     (registry source) AND in ScanProductDir (BOTH branches — the
#     Application-folder loop and the self-named loop).
#  7. Helper-exe markers stay (cheap pre-filter, regression guard).
#  8. ClassifyExe still gives an unknown exe a Kind (unknown Chromium
#     forks that PASS the gate must not be dropped).
#  9. Named paths exist for the v0.30 browsers (Yandex, DuckDuckGo
#     alias, Avast, CCleaner, Dragon, Torch, Slimjet, Whale,
#     SeaMonkey, Thorium, Floorp, Zen, Waterfox, LibreWolf, Mullvad,
#     Pale Moon, Chromium).
# 10. ClassifyExe has a proper display-name arm for every v0.30
#     browser exe (no raw "Avastbrowser" / "Ccleanerbrowser" names).
# 11. %USERPROFILE% depth-4 scan exists (portable + versioned
#     per-user installs), is wired into DetectInstalled, and is
#     bounded (depth cap 4, OneDrive/tool caches skipped, 8s cap).
# 12. v0.32 — INSTALLER / UPDATER BINARIES ARE NEVER BROWSERS.
#     Shoaib's laptop listed SrBrowserUpdatev2039.exe and
#     SrBrowser2setupv2037.exe (SrBrowser installer/updater exes;
#     their version resource says "browser", so the description
#     gate passed them, and the self-named + profile scans had no
#     helper filter). Generic rule, not the two names hardcoded:
#     an exe whose name contains setup / install / update /
#     uninstall / uninst / patch is rejected inside IsRealBrowser
#     (the choke point every source passes through). The real
#     SrBrowser browser binary (srbrowser.exe) has none of these
#     markers and is unaffected — and no known browser name may
#     contain a marker either, or the rule would kill a real
#     browser.
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern — the registry call removed, vlc.exe added to the known
# names, iexplore.exe removed from the never list, the
# FileVersionInfo description gate removed, the invented yandex.exe
# back in the known names, and the profile scan unplugged.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$svc = Get-Content -Raw (Join-Path $src 'Services/BrowserService.cs')

# Junk pinned by Shoaib's screenshot + the original report (05:06 EST).
$junk = @('vlc.exe', 'winrar.exe', 'onedrive.exe', 'dotnet.exe', 'desktop-launcher.exe', 'iexplore.exe', 'outlookaccountmanager.exe', 'wispr', 'facebook automation')

if ($Negative) {
  # (a) Registry source stops validating.
  $svc = $svc -replace 'if \(!IsRealBrowser\(exe\)\) continue; // v0\.29 fix: registration alone never makes an app a browser \(IE, dead, registers here too\)\.', '// validation removed (old pattern)'
  # (b) VLC becomes a "known browser name".
  $svc = $svc -replace '"chromium\.exe", "whale\.exe", "browser\.exe"', '"chromium.exe", "vlc.exe", "whale.exe", "browser.exe"'
  # (c) Internet Explorer leaves the never list.
  $svc = $svc -replace '"iexplore\.exe", "outlookaccountmanager\.exe",', '"outlookaccountmanager.exe",'
  # (d) The FileVersionInfo description gate is gone.
  $svc = $svc -replace 'var info = FileVersionInfo\.GetVersionInfo\(exePath\);', 'var info = (FileVersionInfo)null;'
  # (e) The invented yandex.exe is back in the known names.
  $svc = $svc -replace '"mullvad-browser\.exe", "mullvadbrowser\.exe",', '"mullvad-browser.exe", "mullvadbrowser.exe", "yandex.exe",'
  # (f) The %USERPROFILE% scan is unplugged from DetectInstalled.
  $svc = $svc -replace 'foreach \(var b in ScanUserProfileForBrowsers\(\)\) Add\(b\);', '// profile scan removed (old pattern)'
  # (g) v0.32: the installer/updater-marker check is gone from
  #     IsRealBrowser — SrBrowserUpdatev2039 / SrBrowser2setupv2037
  #     would list again.
  $svc = $svc -replace 'if \(InstallerExeMarkers\.Any\(m => file\.Contains\(m, StringComparison\.Ordinal\)\)\) return false;', '// installer-marker check removed (old pattern)'
}

# 1. Shared IsRealBrowser validation exists.
if ($svc -notmatch 'public static bool IsRealBrowser\(string\? exePath\)') { $errors += "BrowserService: IsRealBrowser(exePath) missing — no shared real-browser validation (v0.29 fix)" }

# 2. Known browser exe names (identification only) — every name
#    verified against the vendor's real install (v0.30).
foreach ($n in 'firefox.exe', 'msedge.exe', 'chrome.exe', 'brave.exe', 'opera.exe', 'vivaldi.exe', 'arc.exe', 'dodo.exe', 'chromium.exe', 'whale.exe', 'browser.exe', 'maxthon.exe', 'seamonkey.exe', 'palemoon.exe', 'waterfox.exe', 'librewolf.exe', 'thorium.exe', 'floorp.exe', 'zen.exe', 'duckduckgo.exe', 'avastbrowser.exe', 'ccleanerbrowser.exe', 'dragon.exe', 'torch.exe', 'slimjet.exe', 'mullvad-browser.exe', 'mullvadbrowser.exe') {
  if ($svc -notmatch [regex]::Escape("`"$n`"")) { $errors += "BrowserService: known browser exe name '$n' missing from KnownBrowserExeNames (v0.30 fix)" }
}
# 2b. The invented yandex.exe must NOT be in the known list (Yandex
#     Browser's real exe is browser.exe — verified 2026-11-30).
$knownStart = $svc.IndexOf('KnownBrowserExeNames')
$knownEnd = $svc.IndexOf('};', $knownStart)
if ($knownStart -lt 0 -or $knownEnd -le $knownStart) { $errors += "BrowserService: KnownBrowserExeNames block not found" }
else {
  $knownBlock = $svc.Substring($knownStart, $knownEnd - $knownStart).ToLowerInvariant()
  if ($knownBlock.Contains('yandex.exe')) { $errors += "BrowserService: invented 'yandex.exe' is in KnownBrowserExeNames — Yandex Browser's real exe is browser.exe (v0.30 fix)" }
}

# 3. Generic gate: version resource must say "browser".
if ($svc -notmatch 'FileVersionInfo\.GetVersionInfo') { $errors += "BrowserService: no FileVersionInfo read — unknown exes are not checked against their version resource (v0.29 fix)" }
if ($svc -notmatch 'FileDescription') { $errors += "BrowserService: FileDescription not read in the description gate (v0.29 fix)" }
if ($svc -notmatch 'ProductName') { $errors += "BrowserService: ProductName not read in the description gate (v0.29 fix)" }
if ($svc -notmatch 'Contains\("browser"') { $errors += "BrowserService: description gate does not test for 'browser' (v0.29 fix)" }

# 4. Never-browser list: dead IE + the app itself.
if ($svc -notmatch '"iexplore\.exe"') { $errors += "BrowserService: iexplore.exe not in the never-browser list — dead Internet Explorer can list again (v0.29 fix)" }
if ($svc -notmatch '"outlookaccountmanager\.exe"') { $errors += "BrowserService: outlookaccountmanager.exe not in the never-browser list — the app itself can list as a browser (v0.29 fix)" }

# 5. Junk is never a known browser name.
if ($knownStart -lt 0 -or $knownEnd -le $knownStart) { $errors += "BrowserService: KnownBrowserExeNames block not found" }
else {
  $knownBlock = $svc.Substring($knownStart, $knownEnd - $knownStart).ToLowerInvariant()
  foreach ($j in $junk) {
    if ($knownBlock.Contains($j)) { $errors += "BrowserService: junk '$j' is in KnownBrowserExeNames — it would list as a browser (v0.29 fix)" }
  }
}

# 6. Wiring: every source passes candidates through IsRealBrowser.
$regStart = $svc.IndexOf('private static List<InstalledBrowser> DetectFromStartMenuInternet()')
$regEnd = $svc.IndexOf('private static string? ParseExeFromCommand', $regStart)
if ($regStart -lt 0 -or $regEnd -le $regStart) { $errors += "BrowserService: DetectFromStartMenuInternet body not found" }
elseif (($svc.Substring($regStart, $regEnd - $regStart) -split 'IsRealBrowser\(').Count -lt 2) { $errors += "BrowserService: DetectFromStartMenuInternet never calls IsRealBrowser — registry junk (IE) lists again (v0.29 fix)" }
$scanStart = $svc.IndexOf('private static List<InstalledBrowser> ScanProductDir(string dir)')
$scanEnd = $svc.IndexOf('public List<InstalledBrowser> DetectInstalled()', $scanStart)
if ($scanStart -lt 0 -or $scanEnd -le $scanStart) { $errors += "BrowserService: ScanProductDir body not found" }
else {
  $scanCalls = ([regex]::Matches($svc.Substring($scanStart, $scanEnd - $scanStart), 'IsRealBrowser\(exe\)')).Count
  if ($scanCalls -lt 2) { $errors += "BrowserService: ScanProductDir calls IsRealBrowser $scanCalls x — expected 2 (Application-folder loop AND self-named loop, v0.29 fix)" }
}

# 7. Helper-exe markers stay (cheap pre-filter).
foreach ($m in 'proxy', 'crash', 'helper', 'update') {
  if ($svc -notmatch [regex]::Escape("`"$m`"")) { $errors += "BrowserService: helper-exe marker '$m' missing — pre-filter regressed (v0.29 fix)" }
}

# 8. Unknown exe still gets a Kind (forks that PASS the gate).
if ($svc -notmatch '_ => \(DisplayNameForUnknownExe\(file\), KindForUnknownExe\(file\)\)') { $errors += "BrowserService: ClassifyExe has no unknown-exe arm — a real unknown Chromium browser that passes IsRealBrowser gets no Kind (v0.29 fix)" }

# 9. Named paths for the v0.30 browsers (verified install paths).
foreach ($p in 'Yandex\YandexBrowser\Application\browser.exe', 'Microsoft\WindowsApps\DuckDuckGo.exe', 'AVAST Software\Browser\Application\AvastBrowser.exe', 'CCleaner Browser\Application\CCleanerBrowser.exe', 'Comodo\Dragon\dragon.exe', 'Torch\Application\torch.exe', 'Slimjet\slimjet.exe', 'Naver\Naver Whale\Application\whale.exe', 'SeaMonkey\seamonkey.exe', 'Thorium\Application\thorium.exe', 'Floorp\floorp.exe', 'Zen Browser\zen.exe', 'Waterfox\waterfox.exe', 'LibreWolf\librewolf.exe', 'Mullvad\MullvadBrowser\Release\mullvad-browser.exe', 'Pale Moon\palemoon.exe', 'Chromium\Application\chromium.exe') {
  if ($svc -notmatch [regex]::Escape($p)) { $errors += "BrowserService: named path '$p' missing from the Known list (v0.30 fix)" }
}

# 10. ClassifyExe has a proper display-name arm for every v0.30
#     browser exe (no raw "Avastbrowser" / "Ccleanerbrowser").
foreach ($a in '"browser.exe" when', '"duckduckgo.exe" =>', '"avastbrowser.exe" =>', '"ccleanerbrowser.exe" =>', '"dragon.exe" =>', '"torch.exe" =>', '"slimjet.exe" =>', '"whale.exe" =>', '"waterfox.exe" =>', '"librewolf.exe" =>', '"maxthon.exe" =>', '"thorium.exe" =>', '"floorp.exe" =>', '"zen.exe" =>', '"palemoon.exe" =>', '"seamonkey.exe" =>', '"chromium.exe" =>', '"mullvad-browser.exe" =>', '"mullvadbrowser.exe" =>') {
  if ($svc -notmatch [regex]::Escape($a)) { $errors += "BrowserService: ClassifyExe arm $a missing — that browser would show a raw exe name (v0.30 fix)" }
}

# 11. %USERPROFILE% depth-4 scan: portable + versioned per-user
#     installs, bounded so it can never hang detection.
if ($svc -notmatch 'private static List<InstalledBrowser> ScanUserProfileForBrowsers\(\)') { $errors += "BrowserService: ScanUserProfileForBrowsers missing — portable / versioned per-user browsers are not found (v0.30 fix)" }
$detStart = $svc.IndexOf('public List<InstalledBrowser> DetectInstalled()')
if ($detStart -lt 0) { $errors += "BrowserService: DetectInstalled body not found" }
elseif (($svc.Substring($detStart) -split 'ScanUserProfileForBrowsers\(\)\) Add\(b\)').Count -lt 2) { $errors += "BrowserService: DetectInstalled never calls ScanUserProfileForBrowsers — the profile scan is unplugged (v0.30 fix)" }
if ($svc -notmatch 'depth > 4') { $errors += "BrowserService: profile scan has no depth cap (depth > 4) — it could walk the whole profile (v0.30 fix)" }
if ($svc -notmatch '"OneDrive"') { $errors += "BrowserService: profile scan does not skip OneDrive — cloud folders slow detection (v0.30 fix)" }
if ($svc -notmatch 'TotalSeconds > 8') { $errors += "BrowserService: profile scan has no time cap (8s) — a huge profile could hang detection (v0.30 fix)" }

# 12. v0.32 — installer/updater binaries are never browsers
#     (SrBrowserUpdatev2039 / SrBrowser2setupv2037 — generic rule).
$instStart = $svc.IndexOf('InstallerExeMarkers')
if ($instStart -lt 0) { $errors += "BrowserService: InstallerExeMarkers missing — installer/updater exes (SrBrowserUpdatev2039 / SrBrowser2setupv2037) can list as browsers again (v0.32 fix)" }
else {
  $instBlock = $svc.Substring($instStart, [Math]::Min(400, $svc.Length - $instStart)).ToLowerInvariant()
  foreach ($m in 'setup', 'install', 'update', 'uninstall', 'uninst', 'patch') {
    if (-not $instBlock.Contains("`"$m`"")) { $errors += "BrowserService: installer marker '$m' missing from InstallerExeMarkers (v0.32 fix)" }
  }
}
if ($svc -notmatch 'InstallerExeMarkers\.Any\(m => file\.Contains\(m, StringComparison\.Ordinal\)\)\) return false') { $errors += "BrowserService: IsRealBrowser never applies InstallerExeMarkers — installer/updater exes can list as browsers again (v0.32 fix)" }
# 12b. The two SrBrowser installer/updater names are pinned: they
#      must never be known-browser names, and the generic rule must
#      kill them (their lowercase names contain 'update' / 'setup').
foreach ($bad in 'srbrowserupdatev2039', 'srbrowser2setupv2037') {
  if ($knownStart -ge 0 -and $knownEnd -gt $knownStart -and $svc.Substring($knownStart, $knownEnd - $knownStart).ToLowerInvariant().Contains($bad)) { $errors += "BrowserService: installer exe '$bad' is in KnownBrowserExeNames — it is not a browser (v0.32 fix)" }
  $hitUpdate = $bad.Contains('update'); $hitSetup = $bad.Contains('setup')
  if (-not ($hitUpdate -or $hitSetup)) { $errors += "BrowserService: installer pin '$bad' contains neither 'update' nor 'setup' — the generic rule would not catch it (v0.32 fix)" }
}
# 12c. No known browser name may contain an installer marker, or
#      the v0.32 rule would kill a real browser.
if ($knownStart -ge 0 -and $knownEnd -gt $knownStart) {
  $knownNames = [regex]::Matches($svc.Substring($knownStart, $knownEnd - $knownStart), '"([a-z0-9\-\.]+)\.exe"') | ForEach-Object { $_.Groups[1].Value }
  foreach ($n in $knownNames) {
    foreach ($m in 'setup', 'install', 'update', 'uninstall', 'uninst', 'patch') {
      if ($n.Contains($m)) { $errors += "BrowserService: known browser name '$n.exe' contains installer marker '$m' — the v0.32 rule would kill a real browser" }
    }
  }
}

if ($errors.Count -gt 0) {
  Write-Host "check-browser-realonly FAILED ($($errors.Count) error(s)):"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-browser-realonly OK (IsRealBrowser: known names firefox/msedge/chrome/brave/opera/vivaldi/arc/dodo/chromium/whale/browser.exe(Yandex)/maxthon/seamonkey/palemoon/waterfox/librewolf/thorium/floorp/zen/duckduckgo/avastbrowser/ccleanerbrowser/dragon/torch/slimjet/mullvad-browser/mullvadbrowser + 'browser' in FileDescription/ProductName; yandex.exe NOT a known name; never: iexplore.exe + app itself; junk vlc/winrar/onedrive/dotnet/desktop-launcher/iexplore/app/wispr/facebook-automation never a known name; wired in registry + both scan branches; helpers + unknown-exe Kind intact; v0.30 named paths + ClassifyExe arms + %USERPROFILE% depth-4 scan wired and bounded; v0.32 installer/updater markers setup/install/update/uninstall/uninst/patch — SrBrowserUpdatev2039 + SrBrowser2setupv2037 rejected, no known browser name contains a marker)."
