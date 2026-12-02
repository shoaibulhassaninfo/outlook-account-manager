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
# 13. v0.27 (Item 1, Firefox BiDi) + v0.41 (Item G): Firefox
#     launches run on the account's PERSISTENT profile dir (the
#     same lock-probe resolution as Chromium) — the old fresh temp
#     profile per launch DELETED the sign-in on stop, so a dashboard
#     reopen asked for login again. The temp-profile helpers stay
#     (legacy cleanup guard in the Exited handler) but the launch
#     never uses them; an already-running Firefox is detected at
#     launch (CountRunningFirefoxProcesses, count only, no paths);
#     discovery watches stderr for the
#     "WebDriver BiDi listening on ws://..." line (TryParseBidiUrl)
#     and probes it with session.new — v0.41: BiDi is now the ONLY
#     route (CDP removed in Firefox 141, /json is never polled);
#     the BiDi transport drives the same driver over
#     browsingContext.getTree + browsingContext.navigate +
#     script.evaluate, with BidiListening/BidiSession stages.
# 14. v0.27 (Item 4-CDP, proxy auth over CDP): when proxy
#     credentials are supplied, LaunchAsync takes optional
#     proxyUser/proxyPass and the Chromium CDP session enables the
#     Fetch domain (handleAuthRequests) and answers
#     Fetch.authRequired with Fetch.continueWithAuth
#     (ProvideCredentials) — proxy challenges only, never a site's
#     own basic auth. That needs the persistent receive loop
#     (StartReceiveLoop + pending-request map + event dispatch);
#     credentials NEVER reach a log/detail/exception
#     (RedactProxyCredentials).
# 15. v0.27 (Item 3a, Chrome pacing): the CDP tick is slower on
#     Chrome only (~3.0-4.2 s: ChromeTickMinMs 3000 +
#     ChromeTickJitterMs 1200) — Edge/Firefox keep 1700 + 900.
#     TickPacingFor decides by browser kind; the fill loop uses
#     TickDelayMs, never the raw constants.
# 16. v0.38 (DuckDuckGo CDP via the Store alias): the alias exits at
#     once by design and forwards its args to the real CEF browser,
#     so CDP is attempted through it — the launcher exit is never a
#     failure, the port is polled until the deadline, and a
#     DuckDuckGo that was already running (no debugging port) fails
#     fast with its own message — never "another copy already
#     running". Chrome switches CEF does not know (--user-data-dir,
#     --new-window, --load-extension) are never passed to DDG; the
#     failure text names DuckDuckGo + the Store alias; the silent
#     Create default never picks an alias-launched browser; the
#     extension loader refuses DuckDuckGo honestly.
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
  # v0.27 (Item 1 + Item 4-CDP + Item 3a): no BiDi discovery, no
  # temp profile, no Fetch auth, Chrome paced like the rest.
  $cdp = $cdp.Replace('CreateFirefoxTempProfileDir', 'CreateFirefoxTempProfileDirOff')
  $cdp = $cdp.Replace('TryParseBidiUrl', 'TryParseBidiUrlOff')
  $cdp = $cdp.Replace('Fetch.enable', 'Fetch.enableOff')
  $cdp = $cdp.Replace('ChromeTickMinMs = 3000', 'ChromeTickMinMs = 1700')
  $cdp = $cdp.Replace('TickPacingFor', 'TickPacingForOff')
  $cdp = $cdp.Replace('RedactProxyCredentials', 'RedactProxyCredentialsOff')
  # v0.38 (DuckDuckGo alias launch): no alias routing, no DDG args
  # builder, no per-browser failure text, no already-running probe.
  $cdp = $cdp.Replace('IsAliasLaunchedBrowser', 'IsAliasLaunchedBrowserOff')
  $cdp = $cdp.Replace('BuildDuckDuckGoLaunchArgs', 'BuildDuckDuckGoLaunchArgsOff')
  $cdp = $cdp.Replace('BuildAttachFailureMessage', 'BuildAttachFailureMessageOff')
  $cdp = $cdp.Replace('DuckDuckGo is a Store app launched through its execution alias', 'DuckDuckGo is a Store app')
  $cdp = $cdp.Replace('CountRunningDuckDuckGoProcesses', 'CountRunningDuckDuckGoProcessesOff')
  $cdp = $cdp.Replace('DuckDuckGoAlreadyRunning: ', 'DuckDuckGoAlreadyRunningOff: ')
  $cdp = $cdp.Replace('AliasLaunchShouldFailFast', 'AliasLaunchShouldFailFastOff')
  # v0.41 (Firefox BiDi-first): no derived /session url, no
  # normalization, /json polled for Firefox again.
  $cdp = $cdp.Replace('BuildFirefoxBidiUrl', 'BuildFirefoxBidiUrlOff')
  $cdp = $cdp.Replace('NormalizeBidiUrl', 'NormalizeBidiUrlOff')
  $browserSvc = $browserSvc.Replace('IsAliasLaunchedBrowser', 'IsAliasLaunchedBrowserOff')
  $browserSvc = $browserSvc.Replace('cannot load this extension', 'cannot load this add-on')
  $mw = $mw.Replace('IsAliasLaunchedBrowser', 'IsAliasLaunchedBrowserOff')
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
if ($cdp -notmatch 'Firefox no longer speaks CDP') { $errors += 'CdpBrowserService: the Firefox no-CDP honest-limit note is missing (CDP was removed in Firefox 141 — the failure text must say so)' }
if ($cdp -match 'Firefox CDP support is partial') { $errors += 'CdpBrowserService: stale "Firefox CDP support is partial" text still present (CDP was removed in Firefox 141 — Firefox is BiDi-only now)' }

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
if ($mw -notmatch 'var requestedProfile = .*_browsers\.ProfileDirFor\(a\);') { $errors += 'MainWindow: CDP branch does not resolve the per-account profile dir first (Task 9)' }
if ($mw -notmatch 'await session\.LaunchAsync\(a\.Browser, requestedProfile, url, fill, a\.Email, proxy\.Arg(, proxy\.User, proxy\.Pass)?\);') { $errors += 'MainWindow: CDP branch does not launch the session with the per-account profile' }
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

