# CDP driver audit (v0.14, Task 2, part of the local-first gate).
# Catches regressions in the extension-free CDP fill route at build
# time instead of on the user's PC. Verified trace (0.14 tree):
#   - external browsers could ONLY be filled by the extension
#     (pending-fill.json + content script); there was no way for the
#     app to drive an installed browser directly.
#   - the built-in driver (BrowserWindow) already ran the shared
#     fill-engine.js per tick — the CDP service reuses that exact
#     driver + engine over Runtime.evaluate instead of rewriting it.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Service: CdpBrowserService.cs exists; launches Chromium with
#     --remote-debugging-port + --user-data-dir and Firefox with
#     -profile + --remote-debugging-port; discovers the target via
#     /json/list + webSocketDebuggerUrl; attaches with ClientWebSocket;
#     uses Page.enable / Page.navigate / Runtime.evaluate; allocates a
#     free loopback port per window (TcpListener, port 0); proxy only
#     on Chromium (--proxy-server); StopAsync kills the process tree.
#  2. Boundaries: NO fingerprint spoofing — no Emulation.* domain, no
#     user-agent override, no canvas/WebGL wording; no challenge
#     automation (watch-mode pause only).
#  3. Driver parity: the CDP driver script carries the same markers as
#     BrowserWindow.FillDriverScript (engine inject + fillStep +
#     taken / blocked / recovery-skip reporting); fill JSON carries
#     skipRecovery (Task 4) and the jittered 1.7-2.6 s pacing.
#  4. Setting: AppSettings.ExternalFillMethod exists, default
#     "Extension"; constants FillMethodExtension / FillMethodCdp.
#  5. Choice UI: ExternalFillMethodCombo (Extension / CDP) on the
#     Browser tab, wired in LoadBrowserOptions + BrowserSaveBtn_Click.
#  6. Wiring: OpenAccountAsync branches on the setting and launches
#     the CDP session; StartSignupAsync hooks cdp.FillFinished ->
#     AutoSaveSingleCreated (single) and StartBulkEntry hooks
#     cdp.FillFinished -> SaveBulkEntry (bulk); status shows
#     Cr_OpenedCdp; process exit closes the bulk row (Exited).
#  7. Extension path untouched: OpenBrowserWithExtension still
#     --load-extension (and has NO remote-debugging-port);
#     WritePendingFill still writes skipRecovery; the completed-
#     creation marker poll (PollCompletedCreation) still exists.
#  8. i18n: the 6 keys exist in all 4 Strings files, and all 4
#     files have identical key counts (3 from v0.14 + 2 from v0.15
#     Task 8: Cdp_FirefoxFallback + Title_CdpFallback + 1 from
#     v0.17 Task 3: Cdp_FirefoxFallbackFmt, the staged dialog text).
#  9. No new NuGet: the csproj still has exactly 4 PackageReferences.
# 10. Neighbour tasks untouched: Task 3 auto-save (FillFinished ->
#     AutoSaveSingleCreated + PollCompletedCreation) and Task 1 Low
#     Resource Mode (SetLowResource checkbox) still present; Task 4
#     skipRecovery still in the built-in fill JSON.
# 11. v0.15 (Task 8, Firefox): -no-remote on the Firefox launch (a
#     running Firefox must not swallow the launch via remoting);
#     Firefox discovery 60 s + 250 ms poll; profile-in-use hint via
#     parent.lock; Firefox CDP failure falls back to the Extension
#     method in MainWindow (Firefox-only catch + Cdp_FirefoxFallback
#     + Title_CdpFallback).
# 12. v0.15 (Task 9, Edge+Edge): ports reserved in-process
#     (ReservedPorts + LaunchLock + AllocatePortLocked + ReleasePort,
#     allocate + Process.Start under one lock); profile dirs reserved
#     per window (ReservedProfileDirs + ResolveLaunchProfileDirLocked
#     + "<dir>-2" suffix + ReleaseProfileDir + EffectiveProfileDir);
#     one relaunch retry (MaxLaunchAttempts = 2 +
#     AttachFailedException / ProcessStillRunning); launcher handoff
#     grace (LauncherHandoffGrace); the Exited handler only releases
#     the current attempt's reservations (attempt-id guard).
#     v0.18 (Item 1): ReserveProfileDirLocked was REPLACED by
#     ResolveLaunchProfileDirLocked — the old method only tracked
#     in-process reservations and could not see a live Firefox from
#     a previous session holding the same dir; the resolver probes
#     the on-disk lock (IsProfileLockLive), clears a stale lock, or
#     picks a free suffixed dir (check-cdp-attach-logging rule 10).
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - no debugging port, no FillFinished event, fill JSON
# hardcoded to skipRecovery = false, no -no-remote, no port/profile
# reservation, no retry, no Firefox fallback.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$cdp = Get-Content -Raw (Join-Path $src 'Services/CdpBrowserService.cs')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$mwXaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')
$browserSvc = Get-Content -Raw (Join-Path $src 'Services/BrowserService.cs')
$bridge = Get-Content -Raw (Join-Path $src 'Services/NativeHostBridge.cs')
$csproj = Get-Content -Raw (Join-Path $src 'OutlookAccountManager.csproj')

