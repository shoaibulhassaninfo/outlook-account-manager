# v0.56 audit: the live v0.55 error (2026-12-15 03:03 EST, his
# screenshot, Vivaldi browser): "Browser launch failed — Could
# not attach to the browser (CDP): Stage: WebSocket — CDP
# handshake failed after the WebSocket connected: CDP Page.enable
# timed out after 30 s (no reply from the browser)."
#
# Root cause (verified in code, not assumed): Vivaldi's whole UI
# is an HTML page listed in /json/list as a type=page target,
# often FIRST. TryPickPageTarget took the first page target with
# a webSocketDebuggerUrl — no internal-URL filtering — so the
# driver attached to the Vivaldi UI page, where Page.enable is
# never answered. SendCommandAsync's fixed 30 s timeout made it
# a 30 s dead wait, then a hard failure with no retry, no
# fallback target, and no tab creation. Page.enable only turns
# on Page events, which DispatchMessage ignores — the fill
# engine needs Page.navigate + Runtime.evaluate only.
#
# Fix (ONE fix, three parts):
#   1. Internal browser pages (vivaldi:/chrome:/chrome-extension:/
#      devtools:/edge:/brave:/opera:/about:/view-source:) are
#      never attach candidates (IsInternalPageUrl +
#      PickPageTargetCandidates); about:blank stays usable;
#      only-internal lists report "all internal browser pages".
#      Edge/Chrome newtab pages are skipped the same way.
#   2. The handshake walks up to 3 page-target candidates
#      (discovery pick + fresh /json/list re-read); Page.enable
#      gets 5 s, a silent target falls through to the next; the
#      WebSocket connect is capped at 10 s (was infinite); if
#      every Page.enable stays silent but a socket connected,
#      one degraded attach proceeds WITHOUT Page.enable (safe:
#      Page events are unused), named in the attach detail.
#      Socket + receive loop are fully torn down between
#      candidates. Failure wording is unchanged (Stage:
#      WebSocket — CDP handshake failed after the WebSocket
#      connected / WebSocket connect to ... failed).
#   3. Discovery: /json/list answering with ONLY internal targets
#      (browser up, no real tab — Vivaldi start page/welcome)
#      asks the browser to create a tab (PUT /json/new?about:blank,
#      2 s grace, max 3 attempts, traced) instead of polling a
#      list that can never yield a target until the deadline.
# Firefox/BiDi path untouched; Edge/Chrome normal attach
# unchanged (first candidate wins, "attached over CDP").
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Internal-page classification + candidate picking +
#     only-internal detail; TryPickPageTarget delegates.
#  2. Discovery create-tab fallback (PUT /json/new, capped,
#     traced) on the internal-only detail.
#  3. Handshake candidate loop (max 3), Page.enable 5 s,
#     degraded attach, teardown between candidates, 10 s
#     connect cap, failure wording preserved.
#  4. Per-command timeout exists; fill-loop default stays 30 s;
#     the old fixed "timed out after 30 s" text is gone.
#  5. CdpAttachStage K (pure) + L (mock CDP endpoint) cases
#     present, incl. the mock swallowing Page.enable.
#  6. Node test test-v056-vivaldi.js passes — every new case
#     FAILS on the genuine v0.55 tree (T7 control passes both).
# Negative test: run with -Negative to verify the script FAILS on
# the pre-v0.56 pattern (v0.56 markers neutered in memory).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

$cdp = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Services/CdpBrowserService.cs')
$progPath = Join-Path $Root 'tests/CdpAttachStage/Program.cs'
$prog = if (Test-Path $progPath) { Get-Content -Raw $progPath } else { '' }

if ($Negative) {
  $cdp = $cdp.Replace('IsInternalPageUrl', 'IsInternalPageUrlX')
  $cdp = $cdp.Replace('PickPageTargetCandidates', 'PickPageTargetCandidatesX')
  $cdp = $cdp.Replace('/json/new?about:blank', '/json/newX?about:blank')
  $cdp = $cdp.Replace('TryHandshakeCandidateAsync', 'TryHandshakeCandidateAsyncX')
  $cdp = $cdp.Replace('timeoutSeconds: 5', 'timeoutSeconds: 30')
  $cdp = $cdp.Replace('without Page.enable', 'without PageX.enable')
  $prog = ''
}

# 1. Internal-page classification + candidate picking.
if (-not $cdp.Contains('public static bool IsInternalPageUrl(string? url)')) { $errors += 'CdpBrowserService: no IsInternalPageUrl classifier (v0.56 — Vivaldi UI target gets attached)' }
foreach ($scheme in @('"vivaldi:"', '"chrome:"', '"chrome-extension:"', '"devtools:"', '"edge:"', '"about:"')) {
  if (-not $cdp.Contains($scheme)) { $errors += "CdpBrowserService: internal scheme $scheme not classified (v0.56)" }
}
if (-not $cdp.Contains('u.Equals("about:blank", StringComparison.OrdinalIgnoreCase)) return false')) { $errors += 'CdpBrowserService: about:blank not exempted — the fresh-profile first tab would be unusable (v0.56)' }
if (-not $cdp.Contains('public static List<string> PickPageTargetCandidates(string jsonBody, out string detail)')) { $errors += 'CdpBrowserService: no PickPageTargetCandidates (v0.56 — handshake has no fallback targets)' }
if (-not $cdp.Contains('if (IsInternalPageUrl(url)) { internalCount++; continue; }')) { $errors += 'CdpBrowserService: candidate picking does not skip internal pages (v0.56 — the live bug)' }
if (-not $cdp.Contains('all internal browser pages (e.g. vivaldi://) — no real web page target yet')) { $errors += 'CdpBrowserService: only-internal detail missing (v0.56 — discovery cannot name or heal the state)' }
if (-not $cdp.Contains('var candidates = PickPageTargetCandidates(jsonBody, out detail);')) { $errors += 'CdpBrowserService: TryPickPageTarget does not delegate to the candidate picker (v0.56)' }

