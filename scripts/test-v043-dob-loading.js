// v0.43 (Item 10) — DOB Next retry cap + Microsoft Loading interstitial.
// Run: node scripts/test-v043-dob-loading.js
// Fail-before repro against the v0.42 engine, then pass-after:
//   - the Microsoft Loading page (black interstitial: Microsoft logo,
//     spinner, "Loading..." text, no inputs/buttons) must detect as a
//     distinct 'loading' step and the driver must WAIT on it — no fill,
//     no click, no fail, no reload.
//   - a DOB Next click that does not advance the page must be retried
//     with pacing, up to a cap of 3 attempts, then report stuck (the
//     drivers pause with guidance); editing the DOB or leaving the page
//     clears the stuck state by itself.
// Self-contained DOM stub adapted from scripts/test-dob-fill.js
// (same makeEl / matchOne / matchAll / mkSelect patterns).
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

var E = require('../extension/fill-engine.js');
var failures = 0;
function check(name, cond, extra) {
  if (cond) { console.log('PASS: ' + name); }
  else { failures++; console.log('FAIL: ' + name + (extra !== undefined ? ' — ' + JSON.stringify(extra) : '')); }
}

// Fake clock: the engine throttles Next to one click per step per 4 s
// and paces writes 900-2500 ms — advance 5 s per simulated tick.
var fakeNow = 1700000000000;
var realNow = Date.now;
Date.now = function () { return fakeNow; };
function advance(ms) { fakeNow += ms; }

var DOB = '1998-05-14';
var DATA = { dob: DOB, country: 'United States', username: 'testuser05', email: 'testuser05@outlook.com', firstName: 'Test', lastName: 'User', password: 'TestPass123!' };

function resetTest() {
  ALL.length = 0;
  advance(60000); // clear throttle + pacing from earlier cases
  window.__oamNextAt = 0; window.__oamNextStep = '';
  window.location.hostname = 'signup.live.com'; window.location.pathname = '/';
  document.body.innerText = ''; document.body.textContent = '';
  E.resetDropdownState();
  if (typeof E.resetDobNext === 'function') E.resetDobNext();
}

function mkSelect(optVals, name) {
  var s = makeEl('select', '', {});
  s.name = name;
  s.options = optVals.map(function (o) { return { value: String(o), text: String(o) }; });
  s._v = '';
  Object.defineProperty(s, 'value', {
    get: function () { if (this.selectedIndex >= 0 && this.options[this.selectedIndex]) return this.options[this.selectedIndex].value; return this._v || ''; },
    set: function (v) { this._v = v; }, configurable: true
  });
  s.selectedIndex = -1;
  return s;
}

// DOB page: native month/day/year selects + a Next button whose click
// does NOTHING (the page never advances — the stuck case).
function mkDobPageNoAdvance() {
  resetTest();
  makeEl('h1', 'When were you born?');
  var m = mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], 'BirthMonth');
  var d = mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31], 'BirthDay');
  var y = mkSelect([1998, 1999, 2000, 2004], 'BirthYear');
  var next = makeEl('button', 'Next', {});
  next._onClick = function () { /* page never advances */ };
  return { m: m, d: d, y: y, next: next };
}

// The C# driver script's tick, mirrored: detect -> early return on
// unknown/loading -> fill -> gate -> clickNext. The v0.43 driver also
// copies dobNextStuck/dobNextAttempts into R after the click.
function driverTick(data) {
  var step = E.detectStep();
  var R = { step: step, clickedNext: false, dobNextStuck: null, dobNextAttempts: null };
  if (step === 'unknown' || step === 'loading') return R;
  var res = E.fillStep(step, data);
  if (res.filled && E.allStepFieldsFilled(step, data)) R.clickedNext = E.clickNext();
  if (typeof E.dobNextStuck === 'function') R.dobNextStuck = E.dobNextStuck();
  if (typeof E.dobNextAttempts === 'function') R.dobNextAttempts = E.dobNextAttempts();
  return R;
}

function anyClicked() { return ALL.some(function (el) { return el.clicked; }); }

// --- Case 1: Loading page WITH spinner markup -> 'loading' (not 'unknown').
resetTest();
document.body.innerText = 'Microsoft\nLoading...';
document.body.textContent = 'Microsoft\nLoading...';
makeEl('div', '', { role: 'progressbar' });
check('1 loading page with spinner detects as loading', E.detectStep() === 'loading', E.detectStep());

// --- Case 2: Loading page WITHOUT any spinner markup -> still 'loading'
// (the spinner is a supporting signal, never required — markup varies).
resetTest();
document.body.innerText = 'Microsoft\nLoading...';
document.body.textContent = 'Microsoft\nLoading...';
check('2 loading page without spinner still detects as loading', E.detectStep() === 'loading', E.detectStep());

// --- Case 3: DOB fields + visible Next + "Loading..." in body text ->
// NOT loading (a real form is present; the text alone never waits).
resetTest();
document.body.innerText = 'Microsoft\nLoading...';
document.body.textContent = 'Microsoft\nLoading...';
makeEl('h1', 'When were you born?');
mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], 'BirthMonth');
mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31], 'BirthDay');
mkSelect([1998, 1999, 2000, 2004], 'BirthYear');
makeEl('button', 'Next', {});
check('3 DOB page with Loading text still detects as dob', E.detectStep() === 'dob', E.detectStep());