if ($Negative) {
  # Simulate the pre-Task-2 pattern: no debugging port, no FillFinished
  # event, recovery skip hardcoded off in the CDP fill JSON — plus the
  # pre-v0.15 patterns: Firefox without -no-remote, no port/profile
  # reservation, no relaunch retry, no Firefox fallback.
  $cdp = $cdp.Replace('--remote-debugging-port', '--remote-debugging-port-off')
  $cdp = $cdp.Replace('public event EventHandler? FillFinished;', 'public event EventHandler? FillFinishedRemoved;')
  $cdp = $cdp.Replace('skipRecovery = _fill.SkipRecoveryEmail,', 'skipRecovery = false,')
  $cdp = $cdp.Replace('-no-remote -profile', '-profile')
  $cdp = $cdp.Replace('ReservedPorts', 'ReservedPortsOff')
  $cdp = $cdp.Replace('ReservedProfileDirs', 'ReservedProfileDirsOff')
  $cdp = $cdp.Replace('MaxLaunchAttempts = 2', 'MaxLaunchAttempts = 1')
  $mw = $mw.Replace('Cdp_FirefoxFallback', 'Cdp_FirefoxFallbackOff')
  $mw = $mw.Replace('OnBulkWindowClosed(entry, cdp.Outcome)', 'OnBulkWindowClosed(entry)')
}

