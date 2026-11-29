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
  $mw = $mw.Replace('_firefoxCdpFallbackShown', '_firefoxCdpFallbackShownOff')
  $mw = $mw.Replace('Cdp_FirefoxFallbackFmt', 'Cdp_FirefoxFallbackFmtOff')
}

# 1. Stages: every step named.
foreach ($stage in 'Launch', 'ProcessAlive', 'PortListening', 'JsonEndpoint', 'JsonTargets', 'FirstRunStall', 'ProcessExited', 'WebSocket', 'Attached') {
  if ($cdp -notmatch "public const string $stage = `"$stage`";") { $errors += "CdpBrowserService: AttachStage.$stage missing" }
}

# 2. Discovery order: TCP port wait before /json/list, GET gated on it.
if ($cdp -notmatch 'IsPortListeningAsync') { $errors += 'CdpBrowserService: IsPortListeningAsync missing (TCP port wait)' }
if ($cdp -notmatch 'TcpClient') { $errors += 'CdpBrowserService: TCP port wait is not a TcpClient connect' }
if ($cdp -notmatch 'ConnectAsync\(IPAddress\.Loopback, port') { $errors += 'CdpBrowserService: port wait does not connect to the loopback port' }
$portWaitAt = $cdp.IndexOf('await IsPortListeningAsync(Port)')
$jsonAt = $cdp.IndexOf('GetAsync($"http://127.0.0.1:{Port}/json/list")')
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
Write-Host 'check-cdp-attach-logging OK (attach stages named + logged + dialogged once per session + /json tolerance + first-run stall stage + staged dialog x4 + live stub-endpoint test green).'