# 13. v0.27 (Item 1): Firefox BiDi + persistent profile dir (v0.41 Item G).
if ($cdp -notmatch 'CreateFirefoxTempProfileDir') { $errors += 'CdpBrowserService: CreateFirefoxTempProfileDir missing (legacy temp-profile helper must stay for the Exited-handler cleanup guard)' }
if ($cdp -notmatch 'OAM-Firefox-') { $errors += 'CdpBrowserService: Firefox temp profile prefix OAM-Firefox- missing' }
if ($cdp -match 'attemptDir = CreateFirefoxTempProfileDir\(\)') { $errors += 'CdpBrowserService: Firefox launch still uses the fresh temp profile dir (v0.41 Item G: the temp profile deleted the sign-in on stop — use the persistent dir)' }
if ($cdp -notmatch '(?s)if \(isFirefox\)\s*\{[^}]*ResolveLaunchProfileDirLocked\(profileDir') { $errors += 'CdpBrowserService: Firefox launch does not resolve the persistent dir with the lock probe (v0.41 Item G)' }
if ($cdp -notmatch 'TryDeleteFirefoxTempProfileDir') { $errors += 'CdpBrowserService: Firefox temp profile is never cleaned up (TryDeleteFirefoxTempProfileDir missing)' }
if ($cdp -notmatch 'public static string CreateFirefoxTempProfileDir\(\)') { $errors += 'CdpBrowserService: CreateFirefoxTempProfileDir is not public static (test must drive it)' }
if ($cdp -notmatch '(?s)if \(!browser\.Kind\.Equals\("Firefox".*?Directory\.CreateDirectory\(profileDir\)') { $errors += 'CdpBrowserService: LaunchAsync still creates the account profile dir for Firefox (temp profile only)' }
if ($cdp -notmatch 'WriteFirefoxFirstRunPrefs\(attemptDir\)') { $errors += 'CdpBrowserService: Firefox first-run prefs are not written into the launch dir' }
if ($cdp -notmatch 'WriteFirefoxProxyPrefs\(attemptDir, proxyArg\)') { $errors += 'CdpBrowserService: Firefox proxy prefs are not written into the launch dir' }
if ($cdp -notmatch 'CountRunningFirefoxProcesses') { $errors += 'CdpBrowserService: already-running Firefox is not detected at launch (CountRunningFirefoxProcesses missing)' }
if ($cdp -notmatch 'FirefoxAlreadyRunning') { $errors += 'CdpBrowserService: already-running Firefox is not reported in the trace (FirefoxAlreadyRunning missing)' }
if ($cdp -notmatch 'TryParseBidiUrl') { $errors += 'CdpBrowserService: BiDi URL is not parsed out of stderr (TryParseBidiUrl missing)' }
if ($cdp -notmatch 'WebDriver BiDi listening on ') { $errors += 'CdpBrowserService: BiDi stderr marker ("WebDriver BiDi listening on ") missing' }
if ($cdp -notmatch 'session\.new') { $errors += 'CdpBrowserService: BiDi session.new missing (BiDi attach never starts a session)' }
if ($cdp -notmatch 'browsingContext\.getTree') { $errors += 'CdpBrowserService: BiDi browsingContext.getTree missing (page context never found)' }
if ($cdp -notmatch 'browsingContext\.navigate') { $errors += 'CdpBrowserService: BiDi browsingContext.navigate missing' }
if ($cdp -notmatch 'script\.evaluate') { $errors += 'CdpBrowserService: BiDi script.evaluate missing (fill driver has no BiDi transport)' }
if ($cdp -notmatch 'TryPickBidiContext') { $errors += 'CdpBrowserService: TryPickBidiContext missing (getTree result never picks a page context)' }
if ($cdp -notmatch 'BidiListening') { $errors += 'CdpBrowserService: AttachStage.BidiListening missing' }
if ($cdp -notmatch 'BidiSession') { $errors += 'CdpBrowserService: AttachStage.BidiSession missing' }
if ($cdp -notmatch 'TransportBidi') { $errors += 'CdpBrowserService: BiDi transport marker (TransportBidi) missing' }
if ($cdp -notmatch '_discoveredTransport') { $errors += 'CdpBrowserService: discovered transport is not tracked (_discoveredTransport missing)' }

