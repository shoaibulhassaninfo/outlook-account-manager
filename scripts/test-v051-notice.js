'use strict';

// v0.51 (Item 1) — notice driver repros. Run:
//   node scripts/test-v051-notice.js [fill-engine.js] [CdpBrowserService.cs]
// Defaults to the repo files. Exit 1 on any failure. The C# path
// argument lets the gate run the FAIL-BEFORE against the v0.50 tree.
//
// CONTEXT (Shoaib, 2026-12-03 00:14-00:21 EST, bulk eviewilson66 +
// eviewilson75 on Edge): both accounts reached the "A quick note
// about your Microsoft account" notice and the engine NEVER clicked
// OK — he clicked it by hand (~00:17:40), the flow only then saved
// (00:17:42/44). No noticeDiag line in the log at all. The v0.50
// item-9 fix (postCreationOverlay + aria-label/title OK + all_frames)
// was in the ENGINE, but the DRIVERS never ran it live:
//   (a) WATCH MODE: FillDriverScript returned early when paused
//       (d.watch) without ever calling fillStep for notice/passkey/
//       staysignedin — while paused, the notice branch was dead.
//   (b) CHALLENGE SHADOW: challengePresent() ran BEFORE detectStep,
//       so a challenge marker on the notice page hid the notice.
//   (c) DONE RACE: the first 'done' tick finished the loop before a
//       late-rendering notice appeared (C#-side, pinned by the gate).
//   (d) 2FA DRIVER: TwoFactorDriverScript only ran twoFactorStep(),
//       which returns 'unknown' on a notice page — the wizard stalled
//       silently (the 3-minute gap 00:17:44-00:21:02).
// FIX (v0.51 item 1): the driver scripts handle the post-creation
// step FIRST (before the challenge check and before the watch
// return) and report noticeClicked; the 2FA driver script clicks
// the notice via detectStep + fillStep and reports action
// 'postcreation'; the C# drivers require TWO consecutive 'done'
// ticks and log every notice click (gate pins the C# side).
// Cases (each runs the REAL driver script text extracted from the
// C# file, in the stub DOM, with the REAL fill-engine.js):
//   A. notice page, watch=true (paused driver) -> OK clicked +
//      noticeClicked=true (the v0.50 live failure).
//   B. notice page + a tel input (challenge marker) -> the notice
//      wins over the challenge: OK clicked, no challenge reported.
//   C. 2FA driver script on a notice page -> step 'notice',
//      action 'postcreation' (not 'unknown').
//   D. plain inbox still reports done (guard: the notice-first
//      block does not break the normal finish).
//   E. passkey page, watch=true -> Cancel clicked + noticeClicked.
//   F. stay-signed-in page, watch=true -> YES clicked + noticeClicked.
//   G. notice with NO ok button -> noticeNoButton + diag (no click).

var ALL = [];

function makeEl(tag, text, attrs) {
  attrs = attrs || {};
  var el = {
    tagName: String(tag).toUpperCase(),
    type: attrs.type || '',
    name: attrs.name || '',
    id: attrs.id || '',
    placeholder: attrs.placeholder || '',
    value: attrs.value || '',
    disabled: false,
    clicked: false,
    focused: false,
    textContent: text || '',
    innerText: text || '',
    className: attrs['class'] || '',
    options: attrs.options || null,
    selectedIndex: attrs.selectedIndex || 0,
    _attrs: attrs,
    _children: [],
    getAttribute: function (n) { return this._attrs[n] !== undefined ? String(this._attrs[n]) : ''; },
    getBoundingClientRect: function () { return this._hidden ? { width: 0, height: 0 } : { width: 120, height: 24 }; },
    focus: function () { this.focused = true; },
    click: function () { this.clicked = true; if (this._onClick) this._onClick(); },
    dispatchEvent: function () { return true; },
    closest: function () { return null; },
    parentElement: null,
    querySelectorAll: function (sel) { return matchAll(sel, this._children); }
  };
  ALL.push(el);
  return el;
}

function attrOf(el, name) {
  if (name === 'class') return el.className || '';
  var v = el.getAttribute(name);
  if (v !== '') return v;
  if (name === 'name') return el.name || '';
  if (name === 'id') return el.id || '';
  if (name === 'type') return el.type || '';
  if (name === 'placeholder') return el.placeholder || '';
  return '';
}

