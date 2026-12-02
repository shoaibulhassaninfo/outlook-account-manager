// Email / verify-before-Next engine test (v0.29, Items 7 + 11) — run: node scripts/test-email-fill.js
// Minimal DOM stub so extension/fill-engine.js (written for a browser) loads in Node.
// Same harness as scripts/test-dob-fill.js (tag + [attr="v"] / [attr*="v" i]
// / #id / .class matcher), plus document.contains (the v0.29 detached-
// element abort needs it — the real DOM has it; the dob stub does not).
// Cases (Item 7 — verify-before-Next, the 03:37 half-typed email):
//   1. partial email -> Next gate FALSE, fillStep corrects to FULL, gate TRUE
//   2. partial password -> same (gate false, corrected, gate true)
//   3. partial first/last name -> same
//   4. partial recovery email -> same
//   5. taken-retry fill: bare username only — gate accepts bare, rejects
//      full; a partial bare username is corrected to bare + new digits
//   6. a field that TRUNCATES every write (page mask) exhausts 3 sync
//      attempts in ONE call -> writeFailure set, filled=false, gate
//      false (never silent)
//   6b. password exhaustion: writeFailure set, and it contains NO
//      password characters (passwords are never logged)
//   7. v0.34 — no chain: email then password fillStep back to back,
//      both land FULL in ONE call each, no waiting, no typing API
//   8. v0.34 — re-rendered element: the old node leaves the DOM, the
//      live element fills in ONE call, the detached node untouched
//   9. writeVerifiedField / writeFailureText are exported; the password
//      failure text never includes the password value
// Cases (Item 11 — type->clear loop, dropdown-select DOB-only):
//  10. email step with a domain selector on the page: the address
//      fills FULL in one call, the domain dropdown is NEVER touched,
//      ensureDomainOutlook is deleted
//  11. country as a CUSTOM dropdown only: never opened, the reason names
//      it, the DOB still fills, Next is never clicked on an empty country
//  12. country as a native <select>: set directly, filled + Next
//  13. DOB custom dropdowns (month/day/year) still fill — Item 11 did
//      not break the one place dropdown-select is allowed
// Cases (v0.32 — React desync fix, the 07:17 screenshot: full email in
// the DOM, "Enter your email address" on Next):
//  14. a sync native-setter write into a React-tracked input lands
//      the value in REACT STATE too and survives a blur
//  15. stub fidelity: a DIRECT assignment updates the DOM value but
//      NOT React state — a blur re-renders the field empty (the bug)
//  16. the blur test catches a desynced value (DOM full, state empty)
//      and the retry repairs it — filled only after state is synced
// Cases (v0.34 — REBUILD, the 08:36 screenshot: "jamesmcca" + format
// error, Next -> retype -> loop):
//  17. loop guard: partial value + visible format error -> writeFailure
//      (rejected), the value is NEVER retyped, a hand-fixed exact
//      value resumes by itself
//  18. a TAKEN error is NOT a rejection — the retry flow still fills
//  19. the typing chain is DELETED: no typing API, no setTimeout(
//      setInterval( / clearTimeout( in fill-engine.js
//  20. a focused non-empty field (the user is typing) -> waiting, the
//      engine never rewrites under their keystrokes; it fills once
//      they leave the field
// Cases (v0.40 — Item 1, the live stall):
//  21. a username-mode field that strips "@outlook.com" on every write
//      (page normalises the full address to the bare username) — the
//      bare value is ACCEPTED as filled, the Next gate passes
//  22. a field that truncates a BULK native set but accepts per-char
//      appends — writeVerifiedField falls back to the sync typed write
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
  // v0.29 (Item 7): the detached-element abort in typeField reads
  // document.contains — the real DOM has it; the stub needs it too.
  contains: function (el) { return ALL.indexOf(el) !== -1; },
  body: { innerText: '', textContent: '' }
};

var E = require('../extension/fill-engine.js');
// v0.34 (REBUILD): every write is synchronous — one fillStep call
// fills the field (no chains, no timers, no sleep loops).
var failures = 0;
function check(name, cond, extra) {
  if (cond) { console.log('PASS: ' + name); }
  else { failures++; console.log('FAIL: ' + name + (extra !== undefined ? ' — ' + JSON.stringify(extra) : '')); }
}