# 14. v0.27 (Item 4-CDP): proxy auth over CDP (Chromium only).
if ($cdp -notmatch 'string\? proxyUser = null, string\? proxyPass = null') { $errors += 'CdpBrowserService: LaunchAsync lacks the optional proxyUser/proxyPass parameters' }
if ($cdp -notmatch 'Fetch\.enable') { $errors += 'CdpBrowserService: Fetch.enable missing (proxy-auth domain never enabled)' }
if ($cdp -notmatch 'handleAuthRequests') { $errors += 'CdpBrowserService: Fetch.enable does not set handleAuthRequests' }
if ($cdp -notmatch 'if \(HasProxyCredentials') { $errors += 'CdpBrowserService: Fetch.enable is not gated on supplied proxy credentials' }
if ($cdp -notmatch 'Fetch\.authRequired') { $errors += 'CdpBrowserService: Fetch.authRequired is never handled (proxy challenge unanswered)' }
if ($cdp -notmatch 'Fetch\.continueWithAuth') { $errors += 'CdpBrowserService: Fetch.continueWithAuth missing (challenge never answered)' }
if ($cdp -notmatch 'ProvideCredentials') { $errors += 'CdpBrowserService: auth answer is not ProvideCredentials' }
if ($cdp -notmatch 'BuildFetchContinueWithAuthParams') { $errors += 'CdpBrowserService: BuildFetchContinueWithAuthParams missing (auth params builder)' }
if ($cdp -notmatch 'ShouldAnswerProxyAuth') { $errors += 'CdpBrowserService: ShouldAnswerProxyAuth missing (proxy-only challenge gate)' }
if ($cdp -notmatch 'StartReceiveLoop') { $errors += 'CdpBrowserService: persistent receive loop missing (StartReceiveLoop) — Fetch events could never be answered' }
if ($cdp -notmatch '_pendingCommands') { $errors += 'CdpBrowserService: pending-request map missing (_pendingCommands)' }
if ($cdp -notmatch 'ReceiveLoopAsync') { $errors += 'CdpBrowserService: ReceiveLoopAsync missing' }
if ($cdp -notmatch 'HandleFetchAuthRequiredAsync') { $errors += 'CdpBrowserService: HandleFetchAuthRequiredAsync missing' }
if ($cdp -notmatch 'RedactProxyCredentials') { $errors += 'CdpBrowserService: RedactProxyCredentials missing (credentials must never reach a log/detail/exception)' }
if ($cdp -match '\+ _proxyPass') { $errors += 'CdpBrowserService: proxy password is concatenated into a message (credential leak)' }
if ($cdp -match '\+ _proxyUser') { $errors += 'CdpBrowserService: proxy username is concatenated into a message (credential leak)' }
if ($cdp -notmatch 'FirefoxAuthProxyNeedsExtension') { $errors += 'CdpBrowserService: Firefox + auth proxy guidance missing (BiDi has no proxy-auth API — Extension method)' }