# 1. Service: launch + discovery + transport + ports + cleanup.
if ($cdp -notmatch 'class CdpBrowserService') { $errors += 'CdpBrowserService: class missing' }
if ($cdp -notmatch '--remote-debugging-port=\{Port\}') { $errors += 'CdpBrowserService: Chromium launch lacks --remote-debugging-port' }
if ($cdp -notmatch '--user-data-dir=\\"{attemptDir}\\"') { $errors += 'CdpBrowserService: Chromium launch lacks --user-data-dir (per-window profile dir)' }
if ($cdp -notmatch '-profile \\"{attemptDir}\\" --remote-debugging-port=\{Port\}') { $errors += 'CdpBrowserService: Firefox launch lacks -profile + --remote-debugging-port' }
if ($cdp -notmatch '-no-remote -profile') { $errors += 'CdpBrowserService: Firefox launch lacks -no-remote (a running Firefox would swallow the launch via remoting, Task 8)' }
if ($cdp -notmatch 'FirefoxDiscoveryTimeout = TimeSpan\.FromSeconds\(60\)') { $errors += 'CdpBrowserService: Firefox discovery is not 60 s (Task 8)' }
if ($cdp -notmatch 'DiscoveryPollMs = 250') { $errors += 'CdpBrowserService: discovery poll is not 250 ms (Task 8)' }
if ($cdp -notmatch 'parent\.lock') { $errors += 'CdpBrowserService: Firefox profile-in-use hint (parent.lock) missing (Task 8)' }
if ($cdp -notmatch 'ReservedPorts') { $errors += 'CdpBrowserService: port reservation set (ReservedPorts) missing (Task 9)' }
if ($cdp -notmatch 'AllocatePortLocked') { $errors += 'CdpBrowserService: AllocatePortLocked missing (Task 9)' }
if ($cdp -notmatch 'LaunchLock') { $errors += 'CdpBrowserService: LaunchLock missing (allocate + start must be atomic, Task 9)' }
if ($cdp -notmatch 'ReservedProfileDirs') { $errors += 'CdpBrowserService: profile-dir reservation set (ReservedProfileDirs) missing (Task 9)' }
if ($cdp -notmatch 'ResolveLaunchProfileDirLocked') { $errors += 'CdpBrowserService: ResolveLaunchProfileDirLocked missing (Task 9, v0.18 Item 1: live/stale lock probe + suffixed fallback)' }
if ($cdp -match 'ReserveProfileDirLocked') { $errors += 'CdpBrowserService: old ReserveProfileDirLocked still present — it cannot see a live Firefox from a previous session (v0.18 Item 1 replaced it)' }
if ($cdp -notmatch 'profileDir \+ "-" \+ n\+\+') { $errors += 'CdpBrowserService: suffixed session profile dir ("<dir>-2") missing (Task 9)' }
if ($cdp -notmatch 'public string EffectiveProfileDir') { $errors += 'CdpBrowserService: EffectiveProfileDir missing (Task 9)' }
if ($cdp -notmatch 'MaxLaunchAttempts = 2') { $errors += 'CdpBrowserService: relaunch retry is not 2 attempts (Task 9)' }
if ($cdp -notmatch 'AttachFailedException') { $errors += 'CdpBrowserService: AttachFailedException missing (Task 9 retry)' }
if ($cdp -notmatch 'ProcessStillRunning') { $errors += 'CdpBrowserService: ProcessStillRunning missing (retry must only fire when the browser is up, Task 9)' }
if ($cdp -notmatch 'LauncherHandoffGrace') { $errors += 'CdpBrowserService: LauncherHandoffGrace missing (Edge launcher handoff, Task 9)' }
if ($cdp -notmatch 'attemptId == _attemptId') { $errors += 'CdpBrowserService: Exited-handler attempt-id guard missing (Task 9)' }
if ($cdp -notmatch '/json/list') { $errors += 'CdpBrowserService: target discovery does not use /json/list' }
if ($cdp -notmatch 'webSocketDebuggerUrl') { $errors += 'CdpBrowserService: discovery does not read webSocketDebuggerUrl' }
if ($cdp -notmatch 'ClientWebSocket') { $errors += 'CdpBrowserService: no ClientWebSocket attach' }
if ($cdp -notmatch '"Page\.enable"') { $errors += 'CdpBrowserService: Page.enable missing' }
if ($cdp -notmatch '"Page\.navigate"') { $errors += 'CdpBrowserService: Page.navigate missing' }
if ($cdp -notmatch '"Runtime\.evaluate"') { $errors += 'CdpBrowserService: Runtime.evaluate missing' }
if ($cdp -notmatch 'TcpListener\(IPAddress\.Loopback, 0\)') { $errors += 'CdpBrowserService: free-port allocation is not TcpListener(Loopback, 0)' }
if ($cdp -notmatch '--proxy-server=') { $errors += 'CdpBrowserService: Chromium --proxy-server missing' }
if ($cdp -notmatch 'Process\.Kill\(entireProcessTree: true\)') { $errors += 'CdpBrowserService: StopAsync does not kill the process tree' }
if ($cdp -notmatch 'public event EventHandler\? FillFinished;') { $errors += 'CdpBrowserService: FillFinished event missing' }
if ($cdp -notmatch 'public event EventHandler<FillChallengeEventArgs>\? FillChallenge;') { $errors += 'CdpBrowserService: FillChallenge event missing' }
if ($cdp -notmatch 'public event EventHandler<FillBlockedEventArgs>\? FillBlocked;') { $errors += 'CdpBrowserService: FillBlocked event missing' }
if ($cdp -notmatch 'public event EventHandler<UsernameAcceptedEventArgs>\? FillUsernameAccepted;') { $errors += 'CdpBrowserService: FillUsernameAccepted event missing' }
if ($cdp -notmatch 'public event EventHandler\? FillRecoverySkipped;') { $errors += 'CdpBrowserService: FillRecoverySkipped event missing' }
if ($cdp -notmatch 'public event EventHandler\? Exited;') { $errors += 'CdpBrowserService: Exited event missing' }

# 2. Boundaries: no fingerprint spoofing, no UA override. (Checked
# against code lines only — the header comment NAMES the ban.)
$cdpCode = ($cdp -split "`n" | Where-Object { $_ -notmatch '^\s*//' }) -join "`n"
foreach ($bad in 'Emulation\.', 'setUserAgentOverride', 'Page\.addScriptToEvaluateOnNewDocument', 'canvas', 'webgl', 'WebGL') {
  if ($cdpCode -match $bad) { $errors += "CdpBrowserService: forbidden fingerprint/override pattern present ($bad)" }
}
if ($cdp -notmatch 'controlled by automated software') { $errors += 'CdpBrowserService: the CDP infobar honest-limit note is missing' }
if ($cdp -notmatch 'Firefox CDP support is partial') { $errors += 'CdpBrowserService: the Firefox-partial honest-limit note is missing' }