function matchOne(el, part) {
  part = part.trim();
  if (!part) return false;
  if (part[0] === '#') {
    var idm = part.match(/^#([A-Za-z0-9_-]+)/);
    if (!idm || el.id !== idm[1]) return false;
    part = part.slice(idm[0].length);
    if (!part) return true;
  } else if (part[0] === '.') {
    var cm = part.match(/^\.([A-Za-z0-9_-]+)/);
    if (!cm || (' ' + (el.className || '') + ' ').indexOf(' ' + cm[1] + ' ') === -1) return false;
    part = part.slice(cm[0].length);
    if (!part) return true;
  }
  var m = part.match(/^([a-zA-Z][a-zA-Z0-9]*)/);
  if (m) { if (el.tagName !== m[1].toUpperCase()) return false; part = part.slice(m[0].length); }
  var re = /\[([^\]]+)\]/g, am;
  while ((am = re.exec(part)) !== null) {
    var inner = am[1].trim();
    var mm = inner.match(/^([a-zA-Z-]+)\s*(\*?=|~=)?\s*"?([^"]*)"?\s*(i)?$/);
    if (!mm) return false;
    var attr = mm[1], op = mm[2] || '', want = mm[3] || '', ci = !!mm[4];
    var has = el.getAttribute(attr) !== '' || attr === 'name' || attr === 'id' || attr === 'type' || attr === 'placeholder' || attr === 'class' || attr === 'role';
    var actual = attrOf(el, attr);
    if (!op) { if (!has && actual === '') return false; continue; }
    var a = ci ? actual.toLowerCase() : actual, w = ci ? want.toLowerCase() : want;
    if (op === '=') { if (a !== w) return false; }
    else if (op === '*=') { if (a.indexOf(w) === -1) return false; }
  }
  return true;
}

function matchAll(sel, pool) {
  var out = [];
  var parts = String(sel).split(',');
  for (var i = 0; i < parts.length; i++) {
    for (var j = 0; j < pool.length; j++) {
      var el = pool[j];
      if (el._hidden) continue;
      if (matchOne(el, parts[i]) && out.indexOf(el) === -1) out.push(el);
    }
  }
  return out;
}

global.window = {
  location: { host: 'account.microsoft.com', hostname: 'account.microsoft.com', pathname: '/' },
  getComputedStyle: function () { return { display: 'block', visibility: 'visible' }; },
  HTMLInputElement: { prototype: {} },
  HTMLTextAreaElement: { prototype: {} },
  HTMLSelectElement: { prototype: {} }
};
global.location = global.window.location;
global.document = {
  querySelectorAll: function (sel) { return matchAll(sel, ALL); },
  querySelector: function (sel) { var r = matchAll(sel, ALL); return r.length ? r[0] : null; },
  body: { innerText: '', textContent: '' }
};

var fs = require('fs');
var path = require('path');
var enginePath = process.argv[2] || '../extension/fill-engine.js';
var csharpPath = process.argv[3] || path.join(__dirname, '..', 'src', 'OutlookAccountManager', 'Services', 'CdpBrowserService.cs');
var E = require(path.resolve(__dirname, enginePath));
global.window.OAMFillEngine = E;

var failures = 0;
function check(name, cond, extra) {
  if (cond) { console.log('PASS: ' + name); }
  else { failures++; console.log('FAIL: ' + name + (extra !== undefined ? ' — ' + JSON.stringify(extra) : '')); }
}

// Extract a C# verbatim-string driver script (doubled quotes "" -> ").
// The JS uses single quotes for strings, so the first '";' is the const
// terminator.
function extractDriver(constName) {
  var src = fs.readFileSync(csharpPath, 'utf8');
  var marker = 'private const string ' + constName + ' = @"';
  var start = src.indexOf(marker);
  if (start < 0) throw new Error(constName + ' not found in ' + csharpPath);
  var bodyStart = start + marker.length;
  var end = src.indexOf('";', bodyStart);
  if (end < 0) throw new Error(constName + ' terminator not found');
  return src.slice(bodyStart, end).replace(/""/g, '"');
}

var fillScript, twoFactorScript;
try {
  fillScript = extractDriver('FillDriverScript');
  twoFactorScript = extractDriver('TwoFactorDriverScript');
} catch (e) {
  console.log('FAIL: driver extraction — ' + e.message);
  process.exit(1);
}
check('0a FillDriverScript extracted and parses', (function () { try { new Function(fillScript); return fillScript.indexOf('noticeClicked') !== -1; } catch (e) { return false; } })(), 'noticeClicked marker / parse');
check('0b TwoFactorDriverScript extracted and parses', (function () { try { new Function(twoFactorScript); return twoFactorScript.indexOf('postcreation') !== -1; } catch (e) { return false; } })(), 'postcreation marker / parse');

