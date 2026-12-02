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

// v0.50 (Item 9) — Notice OK hardening test.
// Usage: node scripts/test-v050-notice.js [fill-engine.js] [manifest.json] [manifest.firefox.json]
// Defaults to the repo files. Exit 1 on any failure. The engine path
// argument lets the gate run the FAIL-BEFORE against the v0.49 tree.
//
// CONTEXT (Shoaib, 2026-12-02 12:22 EST, screenshot image-349b9923.png):
// after recovery mail + OTP, the "A quick note about your Microsoft
// account" notice appears with an OK button and the engine does NOT
// click it — even though auto-OK exists since v0.25. Likely breaks:
// the notice modal's heading is NOT the page's first h1/h2 (the old
// generic detection read first-heading-only), the OK button carries
// its label in aria-label/title (not visible text), or the notice
// sits inside an iframe.
//
// FIX (v0.50 item 9): detectStep calls postCreationOverlay() (ALL
// headings + body phrase) on ALL hosts; findButtonByText also matches
// aria-label/title; fillStep('notice') with no OK button reports
// noticeNoButton + noticeDiag (visible headings + buttons + MS-host
// iframe hint) instead of ticking silently; content_scripts get
// "all_frames": true so the extension path sees framed notices.
// Cases:
//   1. notice detected when the FIRST heading is not the notice
//   2. fillStep('notice') clicks the OK button
//   3. OK button with aria-label only is found and clicked
//   4. no OK button -> noticeNoButton + non-empty diag naming headings
//   5. MS-host iframe hint appears in the diag
//   6. manifests carry "all_frames": true
//   7. guard: a page without the notice is NOT detected as one

function resetNoticeDom() {
  ALL.length = 0;
  document.body.innerText = '';
  document.body.textContent = '';
}

// 1. The notice is the SECOND heading, not the first (the v0.49 bug:
// first-heading-only detection missed it on signup/login hosts).
resetNoticeDom();
makeEl('h1', 'Create your account');
makeEl('h2', 'A quick note about your Microsoft account');
var ok1 = makeEl('button', 'OK');
var step1 = E.detectStep();
check('1 notice detected when it is not the first heading', step1 === 'notice', step1);

// 2. fillStep('notice') clicks the OK button.
var r2 = E.fillStep('notice', {});
check('2 fillStep(notice) clicks the OK button', ok1.clicked === true, { clicked: ok1.clicked });
check('2b fillStep(notice) reports waiting after the click', r2 && r2.waiting === true, r2);

// 3. OK button with aria-label only (no visible text).
resetNoticeDom();
makeEl('h1', 'Create your account');
makeEl('h2', 'A quick note about your Microsoft account');
var ok3 = makeEl('button', '', { 'aria-label': 'OK' });
var r3 = E.fillStep('notice', {});
check('3 aria-label-only OK button is found and clicked', ok3.clicked === true, { clicked: ok3.clicked });

// 4. No OK button at all: loud diagnostic, not a silent tick.
resetNoticeDom();
makeEl('h1', 'Create your account');
makeEl('h2', 'A quick note about your Microsoft account');
makeEl('button', 'Cancel');
var r4 = E.fillStep('notice', {});
check('4a no OK button reports noticeNoButton', r4 && r4.noticeNoButton === true, r4);
check('4b no OK button reports a non-empty diag', r4 && typeof r4.noticeDiag === 'string' && r4.noticeDiag.length > 0, r4 && r4.noticeDiag);
check('4c diag names the notice heading', r4 && (r4.noticeDiag || '').indexOf('A quick note') !== -1, r4 && r4.noticeDiag);
check('4d diag names the visible buttons', r4 && (r4.noticeDiag || '').indexOf('Cancel') !== -1, r4 && r4.noticeDiag);

// 5. MS-host iframe hint in the diag (the notice may be framed).
resetNoticeDom();
makeEl('h1', 'Create your account');
makeEl('h2', 'A quick note about your Microsoft account');
makeEl('iframe', '', { src: 'https://login.live.com/notice' });
var r5 = E.fillStep('notice', {});
check('5a framed notice still reports noticeNoButton', r5 && r5.noticeNoButton === true, r5);
check('5b diag names the MS-host iframe', r5 && (r5.noticeDiag || '').indexOf('ms-iframe:') !== -1, r5 && r5.noticeDiag);

// 6. Manifests: content_scripts run in all frames.
var fs6 = require('fs');
var manifestPath = process.argv[3] || require('path').join(__dirname, '..', 'extension', 'manifest.json');
var manifestFfPath = process.argv[4] || require('path').join(__dirname, '..', 'extension', 'manifest.firefox.json');
var man6 = fs6.existsSync(manifestPath) ? fs6.readFileSync(manifestPath, 'utf8') : '';
var manFf6 = fs6.existsSync(manifestFfPath) ? fs6.readFileSync(manifestFfPath, 'utf8') : '';
check('6a manifest.json has all_frames in content_scripts', man6.indexOf('"all_frames": true') !== -1, 'missing');
check('6b manifest.firefox.json has all_frames in content_scripts', manFf6.indexOf('"all_frames": true') !== -1, 'missing');

// 7. Guard: a page without the notice is not a notice.
resetNoticeDom();
makeEl('h1', 'Welcome back');
makeEl('button', 'OK');
check('7 no false positive without the notice', E.detectStep() !== 'notice', E.detectStep());

if (failures > 0) { console.log('test-v050-notice FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-v050-notice OK (v0.50 item 9: notice detected on any heading, OK clicked incl. aria-label-only, loud noticeNoButton + diag incl. MS-iframe hint, all_frames manifests, no false positive).');