# 2. Discovery create-tab fallback.
if (-not $cdp.Contains('targetsDetail.Contains("all internal browser pages")')) { $errors += 'CdpBrowserService: discovery does not react to the internal-only state (v0.56)' }
if (-not $cdp.Contains('/json/new?about:blank')) { $errors += 'CdpBrowserService: no PUT /json/new create-tab fallback (v0.56 — Vivaldi start page stalls discovery to the deadline)' }
if (-not $cdp.Contains('createTargetAttempts < 3')) { $errors += 'CdpBrowserService: create-tab attempts not capped (v0.56 — tab spam risk)' }
if (-not $cdp.Contains('asked the browser to create a real tab via /json/new')) { $errors += 'CdpBrowserService: create-tab attempt not traced (v0.56 — next live report would guess again)' }

# 3. Handshake candidate loop + degraded attach + wording.
if (-not $cdp.Contains('FetchFreshPageCandidatesAsync()')) { $errors += 'CdpBrowserService: handshake does not re-read /json/list for fallback candidates (v0.56)' }
if (-not $cdp.Contains('candidates.Take(3)')) { $errors += 'CdpBrowserService: handshake candidates not capped at 3 (v0.56)' }
if (-not $cdp.Contains('SendCommandAsync("Page.enable", null, timeoutSeconds: 5)')) { $errors += 'CdpBrowserService: Page.enable not on the 5 s handshake timeout (v0.56 — 30 s dead wait returns)' }
if (-not $cdp.Contains('TryHandshakeCandidateAsync(firstConnectedCandidate, url, requirePageEnable: false)')) { $errors += 'CdpBrowserService: no degraded attach attempt without Page.enable (v0.56)' }
if (-not $cdp.Contains('attached over CDP without Page.enable')) { $errors += 'CdpBrowserService: degraded attach not named in the detail (v0.56)' }
$teardowns = ([regex]::Matches($cdp, 'TeardownCandidateSocketAsync')).Count
if ($teardowns -lt 3) { $errors += "CdpBrowserService: $teardowns TeardownCandidateSocketAsync mentions, expected >= 3 (definition + connect-fail + handshake-fail) (v0.56 — stale receive loop faults the next candidate)" }
if (-not $cdp.Contains('CancellationTokenSource(TimeSpan.FromSeconds(10))')) { $errors += 'CdpBrowserService: WebSocket connect not capped at 10 s (v0.56 — infinite connect wait)' }
if (-not $cdp.Contains('"CDP handshake failed after the WebSocket connected: "')) { $errors += 'CdpBrowserService: handshake failure wording changed (v0.56 — dialog stage text must stay)' }
if (-not $cdp.Contains('"WebSocket connect to " + wsUrl + " failed: "')) { $errors += 'CdpBrowserService: connect failure wording changed (v0.56)' }

# 4. Per-command timeout; fill default unchanged.
if (-not $cdp.Contains('bool bidi, int timeoutSeconds = 30')) { $errors += 'CdpBrowserService: SendMessageAsync has no timeout parameter with 30 s default (v0.56)' }
if ($cdp.Contains('timed out after 30 s (no reply from the browser)')) { $errors += 'CdpBrowserService: fixed 30 s timeout text still present (v0.56 — handshake timeout not wired)' }

# 5. C# attach-test K/L cases.
foreach ($marker in @('K1 vivaldi:// UI target first', 'K3 only internal page targets', 'L2 silent Page.enable on target 1', 'L3 only internal targets -> /json/new creates a tab', 'L4 lone silent target -> degraded attach', 'class MockCdpServer')) {
  if (-not $prog.Contains($marker)) { $errors += "CdpAttachStage Program.cs: missing case/marker '$marker' (v0.56)" }
}

# 6. Node test.
$node = Get-Command node -ErrorAction SilentlyContinue
if ($node -and -not $Negative) {
  & node (Join-Path $Root 'scripts/test-v056-vivaldi.js') | Out-Null
  if ($LASTEXITCODE -ne 0) { $errors += 'test-v056-vivaldi.js failed (v0.56 — run it directly for the case list)' }
} elseif (-not $Negative) {
  Write-Host 'check-v056: node not found — SKIPPING the node-test rule (CI has node; a local skip is loud, not silent).'
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-v056 NEGATIVE TEST FAILED: script passed on the pre-v0.56 pattern'; exit 1 }
  Write-Host "check-v056 negative test OK (script correctly fails on the pre-v0.56 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-v056 FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-v056 OK (internal UI targets never attached, handshake candidate fallback + 5 s Page.enable + degraded attach, /json/new create-tab, wording preserved, K/L attach cases, node test).'