# 3. Driver parity with BrowserWindow + skipRecovery + pacing.
foreach ($marker in 'challengePresent', 'findBlockError', 'detectStep', 'fillStep', 'allStepFieldsFilled', 'clickNext', '__FILL_JSON__', 'recoverySkipped', 'needRecoverySkipManual', 'takenError') {
  if ($cdp -notmatch [regex]::Escape($marker)) { $errors += "CdpBrowserService: driver script lacks marker '$marker' (parity with BrowserWindow)" }
  if ($bw -notmatch [regex]::Escape($marker)) { $errors += "BrowserWindow: driver script lacks marker '$marker' (reference moved?)" }
}
if ($cdp -notmatch 'skipRecovery = _fill\.SkipRecoveryEmail,') { $errors += 'CdpBrowserService: fill JSON does not carry skipRecovery (Task 4)' }
if ($cdp -notmatch 'TickMinMs = 1700') { $errors += 'CdpBrowserService: tick pacing is not 1.7 s base (v0.13 Task 4)' }
if ($cdp -notmatch 'TickJitterMs = 900') { $errors += 'CdpBrowserService: tick jitter is not +0.9 s (1.7-2.6 s range)' }

# 4. Setting, default "Extension".
if ($models -notmatch 'public string ExternalFillMethod \{ get; set; \} = "Extension";') { $errors += 'Models: AppSettings.ExternalFillMethod missing or not default "Extension"' }
if ($cdp -notmatch 'public const string FillMethodExtension = "Extension";') { $errors += 'CdpBrowserService: FillMethodExtension constant missing' }
if ($cdp -notmatch 'public const string FillMethodCdp = "CDP";') { $errors += 'CdpBrowserService: FillMethodCdp constant missing' }

# 5. Choice UI on the Browser tab.
if ($mwXaml -notmatch 'x:Name="ExternalFillMethodCombo"') { $errors += 'MainWindow.xaml: ExternalFillMethodCombo missing (Browser tab)' }
if ($mwXaml -notmatch '(?s)ExternalFillMethodCombo.*?<ComboBoxItem Content="Extension".*?<ComboBoxItem Content="CDP"') { $errors += 'MainWindow.xaml: ExternalFillMethodCombo lacks Extension / CDP items' }
if ($mw -notmatch 'SetComboByContent\(ExternalFillMethodCombo, s\.ExternalFillMethod\);') { $errors += 'MainWindow: LoadBrowserOptions does not load ExternalFillMethod' }
if ($mw -notmatch 'st\.ExternalFillMethod = ComboText\(ExternalFillMethodCombo\);') { $errors += 'MainWindow: BrowserSaveBtn_Click does not save ExternalFillMethod' }

# 6. Wiring: launch branch + auto-save hooks + status.
if ($mw -notmatch 'ExternalFillMethod, CdpBrowserService\.FillMethodCdp') { $errors += 'MainWindow: OpenAccountAsync does not branch on ExternalFillMethod == CDP' }
if ($mw -notmatch 'var requestedProfile = _browsers\.ProfileDirFor\(a\);') { $errors += 'MainWindow: CDP branch does not resolve the per-account profile dir first (Task 9)' }
if ($mw -notmatch 'await session\.LaunchAsync\(a\.Browser, requestedProfile, url, fill, a\.Email, proxy\.Arg\);') { $errors += 'MainWindow: CDP branch does not launch the session with the per-account profile' }
if ($mw -notmatch 'session\.EffectiveProfileDir') { $errors += 'MainWindow: CDP open log does not note the effective (possibly suffixed) session profile (Task 9)' }
if ($mw -notmatch 'catch \(Exception cdpEx\) when \(a\.Browser == "Firefox"\)') { $errors += 'MainWindow: Firefox CDP failure is not caught separately for the Extension fallback (Task 8)' }
if ($mw -notmatch 'L\.T\("Cdp_FirefoxFallback"\)') { $errors += 'MainWindow: Firefox CDP fallback dialog message (Cdp_FirefoxFallback) missing (Task 8)' }
if ($mw -notmatch 'L\.T\("Title_CdpFallback"\)') { $errors += 'MainWindow: Firefox CDP fallback dialog title (Title_CdpFallback) missing (Task 8)' }
if ($mw -notmatch '(?s)cdp\.FillFinished \+= .*?AutoSaveSingleCreated\(effectiveEmail') { $errors += 'MainWindow: StartSignupAsync does not auto-save a single CDP create on FillFinished (Task 3)' }
if ($mw -notmatch '(?s)cdp\.FillFinished \+= .*?SaveBulkEntry\(entry\)') { $errors += 'MainWindow: StartBulkEntry does not save a bulk CDP row on FillFinished' }
if ($mw -notmatch 'cdp\.Exited \+= .*?OnBulkWindowClosed\(entry, cdp\.Outcome\)') { $errors += 'MainWindow: StartBulkEntry does not fail the row when the CDP browser exits (v0.25 Item 11: outcome signal)' }
if ($mw -notmatch 'cdp != null \? L\.T\("Cr_OpenedCdp"\)') { $errors += 'MainWindow: Create status does not show the CDP method (Cr_OpenedCdp)' }
if ($mw -notmatch '(?s)var \(window, cdp\) = await StartSignupAsync') { $errors += 'MainWindow: StartBulkEntry does not take the CDP session from StartSignupAsync' }