var FULL_EMAIL = 'emmawilson05@outlook.com';
var PASSWORD = 'Xk9#mQ2!vB7';
var DOB = '1998-05-14';
var MONTH_NAMES = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

function resetDom(heading) {
  ALL.length = 0; listboxOpen = false; listboxOptions = [];
  listboxEl = makeEl('div', '', { role: 'listbox', 'class': 'dropdown open' });
  listboxEl._hidden = true;
  listboxEl.querySelectorAll = function (sel) { return listboxOpen ? matchAll(sel, listboxOptions) : []; };
  listboxEl.getBoundingClientRect = function () { return listboxOpen ? { width: 200, height: 300 } : { width: 0, height: 0 }; };
  E.resetDropdownState();
  makeEl('h1', heading || 'Create account');
}

function mkControl(kind, opts, label, ariaLabel) {
  var attrs = { 'aria-haspopup': 'listbox' };
  if (ariaLabel) attrs['aria-label'] = ariaLabel;
  var ctl = makeEl('button', label, attrs);
  ctl._onClick = function () {
    listboxOpen = true; listboxEl._hidden = false;
    listboxOptions = opts.map(function (o) {
      var op = makeEl('div', o, { role: 'option' });
      op._onClick = function () { ctl.textContent = o; ctl.innerText = o; listboxOpen = false; listboxEl._hidden = true; };
      return op;
    });
  };
  return ctl;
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

function daysList() { var a = []; for (var d = 1; d <= 31; d++) a.push(String(d)); return a; }
function yearsList() { var a = []; for (var y = 1990; y <= 2008; y++) a.push(String(y)); return a; }

function tickDob(times) {
  var r = null;
  for (var i = 0; i < times; i++) { r = E.fillStep('dob', { dob: DOB }); if (r.filled) break; }
  return r;
}

// An input whose every set is truncated to `cap` chars — a page mask
// that refuses the full value (the exhaustion case: 3 chains, then
// writeFailure). Mirrors the truncated-year mask in test-dob-fill.js.
function mkTruncatingInput(attrs, cap) {
  var el = makeEl('input', '', attrs);
  var stored = el.value || '';
  Object.defineProperty(el, 'value', {
    get: function () { return stored; },
    set: function (v) { v = String(v === null || v === undefined ? '' : v); stored = v.slice(0, cap); },
    configurable: true
  });
  return el;
}

// A React-tracked input (v0.32): how React 16+ really behaves.
// React installs its own value descriptor on the element (the
// tracker): a DIRECT el.value = x updates the tracker's cached
// value but NOT the component state. An 'input' event syncs state
// only when the DOM value DIFFERS from the tracker value — a
// direct assignment makes them equal, so React sees "no change"
// and the state stays empty. A blur re-renders the field from
// React state, so a desynced field CLEARS. The NATIVE prototype
// setter bypasses the tracker (it writes the DOM value without
// touching the tracker), so the following input event DOES sync
// state — that is why the fixed typing path works and the old
// direct-assignment path did not.
// mkReactInput builds such an element; installReactPrototype makes
// the engine's setNativeValueOnly find the native setter (the stub
// prototypes are empty objects otherwise — exactly why the plain
// stub inputs still need the direct-assign fallback). The prototype
// descriptor is installed ONLY for the React cases (a plain stub
// input typed while it is installed would never see its own value
// grow — the native setter writes _domValue, not its own data
// property) and removed right after.
function installReactPrototype() {
  Object.defineProperty(global.window.HTMLInputElement.prototype, 'value', {
    get: function () { return this._domValue; },
    set: function (v) { this._domValue = String(v === null || v === undefined ? '' : v); },
    configurable: true
  });
}
function uninstallReactPrototype() {
  try { delete global.window.HTMLInputElement.prototype.value; } catch (e) {}
}
function mkReactInput(attrs) {
  var el = makeEl('input', '', attrs);
  el._domValue = el.value || '';
  el._trackerValue = el._domValue;
  el._reactState = '';
  Object.defineProperty(el, 'value', {
    get: function () { return this._domValue; },
    set: function (v) { v = String(v === null || v === undefined ? '' : v); this._domValue = v; this._trackerValue = v; },
    configurable: true
  });
  el.dispatchEvent = function (ev) {
    var t = ev && ev.type ? ev.type : '';
    if (t === 'input') { if (this._domValue !== this._trackerValue) this._reactState = this._domValue; }
    else if (t === 'blur') { this._domValue = this._reactState; this._trackerValue = this._reactState; }
    return true;
  };
  el.blur = function () { this.dispatchEvent({ type: 'blur' }); };
  return el;
}

// 1. Partial email: the 03:37 defect — the old gate asked only "is
// there ANY value", so a half-typed address passed it and Next
// clicked on it.
resetDom('Create account');
var pEmail = makeEl('input', '', { type: 'email', name: 'loginfmt', value: 'emmawilson05@out' });
check('1a Next gate is FALSE on a half-typed email (was true pre-0.29)', E.allStepFieldsFilled('email', { email: FULL_EMAIL }) === false);
var r1 = E.fillStep('email', { email: FULL_EMAIL });
check('1b partial email is corrected to the FULL address (never trusted)', r1 && r1.filled === true && pEmail.value === FULL_EMAIL, { r: r1, v: pEmail.value });
check('1c Next gate is TRUE once the email is full', E.allStepFieldsFilled('email', { email: FULL_EMAIL }) === true);

// 2. Partial password.
resetDom('Create a password');
var pPass = makeEl('input', '', { type: 'password', name: 'passwd', value: 'Xk9#m' });
check('2a Next gate is FALSE on a half-typed password', E.allStepFieldsFilled('password', { password: PASSWORD }) === false);
var r2 = E.fillStep('password', { password: PASSWORD });
check('2b partial password is corrected to the full password', r2 && r2.filled === true && pPass.value === PASSWORD, { r: r2, v: pPass.value });
check('2c Next gate is TRUE once the password is full', E.allStepFieldsFilled('password', { password: PASSWORD }) === true);

// 3. Partial first/last name.
resetDom('Create account');
var pFirst = makeEl('input', '', { type: 'text', name: 'FirstName', value: 'Emm' });
var pLast = makeEl('input', '', { type: 'text', name: 'LastName', value: 'Wilso' });
check('3a Next gate is FALSE on half-typed names', E.allStepFieldsFilled('name', { firstName: 'Emma', lastName: 'Wilson' }) === false);
var r3 = E.fillStep('name', { firstName: 'Emma', lastName: 'Wilson' });
check('3b partial names are corrected to the full first/last names', r3 && r3.filled === true && pFirst.value === 'Emma' && pLast.value === 'Wilson', { r: r3, f: pFirst.value, l: pLast.value });
check('3c Next gate is TRUE once the names are full', E.allStepFieldsFilled('name', { firstName: 'Emma', lastName: 'Wilson' }) === true);

// 4. Partial recovery email.
resetDom('Help protect your account');
var pRec = makeEl('input', '', { type: 'email', name: 'recoveryEmail', value: 'recovery.test@exa' });
check('4a Next gate is FALSE on a half-typed recovery email', E.allStepFieldsFilled('recovery', { recoveryEmail: 'recovery.test@example.com' }) === false);
var r4 = E.fillStep('recovery', { recoveryEmail: 'recovery.test@example.com' });
check('4b partial recovery email is corrected to the full address', r4 && r4.filled === true && pRec.value === 'recovery.test@example.com', { r: r4, v: pRec.value });
check('4c Next gate is TRUE once the recovery email is full', E.allStepFieldsFilled('recovery', { recoveryEmail: 'recovery.test@example.com' }) === true);

// 5. Taken-retry fill (v0.12 rule): BARE username + new digits only —
// no .com, no @outlook.com. The gate must accept the bare value and
// reject the full address in retry mode.
resetDom('Create account');
var rtEl = makeEl('input', '', { type: 'email', name: 'loginfmt', value: 'emmawilson4' });
check('5a retry gate is FALSE on a partial bare username', E.allStepFieldsFilled('email', { username: 'emmawilson47', retryFill: true }) === false);
var r5 = E.fillStep('email', { username: 'emmawilson47', retryFill: true });
check('5b retry fill corrects to the bare username + new digits (no domain)', r5 && r5.filled === true && rtEl.value === 'emmawilson47', { r: r5, v: rtEl.value });
check('5c retry gate ACCEPTS the bare username', E.allStepFieldsFilled('email', { username: 'emmawilson47', retryFill: true }) === true);
rtEl.value = 'emmawilson47@outlook.com';
check('5d retry gate REJECTS the full address (bare username only on retry)', E.allStepFieldsFilled('email', { username: 'emmawilson47', retryFill: true }) === false);

// 9. Exports + password secrecy (sync — runs before the typing cases).
check('9a writeVerifiedField is exported (Item 7 verify-before-Next)', typeof E.writeVerifiedField === 'function' && typeof E.writeFailureText === 'function');
var pwFailText = E.writeFailureText('password', { value: PASSWORD }, PASSWORD);
check('9b writeFailureText never includes a password value', pwFailText.indexOf('Xk9') === -1 && pwFailText.indexOf('mQ2') === -1 && pwFailText.indexOf(PASSWORD) === -1, pwFailText);

// 12. Country as a native <select>: set directly, filled + Next.
// (Runs BEFORE case 11: the country branch remembers a failed
// country for its wanted value, so the native case must not follow
// a failed custom one for the same country.)
resetDom('Add some details');
var cSel12 = mkSelect(['United States', 'United Kingdom', 'Canada'], 'Country');
var r12 = E.fillStep('country', { dob: DOB, country: 'USA' });
check('12 country as a native <select> is set directly (filled + Next)', r12 && r12.filled === true && cSel12.value === 'United States', { r: r12, v: cSel12.value });

// 13. v0.50 (Item 10 — MANUAL DOB): the DOB custom dropdowns are
// NEVER filled by the engine — it only READS what the user typed.
// The dropdown machinery itself still works (the country pick uses
// the same listbox drive), but month/day/year are hands-off.
resetDom();
var m13 = mkControl('month', MONTH_NAMES, 'Month', 'Month');
var d13 = mkControl('day', daysList(), 'Day', 'Day');
var y13 = mkControl('year', yearsList(), 'Year', 'Year');
var r13 = tickDob(9);
check('13a DOB custom dropdowns are NEVER filled by the engine (v0.50 Item 10 — manual DOB)', r13 && r13.needDob === true && r13.filled !== true && m13.clicked !== true && d13.clicked !== true && y13.clicked !== true, r13);
check('13b DOB Next gate is FALSE on the empty page', E.allStepFieldsFilled('dob', { dob: DOB }) === false);
// The user picks the DOB by hand on the same dropdowns — the gate
// reads the shown values (dobPageValue), never data.dob.
m13.textContent = 'March'; m13.innerText = 'March';
d13.textContent = '15'; d13.innerText = '15';
y13.textContent = '1998'; y13.innerText = '1998';
check('13c hand-picked DOB passes the Next gate', E.allStepFieldsFilled('dob', { dob: DOB }) === true, E.dobPageValue());

// v0.34 (REBUILD): every write is synchronous — no chains, no timers,
// no sleep loops. Each case is ONE fillStep call (a second call only
// where the case itself retries or resumes).
function runTypingCases() {
  // 6. Exhaustion: a field that truncates EVERY write to 8 chars.
  // 3 sync attempts in ONE call, then writeFailure — never silent,
  // never Next.
  resetDom('Create account');
  var xEmail = makeEl('input', '', { type: 'email', name: 'loginfmt' });
  // Truncate every set to 8 chars (a page mask refusing the value).
  var storedX = '';
  Object.defineProperty(xEmail, 'value', {
    get: function () { return storedX; },
    set: function (v) { v = String(v === null || v === undefined ? '' : v); storedX = v.slice(0, 8); },
    configurable: true
  });
  var rx = E.fillStep('email', { email: FULL_EMAIL });
  check('6a truncating email field exhausts 3 sync attempts -> writeFailure set (never silent)', rx && typeof rx.writeFailure === 'string' && rx.writeFailure.length > 0, rx && rx.writeFailure);
  check('6b exhausted email never reports filled (no Next on a partial value)', rx && rx.filled !== true, rx);
  check('6c Next gate stays FALSE on the truncated value', E.allStepFieldsFilled('email', { email: FULL_EMAIL }) === false);

  // 6d. Password exhaustion: same, and the reason carries NO password.
  resetDom('Create a password');
  var xPass = mkTruncatingInput({ type: 'password', name: 'passwd' }, 4);
  var rxp = E.fillStep('password', { password: PASSWORD });
  check('6d truncating password field exhausts 3 sync attempts -> writeFailure set', rxp && typeof rxp.writeFailure === 'string' && rxp.writeFailure.length > 0, rxp && rxp.writeFailure);
  check('6e password writeFailure contains NO password characters', rxp && rxp.writeFailure && rxp.writeFailure.indexOf('Xk9') === -1 && rxp.writeFailure.indexOf(PASSWORD) === -1, rxp && rxp.writeFailure);
  check('6f exhausted password never reports filled', rxp && rxp.filled !== true, rxp);

  // 7. v0.34 — no chain: an email fillStep followed immediately by a
  // password fillStep — both land FULL in ONE call each, no waiting,
  // no isTypingActive, nothing left running.
  resetDom('Create account');
  var kEmail = makeEl('input', '', { type: 'email', name: 'loginfmt' });
  var kPass = makeEl('input', '', { type: 'password', name: 'passwd' });
  var rk1 = E.fillStep('email', { email: 'a@outlook.com' });
  check('7a email fills FULL in ONE synchronous call (no chain, no waiting)', rk1 && rk1.filled === true && kEmail.value === 'a@outlook.com' && rk1.waiting !== true, rk1);
  var rk2 = E.fillStep('password', { password: 'Xk9#mQ2' });
  check('7b password fills FULL right after, in ONE call (nothing left running)', rk2 && rk2.filled === true && kPass.value === 'Xk9#mQ2', rk2);
  check('7c no typing API remains (isTypingActive / setHumanTyping deleted)', E.isTypingActive === undefined && E.setHumanTyping === undefined);

  // 8. v0.34 — re-rendered element: the page re-renders (React) and
  // the old node leaves the DOM — the live element fills in ONE call,
  // the detached node never gets the value.
  resetDom('Create account');
  var dEl1 = makeEl('input', '', { type: 'email', name: 'loginfmt' });
  var idx = ALL.indexOf(dEl1);
  if (idx !== -1) ALL.splice(idx, 1); // re-render: old node leaves the DOM
  var dEl2 = makeEl('input', '', { type: 'email', name: 'loginfmt' });
  var rd2 = E.fillStep('email', { email: 'a@outlook.com' });
  check('8 live element fills after the re-render (detached node never got the value)', rd2 && rd2.filled === true && dEl2.value === 'a@outlook.com' && dEl1.value !== 'a@outlook.com', { r: rd2, v2: dEl2.value, v1: dEl1.value });

  // 10. Item 11 — type->clear loop: a domain selector sits next to
  // the email field. The address must fill FULL in one call and the
  // domain control must never move.
  resetDom('Create account');
  var domCtl = mkControl('domain', ['@outlook.com', '@hotmail.com'], '@outlook.com');
  var e11 = makeEl('input', '', { type: 'email', name: 'loginfmt' });
  var r11 = E.fillStep('email', { email: FULL_EMAIL });
  check('10a email fills FULL with a domain selector on the page (no type-clear loop)', r11 && r11.filled === true && e11.value === FULL_EMAIL, { r: r11, v: e11.value });
  check('10b domain dropdown NEVER touched on the email step (Item 11)', domCtl.clicked !== true, { clicked: domCtl.clicked });
  check('10c ensureDomainOutlook is deleted (no domain drive anywhere)', E.ensureDomainOutlook === undefined && E.findDomainSelect === undefined && E.domainShowsOutlook === undefined);

  // 11. v0.43 (Item 14 — Shoaib YES, overrides Item 11): the country
  // custom dropdown IS opened — via pickCountryFromListbox, same DOB
  // listbox machinery — the wanted option is clicked and the shown
  // value verifies. v0.50 (Item 10 — MANUAL DOB): the DOB is NEVER
  // filled by the engine — the country fills, the DOB waits for the
  // user (needDob). NOTE: the country control carries an aria-label
  // here (like the real page's persistent label) — without it the
  // stub control is unfindable after the pick (its text becomes the
  // picked value) and every later tick reports a phantom country
  // failure; the real page re-finds the control via its label.
  resetDom('Add some details');
  var ccCtl = mkControl('country', ['United States', 'United Kingdom', 'Canada'], 'Country', 'Country');
  mkControl('month', MONTH_NAMES, 'Month', 'Month');
  mkControl('day', daysList(), 'Day', 'Day');
  mkControl('year', yearsList(), 'Year', 'Year');
  var r11c = null;
  for (var i11 = 0; i11 < 15; i11++) {
    r11c = E.fillStep('country', { dob: DOB, country: 'USA' });
    if (r11c && r11c.needDob && ccCtl.textContent === 'United States') break;
  }
  check('11a custom country dropdown IS opened via listbox pick (v0.43 Item 14)', ccCtl.clicked === true && ccCtl.textContent === 'United States', { clicked: ccCtl.clicked, shown: ccCtl.textContent });
  check('11b no country failure once the pick ran (the pick verifies, nothing to report)', r11c && !r11c.dobFailure, r11c && r11c.dobFailure);
  check('11c DOB is NOT filled by the engine (v0.50 Item 10 — manual DOB)', r11c && r11c.needDob === true && !(r11c.fields && r11c.fields.indexOf('date of birth') !== -1), r11c);
  check('11d driver never clicks Next on the empty DOB (needDob holds)', r11c && r11c.needDob === true, r11c);

  // 14-16. v0.32 — React desync (the 07:17 screenshot). The prototype
  // descriptor is installed ONLY for these cases (see the helper
  // comment — a plain stub input typed while it is installed would
  // never see its own value grow) and removed right after.
  installReactPrototype();
  resetDom('Create account');
  var rEl = mkReactInput({ type: 'email', name: 'loginfmt' });
  var r14 = E.fillStep('email', { email: FULL_EMAIL });
  check('14a React-tracked email fills FULL via the native-setter sync write', r14 && r14.filled === true && rEl.value === FULL_EMAIL, { r: r14, v: rEl.value });
  check('14b React STATE holds the full email (not just the DOM)', rEl._reactState === FULL_EMAIL, { state: rEl._reactState });
  rEl.blur();
  check('14c value survives a blur (no desync — the 07:17 bug is fixed)', rEl.value === FULL_EMAIL, { v: rEl.value });

  // 15. Stub fidelity: direct assignment is the bug itself.
  resetDom('Create account');
  var fEl = mkReactInput({ type: 'email', name: 'loginfmt' });
  fEl.value = 'x@outlook.com'; // direct assign — the OLD typing path
  fEl.dispatchEvent(new Event('input', { bubbles: true }));
  check('15a direct assignment does NOT update React state (the desync)', fEl._reactState === '' && fEl.value === 'x@outlook.com', { state: fEl._reactState, dom: fEl.value });
  fEl.blur();
  check('15b blur re-renders from React state — the desynced field clears', fEl.value === '', { v: fEl.value });

  // 16. The blur test catches a desynced value and the retry repairs it.
  resetDom('Create account');
  var dEl = mkReactInput({ type: 'email', name: 'loginfmt' });
  dEl.value = FULL_EMAIL; // desynced: DOM shows it, React state is empty
  dEl.dispatchEvent(new Event('input', { bubbles: true }));
  check('16a pre-check: DOM shows the full email but React state is empty', dEl.value === FULL_EMAIL && dEl._reactState === '', { dom: dEl.value, state: dEl._reactState });
  var r16 = E.fillStep('email', { email: FULL_EMAIL });
  check('16b blur test catches the desync + retry repairs it (filled, state synced)', r16 && r16.filled === true && dEl.value === FULL_EMAIL && dEl._reactState === FULL_EMAIL, { r: r16, v: dEl.value, state: dEl._reactState });
  uninstallReactPrototype();

  // 17. v0.34 — LOOP GUARD (the 08:36 screenshot): the email field
  // holds a PARTIAL value ("jamesmcca") and Microsoft shows the
  // format error. The engine must NOT retype it — it reports
  // writeFailure (rejected), leaves the value untouched, and never
  // reports filled. The user fixes it by hand -> the next tick
  // resumes by itself (filled, no retype of a good value).
  resetDom('Create account');
  var FULL_JAMES = 'jamesmccarthy46@outlook.com';
  var jEl = makeEl('input', '', { type: 'email', name: 'loginfmt', value: 'jamesmcca' });
  makeEl('div', 'Enter your email address in the format: someone@example.com.', { role: 'alert' });
  var r17a = E.fillStep('email', { email: FULL_JAMES });
  check('17a partial value + visible format error -> writeFailure (rejected), never filled', r17a && typeof r17a.writeFailure === 'string' && r17a.writeFailure.length > 0 && r17a.filled !== true, r17a);
  check('17b the rejected value is NEVER retyped (still "jamesmcca")', jEl.value === 'jamesmcca', { v: jEl.value });
  check('17c the reason names the rejection (not a silent write failure)', r17a && r17a.writeFailure && r17a.writeFailure.indexOf('rejected') !== -1, r17a && r17a.writeFailure);
  check('17d findStepError sees the format error', E.findStepError() === 'Enter your email address in the format: someone@example.com.', E.findStepError());
  // The user fixes it by hand on the page (the error element stays
  // in the DOM in this stub — the real page clears it on input; the
  // equal-value path never consults the error, so the resume works
  // either way).
  jEl.value = FULL_JAMES;
  var r17e = E.fillStep('email', { email: FULL_JAMES });
  check('17e hand-fixed exact value resumes by itself (filled, no loop)', r17e && r17e.filled === true && jEl.value === FULL_JAMES, { r: r17e, v: jEl.value });
  check('17f Next gate is TRUE once the hand-fixed email is full', E.allStepFieldsFilled('email', { email: FULL_JAMES }) === true);

  // 18. v0.34 — a TAKEN error is NOT a rejection: the field holds a
  // taken username and Microsoft shows "already taken" — the loop
  // guard must not block the retry flow (bare variant + new digits).
  resetDom('Create account');
  var tEl = makeEl('input', '', { type: 'email', name: 'loginfmt', value: 'emmawilson05' });
  makeEl('div', 'This username is already taken. Try another.', { role: 'alert' });
  var r18 = E.fillStep('email', { username: 'emmawilson47', retryFill: true });
  check('18a taken error does NOT trigger the loop guard (retry fills)', r18 && r18.filled === true && tEl.value === 'emmawilson47', { r: r18, v: tEl.value });
  check('18b findStepError ignores a taken error (returns empty)', E.findStepError() === '', E.findStepError());

  // 19. v0.34 — the typing chain is DELETED from the engine: no
  // typing API on the exports, and no timer/chain code in the source.
  var fs = require('fs');
  var engineSrc = fs.readFileSync(__dirname + '/../extension/fill-engine.js', 'utf8');
  check('19a typing API deleted from the exports', E.setHumanTyping === undefined && E.isTypingActive === undefined && E.typeField === undefined && E.writeTextField === undefined);
  check('19b no setTimeout( / setInterval( / clearTimeout( calls in fill-engine.js', engineSrc.indexOf('setTimeout(') === -1 && engineSrc.indexOf('setInterval(') === -1 && engineSrc.indexOf('clearTimeout(') === -1);
  check('19c no typing-chain identifiers in fill-engine.js', engineSrc.indexOf('typingChain') === -1 && engineSrc.indexOf('humanTypingEnabled') === -1 && engineSrc.indexOf('typingDoneFor') === -1);
  check('19d sync write API exported (typeTextSync + findStepError + rejectedText)', typeof E.typeTextSync === 'function' && typeof E.findStepError === 'function' && typeof E.rejectedText === 'function');

  // 20. v0.34 — the user is typing in the field right now (focused,
  // non-empty): the engine WAITS and never clears/rewrites under
  // their keystrokes; once they leave the field, the next tick fills.
  resetDom('Create account');
  var uEl = makeEl('input', '', { type: 'email', name: 'loginfmt', value: 'emmawilson05@out' });
  global.document.activeElement = uEl;
  var r20a = E.fillStep('email', { email: FULL_EMAIL });
  check('20a focused non-empty field -> waiting, value untouched', r20a && r20a.waiting === true && r20a.filled !== true && uEl.value === 'emmawilson05@out', r20a);
  global.document.activeElement = null;
  var r20b = E.fillStep('email', { email: FULL_EMAIL });
  check('20b once the user leaves the field, the next tick fills it', r20b && r20b.filled === true && uEl.value === FULL_EMAIL, { r: r20b, v: uEl.value });

  // 21. v0.40 (Item 1 — THE live stall): a username-mode field that
  // normalises a full address to the bare username on every write
  // (the live page strips "@outlook.com" on blur/input) — the engine
  // must ACCEPT the bare value as filled instead of rewriting it
  // forever and never clicking Next. Before the fix: writeVerifiedField
  // rewrote the full address 3x, the page kept stripping it, 'failed'
  // came back and the Next gate stayed false.
  function mkDomainStripInput(attrs) {
    var el = makeEl('input', '', attrs);
    var stored = el.value || '';
    Object.defineProperty(el, 'value', {
      get: function () { return stored; },
      set: function (v) { v = String(v === null || v === undefined ? '' : v); stored = v.split('@')[0]; },
      configurable: true
    });
    return el;
  }
  resetDom('Create account');
  var el21 = mkDomainStripInput({ type: 'email', id: 'loginfmt', name: 'loginfmt', value: 'emmawilson05' });
  var r21 = E.fillStep('email', { email: FULL_EMAIL, username: 'emmawilson05' });
  check('21a bare username accepted as filled (page strips the domain)', r21 && r21.filled === true && el21.value === 'emmawilson05', r21);
  check('21b email Next gate passes on the bare value', E.allStepFieldsFilled('email', { email: FULL_EMAIL, username: 'emmawilson05' }) === true);

  // 22. v0.40 (Item 1 — typed fallback): a field that truncates a BULK
  // native set (mirrors the live year field that truncates a bulk set
  // to "200") but accepts per-char appends — writeVerifiedField must
  // fall back to the sync typed write instead of failing after 3
  // bulk attempts.
  function mkBulkTruncateInput(attrs) {
    var el = makeEl('input', '', attrs);
    var stored = el.value || '';
    Object.defineProperty(el, 'value', {
      get: function () { return stored; },
      set: function (v) {
        v = String(v === null || v === undefined ? '' : v);
        if (v.length > stored.length + 1) stored = v.slice(0, 3);
        else stored = v;
      },
      configurable: true
    });
    return el;
  }
  resetDom('Create account');
  var el22 = mkBulkTruncateInput({ type: 'email', id: 'loginfmt', name: 'loginfmt', value: '' });
  var r22 = E.fillStep('email', { email: FULL_EMAIL, username: 'emmawilson05' });
  check('22 truncated bulk set recovers via the typed fallback', r22 && r22.filled === true && el22.value === FULL_EMAIL, r22);
}

runTypingCases();
if (failures > 0) { console.log('test-email-fill FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-email-fill OK (22 numbered cases: partial email/password/name/recovery gate-false + corrected to full + gate-true / retry-fill bare username accepted, full rejected / truncating-field exhaustion -> writeFailure + no Next + password failure carries no password / v0.34 sync: back-to-back fills land in one call each, no chain / re-rendered element fills, detached node untouched / Item 11: domain dropdown never touched + ensureDomainOutlook deleted / v0.43 Item 14: custom country picked from the listbox + no failure once the pick ran + DOB never filled by the engine (v0.50 Item 10 — manual DOB) + needDob holds Next / native country select fills / DOB custom dropdowns never filled by the engine, hand-picked DOB passes the gate / v0.32 React desync: native-setter sync write lands React state + survives blur, direct assignment leaves state empty + blur clears it, blur test catches a desynced value + retry repairs it / v0.34 loop guard: partial + format error -> rejected, never retyped, hand-fix resumes / taken error is NOT a rejection / typing chain deleted from engine + no timers / focused field waits, never rewrites under the user / v0.40: bare username accepted when the page strips the domain + truncated bulk set recovers via the typed fallback).');
