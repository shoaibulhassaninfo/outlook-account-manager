# CDP attach-stage logging audit (v0.17, Task 3, part of the local-first gate).
# The 0.16 Firefox failure came back as a generic "could not be
# attached" — nobody could tell whether the process died, the port
# never listened, /json/list stayed silent, the target list was empty
# / wrongly shaped, or the WebSocket failed. This script proves the
# attach now names its exact stage, in the log AND in the dialog.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Stages: AttachStage names every step (Launch, ProcessAlive,
#     PortListening, JsonEndpoint, JsonTargets, FirstRunStall,
#     ProcessExited, WebSocket, Attached).
#  2. Discovery order: the TCP port wait (IsPortListeningAsync, bare
#     TcpClient connect) runs BEFORE /json/list is asked, and the GET
#     only runs once the port listens — a silent port and a silent
#     endpoint are different stages, not one timeout.
#  3. /json tolerance: TryPickPageTarget (public static, pure) accepts
#     a bare array OR an object with a "targets" array, counts a page
#     target even without a "type" when it carries a
#     webSocketDebuggerUrl (Firefox tolerance), and never throws on a
#     bad shape (JsonException caught — a wrong shape is a reported
#     stage, not a crash).
#  4. Stage plumbing: AttachFailedException carries Stage / Detail /
#     Trace and its message reads "Stage: <stage> — <detail>";
#     DescribeFailure (public static) extracts that line from any
#     wrapped failure; ClassifyAttachStage (public static, pure)
#     maps discovery state to the stage; ConnectAndNavigateAsync
#     names the WebSocket stage; LaunchAsync records
#     LastAttachStage / LastAttachDetail / LastAttachTrace.
#  5. First-run stall: FirstRunStallAfter (15 s) — port open, process
#     alive, /json/list silent — is its own stage, not a dead port.
#  6. Fallback dialog: MainWindow shows the Firefox CDP -> Extension
#     fallback ONCE per session (_firefoxCdpFallbackShown guard —
#     later failures in the same run are logged only, never nagged
#     again); the dialog carries the stage (Cdp_FirefoxFallbackFmt);
#     the log line is written EVERY time (it sits before the guard,
#     not inside it).
#  7. i18n: Cdp_FirefoxFallbackFmt exists in all 4 Strings files, and
#     all 4 files have identical key counts.
#  8. Live test: tests/CdpAttachStage runs the REAL service against
#     stub /json/list endpoints (port-not-listening / empty /json /
#     bad shape / first-run stall / good target / dead ws endpoint)
#     and must exit 0. NOTE: this Linux sandbox blocks loopback TCP
#     from .NET processes, so the live sections SKIP here with a loud
#     warning instead of failing — the full live run happens on
#     Windows CI / the user's PC, where loopback works.
#  9. Neighbour rules untouched: the -no-remote Firefox launch, 60 s
#     Firefox discovery, port/profile reservation, one relaunch retry
#     and the Firefox Extension fallback itself (check-cdp.ps1 owns
#     those rules) are still present.
# 10. v0.18 (Item 1): pre-launch profile-lock probe. A bare
#     File.Exists(parent.lock) is NOT proof of a live holder — a
#     killed process leaves the lock behind, and the 0.17 hint
#     blamed "already in use" on a stale file. The launch must
#     probe the lock (Windows: delete probe; Unix: exclusive open),
#     clear a STALE lock and launch, send a LIVE lock to a fresh
#     suffixed dir, capture stderr, and hint only what the probe
#     proved in the ProcessExited detail.
# 11. v0.27 (Item 1): Firefox WebDriver BiDi stages
#     (BidiListening + BidiSession) + persistent profile dir
#     (v0.41 Item G — the old fresh temp profile per launch deleted
#     the sign-in on stop). Discovery watches stderr for the BiDi
#     URL (TryParseBidiUrl) and answers it with session.new; the
#     Firefox launch resolves the PERSISTENT account dir with the
#     lock probe (same as Chromium); an already-running Firefox is
#     detected at launch (CountRunningFirefoxProcesses) and named in
#     the trace (FirefoxAlreadyRunning).
# 12. v0.41 (Firefox BiDi-first: CDP removed in Firefox 141).
#     The BiDi websocket is at ws://127.0.0.1:{port}/session on
#     the SAME port as --remote-debugging-port — discovery probes
#     that DERIVED url as soon as the port listens (no longer
#     depends on stderr), normalizes every BiDi URL to /session,
#     never polls /json/list for Firefox, and names the
#     BidiSession stage at the deadline with what was actually
#     seen. A definitive handshake rejection (HTTP 404/403) fails
#     fast instead of re-probing until the deadline.
# 13. v0.51 (Items 1/2/3): every event-arg type the linked
#     CdpBrowserService.cs uses must have a mirror class in
#     tests/CdpAttachStage/Stubs.cs — the test project links the
#     service but NOT the WPF BrowserWindow file where the real
#     types live, so a new event-arg type without a mirror fails
#     the test project's compile (CS0246) and stops build.ps1.
#     Checked dynamically: every EventHandler<*EventArgs> named
#     in the service must appear as a class in Stubs.cs.
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - no TCP port wait, no /json tolerance, no stage on the
# exception, no once-per-session guard, no staged dialog text.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$cdp = Get-Content -Raw (Join-Path $src 'Services/CdpBrowserService.cs')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Simulate the pre-Task-3 pattern: generic failure, no port wait,
  # no /json tolerance, no stage plumbing, dialog every time.
  $cdp = $cdp.Replace('IsPortListeningAsync', 'IsPortListeningOff')
  $cdp = $cdp.Replace('TryPickPageTarget', 'TryPickPageTargetOff')
  $cdp = $cdp.Replace('ClassifyAttachStage', 'ClassifyAttachStageOff')
  $cdp = $cdp.Replace('FirstRunStall', 'FirstRunStallOff')
  $cdp = $cdp.Replace('DescribeFailure', 'DescribeFailureOff')
  $cdp = $cdp.Replace('ConnectAndNavigateAsync', 'ConnectAndNavigateOff')
  # v0.27 (Item 1): simulate the pre-0.27 launch with no BiDi
  # discovery and no temp profile (account dir + /json only).
  $cdp = $cdp.Replace('TryParseBidiUrl', 'TryParseBidiUrlOff')
  $cdp = $cdp.Replace('CreateFirefoxTempProfileDir', 'CreateFirefoxTempProfileDirOff')
  $cdp = $cdp.Replace('CountRunningFirefoxProcesses', 'CountRunningFirefoxProcessesOff')
  $cdp = $cdp.Replace('BidiListening', 'BidiListeningOff')
  $cdp = $cdp.Replace('BidiSession', 'BidiSessionOff')
  # v0.41 (Firefox BiDi-first): no derived /session url, no
  # normalization — the pre-0.41 bare-URL + /json pattern.
  $cdp = $cdp.Replace('BuildFirefoxBidiUrl', 'BuildFirefoxBidiUrlOff')
  $cdp = $cdp.Replace('NormalizeBidiUrl', 'NormalizeBidiUrlOff')
  $cdp = $cdp.Replace('ResolveLaunchProfileDirLocked', 'ReserveProfileDirLocked')
  $cdp = $cdp.Replace('IsProfileLockLive', 'IsProfileLockLiveOff')
  $cdp = $cdp.Replace('TryClearStaleProfileLock', 'TryClearStaleProfileLockOff')
  $mw = $mw.Replace('_firefoxCdpFallbackShown', '_firefoxCdpFallbackShownOff')
  $mw = $mw.Replace('Cdp_FirefoxFallbackFmt', 'Cdp_FirefoxFallbackFmtOff')
}

