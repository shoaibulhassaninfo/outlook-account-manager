'use strict';

// v0.50 (Item 10 — MANUAL DOB): the engine NEVER fills the DOB.
// This file was REWRITTEN for manual mode — the old 43 cases asserted
// the auto-fill (native selects / custom dropdowns fill + Next gate /
// stale-pick re-drive / wrong-value correction). All of that is DELETED
// with the auto-fill: fillDobFields, the DOB Next retry machinery and
// the exact-match-to-data.dob gate are gone. What this file pins now:
//   - fillStep('dob') on an empty DOB page reports needDob (the driver
//     pauses with guidance) and NEVER writes into the fields.
//   - fillStep('dob') on a page where the user already typed the DOB
//     reports dobManualFilled + dobTyped ('yyyy-MM-dd') — and STILL
//     never clicks Next (filled stays false on a DOB page).
//   - dobPageValue() reads what the user typed: input[type=date],
//     MM/DD/YYYY text, native month/day/year selects, custom-dropdown
//     shown text (month NAME or number).
//   - allStepFieldsFilled('dob') is "any valid DOB the user typed",
//     never an exact match to data.dob.
//   - fillStep('country') on a shared country+DOB page still fills
//     the country, reports needDob while the DOB is empty, and never
//     writes the DOB.
//   - the deleted auto-fill symbols are gone from the exports.
// The driver-script guard (FillDriverScript returns early on needDob,
// before the clickNext line) is pinned by test-v050-manual-dob.js.

'use strict';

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
    querySelectorAll: function (sel) { return matchAll(sel, this._children); },
    get children() { return this._children; }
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

var listboxOpen = false, listboxOptions = [];
var listboxEl = null;

global.window = {
  location: { hostname: 'signup.live.com', pathname: '/' },
  getComputedStyle: function () { return { display: 'block', visibility: 'visible' }; },
  HTMLInputElement: { prototype: {} },
  HTMLTextAreaElement: { prototype: {} },
  HTMLSelectElement: { prototype: {} }
};
global.document = {
  querySelectorAll: function (sel) { return matchAll(sel, ALL); },
  querySelector: function (sel) { var r = matchAll(sel, ALL); return r.length ? r[0] : null; },
  body: { innerText: '', textContent: '' }
};

var enginePath = process.argv[2] || '../extension/fill-engine.js';
var E = require(require('path').resolve(__dirname, enginePath));
var failures = 0;
function check(name, cond, extra) {
  if (cond) { console.log('PASS: ' + name); }
  else { failures++; console.log('FAIL: ' + name + (extra !== undefined ? ' — ' + JSON.stringify(extra) : '')); }
}

// v0.50 (Item 11) — 2FA key-read permanent fix test.
// Usage: node scripts/test-v050-2fa-key.js [fill-engine.js]
// Defaults to the repo engine. Exit 1 on any failure. The engine path
// argument lets the gate run the FAIL-BEFORE against the v0.49 tree.
//
// CONTEXT (Shoaib, 2026-12-02 12:31 EST): the 2FA key is not fetched —
// no TOTP code, no Next after code; the RECOVERY code IS fetched +
// exported, the 2FA Key column is empty. ROOT CAUSE (parent-verified
// in code): twoFactorReadKey() is the single point of failure —
// (1) element scan only takes visible elements <=80 chars holding the
// key; (2) the body-text fallback gate /secret key|enter (the )?key|
// manual key|setup key/ does NOT match Microsoft's actual wording
// "Enter the following key into your authenticator app" ("enter the
// following key" fails enter-(the-)?key because of "following");
// (3) when the read fails, detectTwoFactorStep() never returns 'key',
// the step falls to 'verify-code', the driver pauses with generic
// twofactor-help and ticks silently forever — no key saved, no TOTP,
// no Next, empty export column. The key-format regex itself DOES
// match the spaced 4-group key — the read paths around it fail.
//
// FIX (v0.50 item 11): element scan cap 80 -> 400; fallback gate
// fixed to include "enter the following key"; per-group span assembly
// (twoFactorReadKeyGroups); loud keyUnreadable + keyDiag ('no-key-
// phrasing' / 'fallback-gate-no-match' / 'body-fallback-no-match' /
// 'read-error') instead of a silent stall.
// The key below is a FAKE test key (never a real secret).
var KEY_SPACED = 'K7M2 Q9XD 4F8H J3K6';
var KEY_PLAIN = 'K7M2Q9XD4F8HJ3K6';

function reset2faDom(bodyText) {
  ALL.length = 0;
  document.body.innerText = bodyText || '';
  document.body.textContent = bodyText || '';
  global.window.location.hostname = 'account.microsoft.com';
  global.window.location.pathname = '/security';
}

// 1. The key in a LONG element (150 chars — the v0.49 80-char cap
// skipped it): Microsoft's exact wording + the key in one div.
reset2faDom('Enter the following key into your authenticator app. Keep this key safe.');
makeEl('h1', 'Set up your authenticator app');
var longEl = makeEl('div', 'Enter the following key into your authenticator app. Your secret key is ' + KEY_SPACED + '. Keep it safe, never share it with anyone else.');
check('1 key in a long element is read', E.twoFactorReadKey() === KEY_PLAIN, E.twoFactorReadKey());

