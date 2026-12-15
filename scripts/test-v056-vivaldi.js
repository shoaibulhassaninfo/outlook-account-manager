// test-v056-vivaldi.js — v0.56 regression tests (live v0.55 error
// 2026-12-15 03:03 EST, Vivaldi: "Browser launch failed — CDP
// Page.enable timed out after 30 s (no reply from the browser)").
//
// Root cause: Vivaldi's HTML UI is a type=page target listed
// first in /json/list; the old picker attached to it and
// Page.enable never replies there.
//
//   T1  IsInternalPageUrl: vivaldi:/chrome:/chrome-extension:/
//       devtools:/edge:/about: internal; about:blank usable
//   T2  PickPageTargetCandidates skips internal pages, keeps
//       order; TryPickPageTarget delegates; only-internal detail
//       names "all internal browser pages"
//   T3  discovery creates a real tab (PUT /json/new) when only
//       internal targets answer, capped attempts + trace note
//   T4  handshake walks candidates (max 3): Page.enable 5 s,
//       silent target falls through, degraded attach without
//       Page.enable, socket teardown between candidates
//   T5  per-command timeout: handshake short, fill loop keeps
//       the 30 s default
//   T6  failure wording preserved (Stage: WebSocket — CDP
//       handshake failed after the WebSocket connected /
//       WebSocket connect to ... failed)
//   T7  CONTROL (passes on v0.55 too): BiDi path + Page.navigate
//       / Runtime.evaluate fill path untouched
//   T8  VERSION 0.56; extension manifests 0.56.0;
//       firefox-update.json -> releases/download/0.56/...xpi
//   T9  CdpAttachStage K (pure) + L (mock CDP endpoint) cases
//       present, incl. MockCdpServer swallowing Page.enable
//   T10 check-v056.ps1 exists and is wired into build.ps1
//
// Behavioural proof lives in tests/CdpAttachStage (K1-K7 pure,
// run anywhere; L1-L4 mock endpoint, Windows CI — this Linux
// sandbox blocks .NET loopback, same SKIP as sections B/C/J).
// K1/K3/K7 were also run against the genuine v0.55 service:
// the old picker returned the UI/newtab target (FAIL).
//
// Every case must FAIL on the v0.55 tree and PASS on v0.56
// (T7 is the deliberate exception: a control, passes on both).
// Secrets in this file: none.
//
// Usage: node scripts/test-v056-vivaldi.js [--tree <dir>]
// Exit 1 on any failure.
'use strict';
const fs = require('fs');
const path = require('path');

let root = path.resolve(__dirname, '..');
for (let i = 2; i < process.argv.length; i++) {
  if (process.argv[i] === '--tree') root = path.resolve(process.argv[++i]);
}
function read(rel) {
  const p = path.join(root, rel);
  return fs.existsSync(p) ? fs.readFileSync(p, 'utf8') : '';
}
let pass = 0, fail = 0;
function check(name, cond, extra) {
  if (cond) { pass++; console.log('PASS: ' + name); }
  else { fail++; console.log('FAIL: ' + name + (extra ? ' — ' + extra : '')); }
}
function count(hay, needle) { return hay.split(needle).length - 1; }

const cdp = read('src/OutlookAccountManager/Services/CdpBrowserService.cs');
const prog = read('tests/CdpAttachStage/Program.cs');
const build = read('scripts/build.ps1');

// T1 — internal URL classification.
check('T1 IsInternalPageUrl covers vivaldi/chrome-extension/devtools/edge/about, about:blank exempt',
  cdp.includes('public static bool IsInternalPageUrl(string? url)')
  && cdp.includes('"vivaldi:"') && cdp.includes('"chrome-extension:"')
  && cdp.includes('"devtools:"') && cdp.includes('"edge:"') && cdp.includes('"about:"')
  && cdp.includes('u.Equals("about:blank", StringComparison.OrdinalIgnoreCase)) return false'));

// T2 — candidate picking skips internal, only-internal detail.
check('T2 PickPageTargetCandidates skips internal pages; TryPickPageTarget delegates; only-internal detail named',
  cdp.includes('public static List<string> PickPageTargetCandidates(string jsonBody, out string detail)')
  && cdp.includes('if (IsInternalPageUrl(url)) { internalCount++; continue; }')
  && cdp.includes('all internal browser pages (e.g. vivaldi://) — no real web page target yet')
  && cdp.includes('var candidates = PickPageTargetCandidates(jsonBody, out detail);'));