# 1. Stages: every step named.
foreach ($stage in 'Launch', 'ProcessAlive', 'PortListening', 'JsonEndpoint', 'JsonTargets', 'FirstRunStall', 'ProcessExited', 'WebSocket', 'Attached', 'BidiListening', 'BidiSession') {
  if ($cdp -notmatch "public const string $stage = `"$stage`";") { $errors += "CdpBrowserService: AttachStage.$stage missing" }
}

# 2. Discovery order: TCP port wait before /json/list, GET gated on it.
# v0.56 collateral: the handshake fallback (FetchFreshPageCandidatesAsync)
# also GETs /json/list, earlier in the file than discovery — the order
# rule is about DISCOVERY, so both positions are measured from the
# DiscoverWebSocketUrlAsync method start.
if ($cdp -notmatch 'IsPortListeningAsync') { $errors += 'CdpBrowserService: IsPortListeningAsync missing (TCP port wait)' }
if ($cdp -notmatch 'TcpClient') { $errors += 'CdpBrowserService: TCP port wait is not a TcpClient connect' }
if ($cdp -notmatch 'ConnectAsync\(IPAddress\.Loopback, port') { $errors += 'CdpBrowserService: port wait does not connect to the loopback port' }
$discoveryAt = $cdp.IndexOf('DiscoverWebSocketUrlAsync(string kind)')
$portWaitAt = if ($discoveryAt -ge 0) { $cdp.IndexOf('await IsPortListeningAsync(Port)', $discoveryAt) } else { -1 }
$jsonAt = if ($discoveryAt -ge 0) { $cdp.IndexOf('GetAsync($"http://127.0.0.1:{Port}/json/list")', $discoveryAt) } else { -1 }
if ($portWaitAt -lt 0 -or $jsonAt -lt 0 -or $portWaitAt -gt $jsonAt) { $errors += 'CdpBrowserService: the TCP port wait does not run before the /json/list GET' }
if ($cdp -notmatch '(?s)if \(portListening\)\s*\{.*?GetAsync\(\$"http://127\.0\.0\.1:\{Port\}/json/list"\)') { $errors += 'CdpBrowserService: /json/list is not gated on the port listening first' }

# 3. /json tolerance: pure classifier, both shapes, typeless page, no throw.
if ($cdp -notmatch 'public static bool TryPickPageTarget\(string jsonBody') { $errors += 'CdpBrowserService: TryPickPageTarget is not public static (test must drive the real classifier)' }
if ($cdp -notmatch 'TryGetProperty\("targets"') { $errors += 'CdpBrowserService: /json/list object-with-"targets" shape not tolerated' }
if ($cdp -notmatch '!hasType && target\.TryGetProperty\("webSocketDebuggerUrl"') { $errors += 'CdpBrowserService: page target without a "type" (Firefox shape) not tolerated' }
if ($cdp -notmatch 'catch \(JsonException') { $errors += 'CdpBrowserService: bad /json shape is not caught (must be a reported stage, not a crash)' }
if ($cdp -notmatch 'ty\.ValueKind == JsonValueKind\.String') { $errors += 'CdpBrowserService: non-string "type" in a /json target is not guarded (GetString would throw on a bad shape)' }
if ($cdp -notmatch '0 targets') { $errors += 'CdpBrowserService: empty /json/list is not reported as "0 targets"' }

# 4. Stage plumbing: exception, DescribeFailure, ClassifyAttachStage, WS stage, LastAttach*.
if ($cdp -notmatch 'public string Stage \{ get; \}') { $errors += 'CdpBrowserService: AttachFailedException.Stage missing' }
if ($cdp -notmatch 'public string Detail \{ get; \}') { $errors += 'CdpBrowserService: AttachFailedException.Detail missing' }
if ($cdp -notmatch 'public string Trace \{ get; \}') { $errors += 'CdpBrowserService: AttachFailedException.Trace missing' }
if ($cdp -notmatch '"Stage: " \+ stage \+ " — " \+ detail') { $errors += 'CdpBrowserService: AttachFailedException message does not read "Stage: <stage> — <detail>"' }
if ($cdp -notmatch 'public static string DescribeFailure\(Exception ex\)') { $errors += 'CdpBrowserService: DescribeFailure is not public static' }
if ($cdp -notmatch 'public static string ClassifyAttachStage\(bool processExited, bool portListening, bool jsonAnswered, bool stallNoted\)') { $errors += 'CdpBrowserService: ClassifyAttachStage is not public static with the discovery-state signature' }
if ($cdp -notmatch 'private async Task ConnectAndNavigateAsync\(string wsUrl, string url\)') { $errors += 'CdpBrowserService: ConnectAndNavigateAsync missing (WebSocket stage must be its own step)' }
if ($cdp -notmatch '"Stage: " \+ AttachStage\.WebSocket') { $errors += 'CdpBrowserService: WebSocket failure does not name the WebSocket stage' }
if ($cdp -notmatch 'public string LastAttachStage \{ get; private set; \}') { $errors += 'CdpBrowserService: LastAttachStage missing (caller cannot report the stage)' }
if ($cdp -notmatch 'public string LastAttachDetail \{ get; private set; \}') { $errors += 'CdpBrowserService: LastAttachDetail missing' }
if ($cdp -notmatch 'public string LastAttachTrace \{ get; private set; \}') { $errors += 'CdpBrowserService: LastAttachTrace missing' }
if ($cdp -notmatch 'LastAttachStage = lastError\.Stage;') { $errors += 'CdpBrowserService: LaunchAsync does not record the failed attempt stage' }

# 5. First-run stall: its own stage after 15 s of silence.
if ($cdp -notmatch 'FirstRunStallAfter = TimeSpan\.FromSeconds\(15\)') { $errors += 'CdpBrowserService: FirstRunStallAfter is not 15 s' }
if ($cdp -notmatch 'stallNoted \? AttachStage\.FirstRunStall : AttachStage\.JsonEndpoint') { $errors += 'CdpBrowserService: stalled /json/list does not report FirstRunStall' }

# 6. Fallback dialog: once per session, staged text, log every time.
if ($mw -notmatch 'private bool _firefoxCdpFallbackShown;') { $errors += 'MainWindow: _firefoxCdpFallbackShown flag missing (dialog must show once per session)' }
if ($mw -notmatch 'if \(!_firefoxCdpFallbackShown\)') { $errors += 'MainWindow: once-per-session guard around the Firefox fallback dialog missing' }
if ($mw -notmatch '_firefoxCdpFallbackShown = true;') { $errors += 'MainWindow: once-per-session flag is never set' }
if ($mw -notmatch 'L\.T\("Cdp_FirefoxFallbackFmt", stageLine\)') { $errors += 'MainWindow: fallback dialog does not use the staged text (Cdp_FirefoxFallbackFmt + stageLine)' }
if ($mw -notmatch 'CdpBrowserService\.DescribeFailure\(cdpEx\)') { $errors += 'MainWindow: fallback dialog does not get its stage from DescribeFailure' }
$logAt = $mw.IndexOf('_logs.Log("Error Occurred", "Firefox CDP attach failed')
$guardAt = $mw.IndexOf('if (!_firefoxCdpFallbackShown)')
if ($logAt -lt 0 -or $guardAt -lt 0 -or $logAt -gt $guardAt) { $errors += 'MainWindow: the Firefox CDP failure log line must sit BEFORE the once-per-session guard (log every time, dialog once)' }

# 7. i18n: staged fallback text in all 4 files, identical counts.
$counts = @{}
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $sx = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  if ($sx -notmatch 'x:Key="Cdp_FirefoxFallbackFmt"') { $errors += "Strings.${lang}: Cdp_FirefoxFallbackFmt key missing" }
  if ($sx -notmatch 'x:Key="Cdp_FirefoxFallbackFmt">[^<]*\{0\}') { $errors += "Strings.${lang}: Cdp_FirefoxFallbackFmt has no {0} stage placeholder" }
  $counts[$lang] = ([regex]::Matches($sx, 'x:Key="')).Count
}
if (($counts['en'] -ne $counts['ur']) -or ($counts['en'] -ne $counts['bn']) -or ($counts['en'] -ne $counts['es'])) {
  $errors += "Strings: key counts differ across languages (en=$($counts['en']) ur=$($counts['ur']) bn=$($counts['bn']) es=$($counts['es']))"
}

# 9. Neighbour rules untouched (owned by check-cdp.ps1, re-checked
#    here so this task cannot silently regress them).
if ($cdp -notmatch '-no-remote -profile') { $errors += 'CdpBrowserService: Firefox launch lost -no-remote (Task 8 regression)' }
if ($cdp -notmatch 'FirefoxDiscoveryTimeout = TimeSpan\.FromSeconds\(60\)') { $errors += 'CdpBrowserService: Firefox discovery is not 60 s (Task 8 regression)' }
if ($cdp -notmatch 'MaxLaunchAttempts = 2') { $errors += 'CdpBrowserService: relaunch retry is not 2 attempts (Task 9 regression)' }
if ($mw -notmatch 'catch \(Exception cdpEx\) when \(a\.Browser == "Firefox"\)') { $errors += 'MainWindow: Firefox CDP failure is not caught separately for the Extension fallback (Task 8 regression)' }

# 10. v0.18 (Item 1): pre-launch profile-lock probe.
if ($cdp -notmatch 'public static bool IsProfileLockLive\(string profileDir, out string lockFile\)') { $errors += 'CdpBrowserService: IsProfileLockLive is not public static (test must drive the real prober)' }
if ($cdp -notmatch 'public static bool TryClearStaleProfileLock\(string profileDir\)') { $errors += 'CdpBrowserService: TryClearStaleProfileLock is not public static' }
if ($cdp -notmatch 'private static string ResolveLaunchProfileDirLocked\(string profileDir, out bool liveLocked, out bool staleCleared\)') { $errors += 'CdpBrowserService: ResolveLaunchProfileDirLocked missing (launch must resolve the dir with a real lock probe)' }
if ($cdp -notmatch '"parent\.lock", "\.parentlock"') { $errors += 'CdpBrowserService: prober does not check BOTH lock names (Windows parent.lock + Unix .parentlock)' }
if ($cdp -match 'private static string ReserveProfileDirLocked') { $errors += 'CdpBrowserService: old ReserveProfileDirLocked still present (it reserved without probing — replaced by the resolver)' }
if ($cdp -notmatch 'attemptDir = ResolveLaunchProfileDirLocked\(profileDir') { $errors += 'CdpBrowserService: LaunchAttemptAsync does not resolve the dir through the prober' }
if ($cdp -match 'File\.Exists\(Path\.Combine\(_profileDir, "parent\.lock"\)\)') { $errors += 'CdpBrowserService: ProcessExited hint still guesses from a bare parent.lock existence check (that was the 0.17 false guess — use the probe outcome)' }
if ($cdp -notmatch '_profileDirWasLiveLocked') { $errors += 'CdpBrowserService: ProcessExited hint does not use the proven live-lock outcome' }
if ($cdp -notmatch '_profileDirStaleCleared') { $errors += 'CdpBrowserService: ProcessExited hint does not use the proven stale-clear outcome' }
if ($cdp -notmatch 'RedirectStandardError = true') { $errors += 'CdpBrowserService: browser stderr is not redirected (early-exit reason is lost)' }
if ($cdp -notmatch 'ErrorDataReceived') { $errors += 'CdpBrowserService: stderr is not drained (ErrorDataReceived missing)' }
if ($cdp -notmatch 'BeginErrorReadLine\(\)') { $errors += 'CdpBrowserService: stderr drain is not started (BeginErrorReadLine missing)' }
if ($cdp -notmatch 'Browser stderr: ') { $errors += 'CdpBrowserService: ProcessExited detail does not include the captured stderr' }

# 11. v0.27 (Item 1): Firefox WebDriver BiDi stages + persistent
#    profile dir (v0.41 Item G) + already-running detection.
if ($cdp -notmatch 'public static bool TryParseBidiUrl\(string\? stderrLine, out string\? webSocketUrl\)') { $errors += 'CdpBrowserService: TryParseBidiUrl is not public static (test must drive the real parser)' }
if ($cdp -notmatch 'WebDriver BiDi listening on ') { $errors += 'CdpBrowserService: BiDi stderr marker ("WebDriver BiDi listening on ") missing' }
if ($cdp -notmatch 'session\.new') { $errors += 'CdpBrowserService: BiDi session.new missing (BiDi attach never starts a session)' }
if ($cdp -notmatch 'browsingContext\.getTree') { $errors += 'CdpBrowserService: BiDi browsingContext.getTree missing' }
if ($cdp -notmatch 'Note\(AttachStage\.BidiListening') { $errors += 'CdpBrowserService: BidiListening is not written to the discovery trace' }
if ($cdp -notmatch 'Note\(AttachStage\.BidiSession') { $errors += 'CdpBrowserService: BidiSession is not written to the discovery trace' }
if ($cdp -notmatch 'public static string CreateFirefoxTempProfileDir\(\)') { $errors += 'CdpBrowserService: CreateFirefoxTempProfileDir is not public static (legacy helper must stay for the cleanup guard)' }
if ($cdp -notmatch 'OAM-Firefox-') { $errors += 'CdpBrowserService: Firefox temp profile prefix OAM-Firefox- missing' }
if ($cdp -match 'attemptDir = CreateFirefoxTempProfileDir\(\)') { $errors += 'CdpBrowserService: Firefox launch still uses the fresh temp profile dir (v0.41 Item G: the temp profile deleted the sign-in on stop — use the persistent dir)' }
if ($cdp -notmatch '(?s)if \(isFirefox\)\s*\{[^}]*ResolveLaunchProfileDirLocked\(profileDir') { $errors += 'CdpBrowserService: Firefox launch does not resolve the persistent dir with the lock probe (v0.41 Item G)' }
if ($cdp -notmatch 'TryDeleteFirefoxTempProfileDir') { $errors += 'CdpBrowserService: Firefox temp profile cleanup missing' }
if ($cdp -notmatch 'CountRunningFirefoxProcesses') { $errors += 'CdpBrowserService: already-running Firefox detection missing (CountRunningFirefoxProcesses)' }
if ($cdp -notmatch 'FirefoxAlreadyRunning: ') { $errors += 'CdpBrowserService: already-running Firefox is not named in the discovery trace' }

# 12. v0.41 (Firefox BiDi-first: CDP removed in Firefox 141).
if ($cdp -notmatch 'BuildFirefoxBidiUrl\(Port\)') { $errors += 'CdpBrowserService: discovery never probes the derived BiDi url (BuildFirefoxBidiUrl(Port) missing)' }
if ($cdp -notmatch 'public static string NormalizeBidiUrl\(string url\)') { $errors += 'CdpBrowserService: NormalizeBidiUrl missing (BiDi urls must be normalized to /session)' }
if ($cdp -notmatch 'webSocketUrl = NormalizeBidiUrl\(webSocketUrl\)') { $errors += 'CdpBrowserService: TryParseBidiUrl does not normalize the stderr BiDi url to /session' }
if ($cdp -notmatch '(?s)if \(portListening\)\s*\{.*?if \(!isFirefox\)\s*\{.*?GetAsync\(\$"http://127\.0\.0\.1:\{Port\}/json/list"\)') { $errors += 'CdpBrowserService: /json/list is not guarded to Chromium only — Firefox must never poll it' }
if ($cdp -notmatch '(?s)if \(isFirefox\)\s*\{.*?AttachFailedException\(AttachStage\.BidiSession') { $errors += 'CdpBrowserService: Firefox deadline failure does not name the BidiSession stage' }
if ($cdp -notmatch 'if \(_bidiHandshakeRejected\)') { $errors += 'CdpBrowserService: definitive BiDi handshake rejection does not fail fast (no _bidiHandshakeRejected check in discovery)' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-cdp-attach-logging NEGATIVE TEST FAILED: script passed on the old (generic-failure) pattern'; exit 1 }
  Write-Host "check-cdp-attach-logging negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-cdp-attach-logging FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}

# 13. Stubs.cs mirrors every event-arg type the service uses.
$stubs = Get-Content -Raw (Join-Path $Root 'tests/CdpAttachStage/Stubs.cs')
$usedTypes = ([regex]::Matches($cdp, 'EventHandler<([A-Za-z]+EventArgs)>') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
foreach ($t in $usedTypes) {
  if ($stubs -notmatch [regex]::Escape("class $t ")) { $errors += "tests/CdpAttachStage/Stubs.cs: no mirror class for $t (v0.51 Item 1/2/3 — the linked CdpBrowserService.cs uses it, the test project cannot link BrowserWindow.xaml.cs, so the compile fails CS0246)" }
}
if ($errors.Count -gt 0) {
  Write-Host 'check-cdp-attach-logging FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}

# 8. Live test: the REAL service against stub /json/list endpoints.
#    Runs the test project; a non-zero exit fails the gate. A SKIP
#    line means this machine blocks loopback TCP from .NET processes
#    (this Linux sandbox) — loud warning, not a failure: the full
#    live run happens on Windows CI / the user's PC.
$testOut = & dotnet run --project (Join-Path $Root 'tests/CdpAttachStage/CdpAttachStage.csproj') -c Release 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) {
  Write-Host 'check-cdp-attach-logging FAILED: attach-stage test failed:'
  Write-Host $testOut
  exit 1
}
if ($testOut -match 'SKIPPED live stub-endpoint stages') {
  Write-Host 'check-cdp-attach-logging OK (static rules pass; attach-stage test passes on the parts that can run here).'
  Write-Host 'WARNING: live stub-endpoint stages SKIPPED in this environment (sandbox blocks loopback TCP from .NET processes) — confirm the full live run on Windows CI / the user''s PC.'
  exit 0
}
Write-Host 'check-cdp-attach-logging OK (attach stages named + logged + dialogged once per session + /json tolerance + first-run stall stage + staged dialog x4 + live stub-endpoint test green; v0.41: Firefox BiDi-first — derived /session url, no /json for Firefox, BidiSession deadline stage, handshake-reject fast fail).'