// 2. The key split across per-group spans inside a LONG container
// (the 400-char scan skips the container; the groups assemble it).
reset2faDom('Enter the following key into your authenticator app. Keep this key safe.');
var parent2 = makeEl('div', '');
var filler2 = 'Enter the following key into your authenticator app. Secret key: groups below. ' + new Array(8).join('Please copy each group carefully into your authenticator app. ');
parent2.textContent = filler2; parent2.innerText = filler2;
var label2 = makeEl('span', 'Secret key');
var g2a = makeEl('span', 'K7M2');
var sep2 = makeEl('span', '-');
var g2b = makeEl('span', 'Q9XD');
var g2c = makeEl('span', '4F8H');
var g2d = makeEl('span', 'J3K6');
parent2._children = [label2, g2a, sep2, g2b, g2c, g2d];
[label2, g2a, sep2, g2b, g2c, g2d].forEach(function (el) { el.parentElement = parent2; });
check('2 key split across per-group spans is assembled', E.twoFactorReadKey() === KEY_PLAIN, E.twoFactorReadKey());

// 3. Body-text fallback with Microsoft's exact wording (the key sits
// in NO element — only the body text holds it).
reset2faDom('Enter the following key into your authenticator app\n' + KEY_SPACED + '\nKeep it safe.');
makeEl('h1', 'Set up your authenticator app');
makeEl('p', 'Enter the following key into your authenticator app');
check('3 body-text fallback reads the key on Microsoft wording', E.twoFactorReadKey() === KEY_PLAIN, E.twoFactorReadKey());

// 4. twoFactorStep() on the key page reports the key (step 'key').
reset2faDom('Enter the following key into your authenticator app. Keep this key safe.');
makeEl('h1', 'Set up your authenticator app');
makeEl('div', 'Enter the following key into your authenticator app. Your secret key is ' + KEY_SPACED + '. Keep it safe.');
var o4 = E.twoFactorStep();
check('4a twoFactorStep detects the key step', o4 && o4.step === 'key', o4);
check('4b twoFactorStep returns the key', o4 && o4.key === KEY_PLAIN, o4);

// 5. Key page with NO readable key: loud keyUnreadable + diag, not a
// silent stall (the 12:31 live failure).
reset2faDom('Enter the following key into your authenticator app. Keep this key safe.');
makeEl('h1', 'Set up your authenticator app');
makeEl('p', 'Enter the following key into your authenticator app');
var o5 = E.twoFactorStep();
check('5a unreadable key reports keyUnreadable', o5 && o5.keyUnreadable === true, o5);
check('5b unreadable key reports a non-empty diag', o5 && typeof o5.keyDiag === 'string' && o5.keyDiag.length > 0, o5 && o5.keyDiag);
// v0.52 (Item 4): the diag now appends the frame summary
// (msFrameInfo) so a stuck read says WHERE it looked — the old
// exact match is replaced by a prefix match + a frames check.
check('5c diag names the body-fallback failure', o5 && o5.keyDiag.indexOf('body-fallback-no-match') === 0 && o5.keyDiag.indexOf('frames=') !== -1, o5 && o5.keyDiag);

// 6. A LOWERCASE key is uppercased (the live key is lowercase).
reset2faDom('Enter the following key into your authenticator app. Keep this key safe.');
makeEl('h1', 'Set up your authenticator app');
makeEl('div', 'Enter the following key into your authenticator app. Your secret key is k7m2 q9xd 4f8h j3k6. Keep it safe.');
check('6 lowercase key is read uppercased', E.twoFactorReadKey() === KEY_PLAIN, E.twoFactorReadKey());

// 7. Guard: a page with no key phrasing at all reads nothing and
// reports 'no-key-phrasing' (no false positive, diag names it).
reset2faDom('Welcome to your account. Your profile is up to date.');
makeEl('h1', 'Welcome to your account');
makeEl('div', 'ABCD EFGH IJKL MNOP');
var k7 = E.twoFactorReadKey();
check('7a no key phrasing reads no key', k7 === '', k7);
check('7b diag names the missing phrasing', (typeof E.keyDiagText === 'function' ? E.keyDiagText() : '<missing>') === 'no-key-phrasing', (typeof E.keyDiagText === 'function' ? E.keyDiagText() : '<missing>'));
var o7 = E.twoFactorStep();
check('7c no key phrasing does NOT report keyUnreadable', o7 && o7.keyUnreadable !== true, o7);

// 8. The USERNAME under the "Enter the following key" instruction is
// NEVER read as the key (v0.42 regression via the v0.50 widened gate:
// the 60-char label window sees the word "key" in the instruction and
// validates the account name). A real secret is never the local part
// of an email address and never follows 'Microsoft:'.
reset2faDom('Set up authenticator\nEnter the following key into your authenticator app.\nAccount name: Microsoft:JANEDOEACCOUNT456@outlook.com');
var k8 = E.twoFactorReadKey();
check('8 username under the key instruction is never read as a key', k8 === '', k8);
// Same page, but now the real key is also present — the key (not the
// username) is returned.
reset2faDom('Set up authenticator\nEnter the following key into your authenticator app.\nAccount name: Microsoft:JANEDOEACCOUNT456@outlook.com\nSecret key: ' + KEY_SPACED + '.');
var k8b = E.twoFactorReadKey();
check('8b real key wins over the username on the same page', k8b === KEY_PLAIN, k8b);

if (failures > 0) { console.log('test-v050-2fa-key FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-v050-2fa-key OK (v0.50 item 11: long-element key, per-group span assembly, body fallback on Microsoft wording, key step, loud keyUnreadable + diag, lowercase uppercased, no-key-phrasing guard, username never read as a key).');