# 15. v0.27 (Item 3a): Chrome ticks slower than Edge/Firefox.
if ($cdp -notmatch 'ChromeTickMinMs = 3000') { $errors += 'CdpBrowserService: Chrome tick base is not 3000 ms (Item 3a)' }
if ($cdp -notmatch 'ChromeTickJitterMs = 1200') { $errors += 'CdpBrowserService: Chrome tick jitter is not +1200 ms (3.0-4.2 s range, Item 3a)' }
if ($cdp -notmatch 'TickMinMs = 1700') { $errors += 'CdpBrowserService: default tick base is not 1700 ms (Edge/Firefox must stay 1.7-2.6 s)' }
if ($cdp -notmatch 'TickJitterMs = 900') { $errors += 'CdpBrowserService: default tick jitter is not +900 ms' }
if ($cdp -notmatch 'TickPacingFor') { $errors += 'CdpBrowserService: TickPacingFor missing (pacing must decide by browser kind)' }
if ($cdp -notmatch 'TickDelayMs\(\)') { $errors += 'CdpBrowserService: fill loop does not use TickDelayMs (per-kind pacing)' }
if ($cdp -match 'Task\.Delay\(TickMinMs \+ Random') { $errors += 'CdpBrowserService: fill loop still uses the raw TickMinMs delay (Chrome would tick at the old pace)' }