// --- Case 4: loading step -> driver waits only: no fill, no click, no fail.
resetTest();
document.body.innerText = 'Microsoft\nLoading...';
document.body.textContent = 'Microsoft\nLoading...';
makeEl('div', '', { role: 'progressbar' });
var r4 = driverTick(DATA);
check('4a loading tick reports step loading', r4.step === 'loading', r4);
check('4b loading tick clicks nothing', r4.clickedNext === false && !anyClicked(), { clickedNext: r4.clickedNext });

// --- Case 5: DOB Next no-advance -> paced retries -> cap 3 -> stuck.
var pg = mkDobPageNoAdvance();
var clicks = [];
for (var t = 0; t < 6; t++) { var r = driverTick(DATA); clicks.push(r.clickedNext); advance(5000); }
// Tick 1 writes the selects, so pacing blocks its Next click (by design:
// never click Next in the same instant a field was written); ticks 2-4
// click (attempts 1-3); ticks 5-6 must not click (cap reached).
check('5a DOB Next clicks exactly 3 times (ticks 2-4)', clicks[0] === false && clicks[1] === true && clicks[2] === true && clicks[3] === true && clicks.filter(function (c) { return c; }).length === 3, clicks);
check('5b DOB Next stops clicking on ticks 5-6 (cap)', clicks[4] === false && clicks[5] === false, clicks);
check('5c dobNextStuck API exists', typeof E.dobNextStuck === 'function');
check('5d dobNextStuck() is true after the cap', typeof E.dobNextStuck === 'function' && E.dobNextStuck() === true);
check('5e dobNextAttempts() is 3 after the cap', typeof E.dobNextAttempts === 'function' && E.dobNextAttempts() === 3, typeof E.dobNextAttempts === 'function' ? E.dobNextAttempts() : 'missing');

// --- Case 6: after the cap, edit a DOB field -> stuck clears itself,
// Next clicks again, attempts restart at 1.
pg.y.selectedIndex = 1; // 1998 -> 1999: the shown DOB changed
check('6a editing the DOB clears stuck', typeof E.dobNextStuck === 'function' && E.dobNextStuck() === false);
advance(5000);
var c6 = E.clickNext();
check('6b Next clicks again after the DOB edit', c6 === true, c6);
check('6c attempts restart at 1 after the DOB edit', typeof E.dobNextAttempts === 'function' && E.dobNextAttempts() === 1, typeof E.dobNextAttempts === 'function' ? E.dobNextAttempts() : 'missing');

// --- Case 7: after the cap, leave the DOB page -> stuck clears itself.
pg = mkDobPageNoAdvance();
for (var t7 = 0; t7 < 6; t7++) { driverTick(DATA); advance(5000); }
check('7a stuck before leaving the page', typeof E.dobNextStuck === 'function' && E.dobNextStuck() === true);
resetTest();
makeEl('input', '', { type: 'password', name: 'passwd' });
check('7b password page detects as password', E.detectStep() === 'password', E.detectStep());
check('7c leaving the DOB page clears stuck', typeof E.dobNextStuck === 'function' && E.dobNextStuck() === false);

// --- Case 8: resetDobNext() clears the counter (manual-Resume path).
pg = mkDobPageNoAdvance();
for (var t8 = 0; t8 < 6; t8++) { driverTick(DATA); advance(5000); }
check('8a stuck before reset', typeof E.dobNextStuck === 'function' && E.dobNextStuck() === true);
if (typeof E.resetDobNext === 'function') E.resetDobNext();
check('8b resetDobNext API exists', typeof E.resetDobNext === 'function');
check('8c attempts are 0 after reset', typeof E.dobNextAttempts === 'function' && E.dobNextAttempts() === 0);
check('8d stuck is false after reset', typeof E.dobNextStuck === 'function' && E.dobNextStuck() === false);
advance(5000);
var c8 = E.clickNext();
check('8e Next clicks again after reset', c8 === true, c8);

// --- Case 9: pacing — two immediate clickNext() calls, second is throttled.
pg = mkDobPageNoAdvance();
advance(5000);
var c9a = E.clickNext();
var c9b = E.clickNext();
check('9a first immediate Next clicks', c9a === true, c9a);
check('9b second immediate Next is throttled (false)', c9b === false, c9b);

// --- Case 10: "Loading..." on a NON-Microsoft host with no brand text
// is NOT the Microsoft loading page — it stays 'unknown'.
resetTest();
window.location.hostname = 'example.com';
document.body.innerText = 'Loading...';
document.body.textContent = 'Loading...';
makeEl('div', '', { role: 'progressbar' });
check('10 non-Microsoft Loading text stays unknown', E.detectStep() === 'unknown', E.detectStep());

Date.now = realNow;
if (failures > 0) { console.log('test-v043-dob-loading FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-v043-dob-loading OK (10 cases: loading detect with/without spinner, DOB+Loading text is dob, loading tick waits with no click, DOB Next cap 3 + stuck, DOB edit clears stuck, leaving the page clears stuck, resetDobNext, 4 s Next throttle, non-Microsoft Loading stays unknown).');