# 7. Extension path untouched.
if ($browserSvc -notmatch '--load-extension=') { $errors += 'BrowserService: OpenBrowserWithExtension lost --load-extension (regression)' }
if ($browserSvc -match 'remote-debugging-port') { $errors += 'BrowserService: extension path gained a debugging port (must stay untouched)' }
if ($bridge -notmatch '\["skipRecovery"\] = fill\.SkipRecoveryEmail \? "true" : "false"') { $errors += 'NativeHostBridge: WritePendingFill lost skipRecovery (Task 4 regression)' }
if ($mw -notmatch 'private void PollCompletedCreation\(\)') { $errors += 'MainWindow: PollCompletedCreation missing (Task 3 regression)' }
if ($mw -notmatch 'NativeHostBridge\.WritePendingFill\(fill, a\.Email') { $errors += 'MainWindow: extension pending-fill write missing (regression)' }

# 8. i18n: 5 keys in all 4 files, identical counts.
$counts = @{}
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $sx = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($key in 'Br_ExternalFillMethod', 'Br_ExternalFillMethodNote', 'Cr_OpenedCdp', 'Cdp_FirefoxFallback', 'Cdp_FirefoxFallbackFmt', 'Title_CdpFallback') {
    if ($sx -notmatch "x:Key=`"$key`"") { $errors += "Strings.${lang}: $key key missing" }
  }
  $counts[$lang] = ([regex]::Matches($sx, 'x:Key="')).Count
}
if (($counts['en'] -ne $counts['ur']) -or ($counts['en'] -ne $counts['bn']) -or ($counts['en'] -ne $counts['es'])) {
  $errors += "Strings: key counts differ across languages (en=$($counts['en']) ur=$($counts['ur']) bn=$($counts['bn']) es=$($counts['es']))"
}

# 9. No new NuGet packages (offline build must not break).
$pkgCount = ([regex]::Matches($csproj, 'PackageReference Include=')).Count
if ($pkgCount -ne 4) { $errors += "csproj: PackageReference count is $pkgCount, expected 4 (no new NuGet allowed)" }

# 10. Neighbour tasks untouched (Task 3 auto-save, Task 1 Low Resource, Task 4 built-in skip).
if ($mw -notmatch '(?s)window\.FillFinished \+= .*?AutoSaveSingleCreated\(effectiveEmail') { $errors += 'MainWindow: Task 3 auto-save on built-in FillFinished missing (regression)' }
if ($mwXaml -notmatch 'x:Name="SetLowResource"') { $errors += 'MainWindow.xaml: SetLowResource checkbox missing (Task 1 regression)' }
if ($bw -notmatch 'skipRecovery = _fill\.SkipRecoveryEmail,') { $errors += 'BrowserWindow: fill JSON lost skipRecovery (Task 4 regression)' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-cdp NEGATIVE TEST FAILED: script passed on the old (no-CDP) pattern'; exit 1 }
  Write-Host "check-cdp negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-cdp FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-cdp OK (CDP launch + /json + WS + Page/Runtime + reserved ports + reserved profile dirs + no spoofing + driver parity + skipRecovery + setting default Extension + Browser-tab combo + single/bulk auto-save + Firefox -no-remote + 60 s discovery + Firefox Extension fallback + 6 i18n keys x4 + no new NuGet; extension path + Tasks 1/3/4 untouched).'