# 16. v0.38 (DuckDuckGo CDP via the Store alias).
if ($browserSvc -notmatch 'public static bool IsAliasLaunchedBrowser\(') { $errors += 'BrowserService: IsAliasLaunchedBrowser missing (DuckDuckGo is alias-launched, v0.38)' }
if ($cdp -notmatch 'IsAliasLaunchedBrowser\(browser\.Kind\)') { $errors += 'CdpBrowserService: alias-launch branch missing (IsAliasLaunchedBrowser never consulted on the launch path, v0.38)' }
if ($cdp -notmatch 'public static string BuildDuckDuckGoLaunchArgs\(') { $errors += 'CdpBrowserService: BuildDuckDuckGoLaunchArgs missing (DDG launch args builder, v0.38)' }
if ($cdp -notmatch '(?s)BuildDuckDuckGoLaunchArgs\(int port.*?--remote-debugging-port=\{port\}') { $errors += 'CdpBrowserService: DDG launch args lack the debugging port (v0.38)' }
if ($cdp -notmatch 'public static string BuildAttachFailureMessage\(') { $errors += 'CdpBrowserService: BuildAttachFailureMessage missing (per-browser attach failure text, v0.38)' }
if ($cdp -notmatch 'DuckDuckGo is a Store app launched through its execution alias') { $errors += 'CdpBrowserService: DDG failure text does not name the Store alias (v0.38)' }
if ($cdp -notmatch 'public static int CountRunningDuckDuckGoProcesses\(\)') { $errors += 'CdpBrowserService: CountRunningDuckDuckGoProcesses missing (already-running DDG detection, v0.38)' }
if ($cdp -notmatch 'DuckDuckGoAlreadyRunning: ') { $errors += 'CdpBrowserService: already-running DuckDuckGo is not reported in the trace (v0.38)' }
if ($cdp -notmatch 'public static bool AliasLaunchShouldFailFast\(') { $errors += 'CdpBrowserService: AliasLaunchShouldFailFast missing (already-running DDG fails fast, v0.38)' }
# v0.43 (Item 12): the 2026-12-01 live dialog showed the generic
# branch with a launch-time count of 0 — the count covered "DDG"
# only, so a real "DuckDuckGo" process was invisible. Harden the
# diagnostics (NO launch behaviour change): count both names,
# re-count at attach-failure time (trace + detail), and log the
# exact alias args in the trace.
if ($cdp -notmatch 'GetProcessesByName\("DDG"\)') { $errors += 'CdpBrowserService: CountRunningDuckDuckGoProcesses no longer counts "DDG" (v0.43 Item 12)' }
if ($cdp -notmatch 'GetProcessesByName\("DuckDuckGo"\)') { $errors += 'CdpBrowserService: CountRunningDuckDuckGoProcesses does not count "DuckDuckGo" — the 2026-12-01 live detect never fires (v0.43 Item 12)' }
if ($cdp -notmatch 'DuckDuckGoRunningAtFailure: ') { $errors += 'CdpBrowserService: no re-count at attach-failure time (DuckDuckGoRunningAtFailure note missing, v0.43 Item 12)' }
if ($cdp -notmatch 'ddgRunningNow') { $errors += 'CdpBrowserService: the attach-failure detail does not use the re-count (ddgRunningNow missing, v0.43 Item 12)' }
if ($cdp -notmatch 'AliasArgs: ') { $errors += 'CdpBrowserService: the exact alias args are not logged in the trace (AliasArgs note missing, v0.43 Item 12)' }
if ($cdp -notmatch '_lastLaunchArgs = args;') { $errors += 'CdpBrowserService: the launch args are not stored for the trace (_lastLaunchArgs missing, v0.43 Item 12)' }
# v0.43 (Item 13): DuckDuckGo can NEVER load the extension (only
# Bitwarden + LastPass) — yet the v0.40 45 s watchdog fired for DDG,
# so some path paired DDG + Extension. Force CDP for DDG (same
# browser, method only — NEVER a silent fallback to another
# browser): the launch condition, the form display, and a clear
# log line at creation start. The watchdog Yes -> CDP path stays
# as the safety net for other browsers.
if ($mw -notmatch 'IsAliasLaunchedBrowser\(a\.Browser\)') { $errors += 'MainWindow: OpenAccountAsync does not force CDP for DuckDuckGo (DDG + Extension still pairs — the 45 s watchdog fires again, v0.43 Item 13)' }
if ($mw -notmatch '(?s)private string EffectiveFillMethodFor.*?IsAliasLaunchedBrowser\(browser\)') { $errors += 'MainWindow: EffectiveFillMethodFor does not return CDP for DuckDuckGo (the form still shows Extension for a browser that cannot run it, v0.43 Item 13)' }
if ($mw -notmatch 'fill method forced to CDP for') { $errors += 'MainWindow: no creation-start log line for the forced DDG -> CDP switch (v0.43 Item 13)' }
if ($mw -notmatch 'ExternalFillMethod = CdpBrowserService\.FillMethodCdp') { $errors += 'MainWindow: the watchdog Yes -> CDP path is gone (PollExtensionWatchdog must still switch the setting to CDP, v0.43 Item 13)' }
if ($mw -notmatch 'IsAliasLaunchedBrowser\(k\)') { $errors += 'MainWindow: RecommendedCreateBrowser never skips alias-launched browsers (v0.38)' }
if ($browserSvc -notmatch 'DuckDuckGo cannot load this extension') { $errors += 'BrowserService: OpenBrowserWithExtension does not refuse DuckDuckGo honestly (v0.38)' }