// T3 — discovery create-target fallback.
check('T3 discovery PUT /json/new when only internal targets, capped + traced',
  cdp.includes('targetsDetail.Contains("all internal browser pages")')
  && cdp.includes('PutAsync(') && cdp.includes('/json/new?about:blank')
  && cdp.includes('createTargetAttempts < 3')
  && cdp.includes('asked the browser to create a real tab via /json/new'));

// T4 — handshake candidate loop + degraded attach.
check('T4 handshake walks max 3 candidates, Page.enable 5 s, degraded without Page.enable, teardown between',
  cdp.includes('FetchFreshPageCandidatesAsync()')
  && cdp.includes('candidates.Take(3)')
  && cdp.includes('TryHandshakeCandidateAsync(candidate, url, requirePageEnable: true)')
  && cdp.includes('SendCommandAsync("Page.enable", null, timeoutSeconds: 5)')
  && cdp.includes('TryHandshakeCandidateAsync(firstConnectedCandidate, url, requirePageEnable: false)')
  && cdp.includes('attached over CDP without Page.enable')
  && cdp.includes('TeardownCandidateSocketAsync()')
  && count(cdp, 'TeardownCandidateSocketAsync') >= 3);

// T5 — per-command timeout, fill default unchanged.
check('T5 SendMessageAsync timeout param default 30 s; SendCommandAsync timeout overload',
  cdp.includes('bool bidi, int timeoutSeconds = 30')
  && cdp.includes('TimeSpan.FromSeconds(timeoutSeconds)')
  && cdp.includes('SendCommandAsync(string method, JsonElement? parameters, int timeoutSeconds)')
  && !cdp.includes('timed out after 30 s (no reply from the browser)'));

// T6 — failure wording preserved.
check('T6 stage wording preserved (handshake-failed + connect-failed)',
  cdp.includes('"CDP handshake failed after the WebSocket connected: "')
  && cdp.includes('"WebSocket connect to " + wsUrl + " failed: "')
  && cdp.includes('"Stage: " + AttachStage.WebSocket'));

// T7 — CONTROL: BiDi + fill path untouched.
check('T7 CONTROL BiDi branch + Page.navigate/Runtime.evaluate fill path intact',
  cdp.includes('await ConnectBidiAsync(wsUrl, url);')
  && cdp.includes('browsingContext.navigate')
  && cdp.includes('SendCommandAsync("Page.navigate", doc.RootElement)')
  && cdp.includes('SendCommandAsync("Runtime.evaluate", cdpDoc.RootElement)'));

// T8 — version everywhere.
const version = read('VERSION').trim();
const man = read('extension/manifest.json');
const manFx = read('extension/manifest.firefox.json');
const fxUpd = read('extension/firefox-update.json');
check('T8 VERSION 0.56, manifests 0.56.0, firefox-update -> 0.56 xpi',
  version === '0.56'
  && man.includes('"version": "0.56.0"')
  && manFx.includes('"version": "0.56.0"')
  && fxUpd.includes('releases/download/0.56/OutlookAccountManager-Firefox-0.56.xpi')
  && fxUpd.includes('"version":"0.56.0"'));

// T9 — C# attach test K/L sections.
check('T9 CdpAttachStage K pure + L mock-endpoint cases present',
  prog.includes('K1 vivaldi:// UI target first')
  && prog.includes('K3 only internal page targets')
  && prog.includes('L2 silent Page.enable on target 1')
  && prog.includes('L3 only internal targets -> /json/new creates a tab')
  && prog.includes('L4 lone silent target -> degraded attach')
  && prog.includes('class MockCdpServer')
  && prog.includes('if (method == "Page.enable" && !pageEnableReplies) continue;'));

// T10 — gate exists + wired.
check('T10 check-v056.ps1 exists and build.ps1 runs it',
  read('scripts/check-v056.ps1').length > 0
  && build.includes("'check-v056.ps1'"));

console.log(fail === 0 ? 'ALL PASS (' + pass + ')' : fail + ' FAILURE(S), ' + pass + ' pass');
process.exit(fail === 0 ? 0 : 1);