function fillData(watch) {
  return { username: 'eviewilson66', email: 'eviewilson66@outlook.com', password: 'x', firstName: 'Evie', lastName: 'Wilson', dob: '1990-01-01', country: 'United States', recoveryEmail: 'recoverymails.infos@gmail.com', skipRecovery: false, forceEmail: '', retryFill: false, watch: !!watch };
}

function runFill(host, pathname, watch) {
  global.window.location.host = host;
  global.window.location.hostname = host;
  global.window.location.pathname = pathname;
  var js = fillScript.replace('__FILL_JSON__', JSON.stringify(fillData(watch)));
  // The script is an IIFE expression — 'return' it, or new Function
  // drops the value (the body has no return of its own).
  var out = new Function('return ' + js)();
  return JSON.parse(out);
}

function runTwoFactor(host, pathname) {
  global.window.location.host = host;
  global.window.location.hostname = host;
  global.window.location.pathname = pathname;
  var out = new Function('return ' + twoFactorScript)();
  return JSON.parse(out);
}

function resetDom() {
  ALL.length = 0;
  document.body.innerText = '';
  document.body.textContent = '';
}

function noticeDom() {
  resetDom();
  makeEl('h1', 'Create your account');
  makeEl('h2', 'A quick note about your Microsoft account');
  return makeEl('button', 'OK');
}

// A. Notice page, watch=true (paused driver) — the v0.50 live failure.
var okA = noticeDom();
var rA = runFill('account.microsoft.com', '/', true);
check('A1 notice in watch mode: OK clicked', okA.clicked === true, { clicked: okA.clicked });
check('A2 notice in watch mode: noticeClicked reported', rA && rA.noticeClicked === true, rA);
check('A3 notice in watch mode: step is notice', rA && rA.step === 'notice', rA && rA.step);

// B. Notice page + a tel input (challenge marker) — the notice wins.
var okB = noticeDom();
makeEl('input', '', { type: 'tel' });
var rB = runFill('account.microsoft.com', '/', true);
check('B1 notice + challenge marker: OK clicked', okB.clicked === true, { clicked: okB.clicked });
check('B2 notice + challenge marker: no challenge reported', rB && !rB.challenge, rB && rB.challenge);
check('B3 notice + challenge marker: noticeClicked reported', rB && rB.noticeClicked === true, rB);

// C. 2FA driver script on a notice page.
var okC = noticeDom();
var rC = runTwoFactor('account.microsoft.com', '/');
check('C1 2FA driver on notice page: step is notice', rC && rC.step === 'notice', rC && rC.step);
check('C2 2FA driver on notice page: action is postcreation', rC && rC.action === 'postcreation', rC && rC.action);
check('C3 2FA driver on notice page: OK clicked', okC.clicked === true, { clicked: okC.clicked });

// D. Plain inbox still reports done (guard).
resetDom();
var rD = runFill('outlook.live.com', '/mail/0/inbox', false);
check('D plain inbox still reports done', rD && rD.done === true, rD);

// E. Passkey page, watch=true -> Cancel clicked.
resetDom();
makeEl('h1', 'Create your account');
makeEl('h2', 'Sign in with your passkey');
var cancelE = makeEl('button', 'Cancel');
var rE = runFill('account.microsoft.com', '/', true);
check('E1 passkey in watch mode: Cancel clicked', cancelE.clicked === true, { clicked: cancelE.clicked });
check('E2 passkey in watch mode: noticeClicked reported', rE && rE.noticeClicked === true, rE);

// F. Stay-signed-in page, watch=true -> YES clicked.
resetDom();
makeEl('h1', 'Stay signed in?');
var yesF = makeEl('button', 'Yes');
var rF = runFill('account.microsoft.com', '/', true);
check('F1 stay-signed-in in watch mode: YES clicked', yesF.clicked === true, { clicked: yesF.clicked });
check('F2 stay-signed-in in watch mode: noticeClicked reported', rF && rF.noticeClicked === true, rF);

// G. Notice with NO ok button -> noticeNoButton + diag (no click).
resetDom();
makeEl('h1', 'Create your account');
makeEl('h2', 'A quick note about your Microsoft account');
makeEl('button', 'Cancel');
var rG = runFill('account.microsoft.com', '/', false);
check('G1 no OK button: noticeNoButton reported', rG && rG.noticeNoButton === true, rG);
check('G2 no OK button: diag names the heading', rG && (rG.noticeDiag || '').indexOf('A quick note') !== -1, rG && rG.noticeDiag);

if (failures > 0) { console.log('test-v051-notice FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-v051-notice OK (v0.51 item 1: notice/passkey/staysignedin clicked in watch mode + over a challenge marker, 2FA driver postcreation, plain inbox still done, loud noticeNoButton).');