# 17. v0.41 (Firefox BiDi-first: CDP removed in Firefox 141).
#     The BiDi websocket lives at ws://127.0.0.1:{port}/session on
#     the SAME port as --remote-debugging-port; the pre-0.41 code
#     connected to the bare stderr URL (no /session) so the
#     handshake failed and discovery burned the deadline on /json
#     (HTTP 404 since Firefox 141). Firefox discovery is BiDi-only
#     now: the derived /session URL is probed as soon as the port
#     listens, the stderr URL is a second candidate, /json is never
#     polled for Firefox, and a deadline failure names the
#     BidiSession stage with what was actually seen.
if ($cdp -notmatch 'public static string BuildFirefoxBidiUrl\(int port\)') { $errors += 'CdpBrowserService: BuildFirefoxBidiUrl missing (derived BiDi url builder, v0.41)' }
if ($cdp -notmatch '"ws://127\.0\.0\.1:" \+ port \+ "/session"') { $errors += 'CdpBrowserService: derived BiDi url does not carry the /session path (v0.41)' }
if ($cdp -notmatch 'public static string NormalizeBidiUrl\(string url\)') { $errors += 'CdpBrowserService: NormalizeBidiUrl missing (BiDi urls must be normalized to /session, v0.41)' }
if ($cdp -notmatch 'webSocketUrl = NormalizeBidiUrl\(webSocketUrl\)') { $errors += 'CdpBrowserService: TryParseBidiUrl does not normalize the stderr BiDi url to /session (v0.41)' }
if ($cdp -notmatch 'bidiUrl = NormalizeBidiUrl\(bidiUrl\)') { $errors += 'CdpBrowserService: TryProbeBidiAsync does not normalize its BiDi url to /session (v0.41)' }
if ($cdp -notmatch 'BuildFirefoxBidiUrl\(Port\)') { $errors += 'CdpBrowserService: discovery never probes the derived BiDi url (v0.41)' }
if ($cdp -notmatch '(?s)if \(portListening\)\s*\{.*?if \(!isFirefox\)\s*\{.*?GetAsync\(\$"http://127\.0\.0\.1:\{Port\}/json/list"\)') { $errors += 'CdpBrowserService: /json/list is not guarded to Chromium only — Firefox must never poll it (removed in Firefox 141, v0.41)' }
if ($cdp -notmatch '(?s)if \(isFirefox\)\s*\{.*?AttachFailedException\(AttachStage\.BidiSession') { $errors += 'CdpBrowserService: Firefox deadline failure does not name the BidiSession stage (v0.41)' }
if ($cdp -notmatch 'WebDriver BiDi never announced itself') { $errors += 'CdpBrowserService: Firefox deadline detail does not name the BiDi-never-announced case (v0.41)' }
if ($cdp -notmatch '_bidiHandshakeRejected') { $errors += 'CdpBrowserService: definitive BiDi handshake rejection is not recorded for a fast fail (v0.41)' }

# 18. v0.41 (Item G): graceful close — a killed browser does not
# flush its in-memory cookies, so the sign-in made during creation
# was lost on reopen. StopAsync closes cleanly first (CDP
# Browser.close / BiDi browser.close, ~6 s cap) and kills ONLY a
# browser that will not die.
if ($cdp -notmatch 'TryCloseBrowserGracefullyAsync') { $errors += 'CdpBrowserService: TryCloseBrowserGracefullyAsync missing (Item G: graceful close before the kill)' }
if ($cdp -notmatch 'SendCommandAsync\("Browser\.close"') { $errors += 'CdpBrowserService: graceful close must send CDP Browser.close (Item G)' }
if ($cdp -notmatch 'SendBidiCommandAsync\("browser\.close"') { $errors += 'CdpBrowserService: graceful close must send BiDi browser.close (Item G)' }
if ($cdp -notmatch 'if \(!closedGracefully && Process is \{ HasExited: false \}\)') { $errors += 'CdpBrowserService: the kill must run ONLY when the graceful close failed (Item G)' }
if ($cdp -notmatch 'closedGracefully = await TryCloseBrowserGracefullyAsync\(\)') { $errors += 'CdpBrowserService: StopAsync must attempt the graceful close FIRST (Item G)' }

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
Write-Host 'check-cdp OK (CDP launch + /json + WS + Page/Runtime + reserved ports + reserved profile dirs + no spoofing + driver parity + skipRecovery + setting default Extension + Browser-tab combo + single/bulk auto-save + Firefox -no-remote + 60 s discovery + Firefox Extension fallback + 6 i18n keys x4 + no new NuGet; extension path + Tasks 1/3/4 untouched; v0.27: Firefox BiDi + fresh temp profile + already-running detection + Fetch proxy auth over CDP (persistent receive loop, credentials never logged) + Chrome tick slower 3.0-4.2 s; v0.38: DuckDuckGo CDP via the Store alias (alias exit ignored, port polled to deadline, already-running fails fast, per-browser failure text, no Chrome-only switches for DDG, silent Create default never picks an alias browser); v0.41: Firefox BiDi-only (CDP removed in Firefox 141 — derived /session url on the debugging port, stderr url normalized, /json never polled for Firefox, BidiSession deadline stage, handshake-reject fast fail) + persistent Firefox profile dir (Item G) + graceful close (Browser.close/browser.close first, kill only on failure).'
