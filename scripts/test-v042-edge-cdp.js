'use strict';
// v0.41 LIVE-ISSUE REPROS (A–H) — run: node scripts/test-v041-live-issues.js
// Fail-before cases for the live v0.40 stalls Shoaib reported 2026-12-01,
// each modelled on his screenshots / words, driven against the REAL
// extension/fill-engine.js through the same stub-DOM pattern as
// scripts/test-dob-fill.js + scripts/test-two-factor-engine.js.
//   A — DOB fills but Next never clicks (signup.live.com "Add some details").
//   B — "A quick note about your Microsoft account" OK never clicks.
//   C — 2FA intro "Set up two-step verification" Next never clicks
//       (false 'recovery' detection from the "Print or write down your
//       recovery code." step-3 text).
//   D — authenticator setup page: lowercase secret key never read, so no
//       TOTP code is ever generated/entered.
//   E — "Two-step verification is turned on" recovery-code page: code
//       never saved, Next never clicked.
//   F — 'finishing' branch reports done when the Finish button is gone
//       (mid-transition race: wizard not actually finished).
// Fake keys/codes below are obvious placeholders (abcd… / ABCDE…), never
// real account values.
var ALL = [];
var failures = 0;
function check(name, cond, extra) {
  if (cond) { console.log('PASS: ' + name); }
  else { failures++; console.log('FAIL: ' + name + (extra !== undefined ? ' — ' + JSON.stringify(extra) : '')); }
}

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
    childNodes: [],
    getAttribute: function (n) { return this._attrs[n] !== undefined ? String(this._attrs[n]) : ''; },
    setAttribute: function (n, v) { this._attrs[n] = v; },
    getBoundingClientRect: function () { return this._hidden ? { width: 0, height: 0 } : { width: 120, height: 24 }; },
    focus: function () {
      // Focusing one field blurs the previously focused one (real
      // browser behaviour) — a Fluent ComboBox filter input reverts
      // to its selected value on blur (see _comboRevert below).
      if (activeEl && activeEl !== this && activeEl.blur) activeEl.blur();
      activeEl = this; this.focused = true;
    },
    blur: function () {
      this.focused = false;
      // v0.41 (Item A): a Fluent ComboBox filter input shows only
      // its SELECTED option — text typed into it without picking an
      // option reverts on blur (React state never took it).
      if (this._comboRevert) this.value = '';
    },
    click: function () { this.clicked = true; if (this.focus) this.focus(); if (this._onClick) this._onClick(); },
    dispatchEvent: function () { this._dispatchCount = (this._dispatchCount || 0) + 1; return true; },
    closest: function () { return null; },
    parentElement: null,
    querySelectorAll: function (sel) { return matchAll(sel, this._children); },
    appendChild: function (c) { this._children.push(c); c.parentElement = this; return c; }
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

// ---------- listbox state machine (from test-dob-fill.js) ----------
var listboxOpen = false, listboxOptions = [];
var listboxEl = null;
var BODY_TEXT = '';
var activeEl = null;
var fakeNow = Date.now();
Date.now = function () { return fakeNow; };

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
  dispatchEvent: function () { return true; },
  body: {
    get innerText() { return BODY_TEXT; },
    set innerText(v) { BODY_TEXT = v; },
    textContent: '',
    click: function () { listboxOpen = false; if (listboxEl) listboxEl._hidden = true; }
  }
};
global.Event = function Event(type, opts) { this.type = type; this.bubbles = !!(opts && opts.bubbles); };
global.window.window = global.window;
global.window.document = global.document;

var E = require('../extension/fill-engine.js');

function resetDom(hostname, pathname) {
  ALL.length = 0; listboxOpen = false; listboxOptions = []; BODY_TEXT = '';
  activeEl = null;
  fakeNow += 11000; // past the 10 s Can't-scan / key-Next re-click guards
  delete global.window.__oamNextAt; delete global.window.__oamNextStep;
  global.window.location = { hostname: hostname || 'signup.live.com', pathname: pathname || '/' };
  listboxEl = makeEl('div', '', { role: 'listbox', 'class': 'dropdown open' });
  listboxEl._hidden = true;
  listboxEl.querySelectorAll = function (sel) { return listboxOpen ? matchAll(sel, listboxOptions) : []; };
  listboxEl.getBoundingClientRect = function () { return listboxOpen ? { width: 200, height: 300 } : { width: 0, height: 0 }; };
  E.resetDropdownState();
}
function heading(t) { return makeEl('h1', t); }
function bodyText(t) { BODY_TEXT = t; }
function btn(t, attrs) { return makeEl('button', t, attrs); }
function link(t, attrs) { return makeEl('a', t, attrs); }
function div(t, attrs) { return makeEl('div', t, attrs); }
function input(attrs) { return makeEl('input', '', attrs); }

var MONTH_NAMES = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
function daysList() { var a = []; for (var d = 1; d <= 31; d++) a.push(String(d)); return a; }
function yearsList() { var a = []; for (var y = 1981; y <= 2004; y++) a.push(String(y)); return a; }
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
// The driver tick loop, mirroring content.js / CdpBrowserService FillDriverScript:
// detectStep -> fillStep -> (waiting returns) -> filled + gate -> clickNext.
// One tick per 2 s, as the real drivers poll.
function driveSignup(data, maxTicks) {
  var nextBtn = null;
  var all = ALL.filter(function (e) { return e.tagName === 'BUTTON'; });
  for (var i = 0; i < all.length; i++) { if ((all[i].textContent || '').trim() === 'Next') nextBtn = all[i]; }
  var lastStep = '', lastRes = null;
  for (var t = 0; t < maxTicks; t++) {
    fakeNow += 2000;
    var step = E.detectStep();
    lastStep = step;
    if (step === 'done') return { nextClicked: !!(nextBtn && nextBtn.clicked), done: true, ticks: t + 1, lastStep: step, lastRes: lastRes };
    if (step === 'unknown') return { nextClicked: !!(nextBtn && nextBtn.clicked), done: false, ticks: t + 1, lastStep: step, lastRes: lastRes };
    var res = E.fillStep(step, data);
    lastRes = res;
    if (res.newEmailClicked || res.waiting) continue;
    if (res.filled && E.allStepFieldsFilled(step, data)) E.clickNext();
    if (nextBtn && nextBtn.clicked) return { nextClicked: true, done: false, ticks: t + 1, lastStep: step, lastRes: res };
  }
  return { nextClicked: !!(nextBtn && nextBtn.clicked), done: false, ticks: maxTicks, lastStep: lastStep, lastRes: lastRes };
}

// Fluent ComboBox filter input (v0.41 Item A model): the DOB control on
// Microsoft's live "Add some details" page. The input carries the
// aria-label the engine's MONTH/DAY selectors match, so findMonth()
// returns IT (not the dropdown button) — and text typed into it without
// picking an option reverts on blur (selected option is still empty).
// Clicking it toggles its listbox; picking an option sets the input's
// value for good (a real selection updates React state).
function mkComboInput(kind, opts, label) {
  var inp = makeEl('input', '', { role: 'combobox', 'aria-haspopup': 'listbox', 'aria-expanded': 'false', 'aria-label': label });
  inp._comboRevert = true;
  inp._onClick = function () {
    if (listboxOpen) { listboxOpen = false; listboxEl._hidden = false; listboxEl._hidden = true; return; }
    listboxOpen = true; listboxEl._hidden = false;
    listboxOptions = opts.map(function (o) {
      var op = makeEl('div', o, { role: 'option' });
      op._onClick = function () { inp.value = o; inp.textContent = o; inp._comboRevert = false; listboxOpen = false; listboxEl._hidden = true; };
      return op;
    });
  };
  return inp;
}
var DOB = '1990-05-08'; // May 8, 1990
var DATA = { country: 'United States', dob: DOB };

// ---------- v0.42 EDGE CDP LIVE-ISSUE REPROS ----------
// Shoaib live on v0.41 + Microsoft Edge (confirmed 2026-12-01 13:30 EST):
// (1) DOB bhara hua, Next nahi; (2) notice par OK nahi; (3) 2FA key
// capture nahi (na TOTP, na export 2FA Key); (4) Dashboard Open par
// login persist nahi. Firefox BiDi is NOT suspect here — Edge CDP path.
// The v0.41 Model R missed the TRUE Fluent shape: the ComboBox is a
// CONTAINER (div role=combobox, aria-labelledby) wrapping a filter
// <input>; a picked value lives ONLY in the input's .value — the
// container text stays the placeholder. controlShownText() never reads
// a descendant input's value, so the DOB verify AND the country gate
// both read '' while the inputs show the values.
// Fake data only below (May 8 1990 / United States), no real values.

// Fluent ComboBox, true live shape: container + filter input inside.
// Picking an option sets ONLY the input value; the container text
// (placeholder/title) never changes — exactly like the live page.
function mkFluentCombo(kind, opts, label, preselected) {
  var lbl = makeEl('label', label, { id: 'lbl-' + kind });
  var ctl = makeEl('div', label, { role: 'combobox', 'aria-haspopup': 'listbox', 'aria-expanded': 'false', 'aria-labelledby': 'lbl-' + kind });
  var inp = makeEl('input', '', { 'aria-label': label });
  inp.value = preselected || '';
  inp._comboRevert = !preselected;
  ctl.appendChild(inp);
  ctl._input = inp;
  ctl._onClick = function () {
    if (listboxOpen) { listboxOpen = false; listboxEl._hidden = true; return; }
    listboxOpen = true; listboxEl._hidden = false;
    listboxOptions = opts.map(function (o) {
      var op = makeEl('div', o, { role: 'option' });
      op._onClick = function () { inp.value = o; inp._comboRevert = false; listboxOpen = false; listboxEl._hidden = true; };
      return op;
    });
  };
  return ctl;
}
function fluentPage(preselectedCountry) {
  resetDom('signup.live.com', '/');
  heading('Add some details');
  bodyText('Add some details Country Date of birth');
  mkFluentCombo('country', ['United States', 'Pakistan', 'United Kingdom'], 'Country', preselectedCountry || '');
  mkFluentCombo('month', MONTH_NAMES, 'Month', '');
  mkFluentCombo('day', daysList(), 'Day', '');
  mkFluentCombo('year', yearsList(), 'Year', '');
  return btn('Next', { type: 'submit' });
}

// ---------- E1: Fluent containers, country pre-selected, DOB from placeholders ----------
// Live v0.41 Edge state: country input shows United States, DOB inputs
// get picked — Next must click. Fail-before: the container verify reads
// '' (value lives only in the inputs), month re-drives once then fails
// 'verify-failed', and the country rescue never fires — Next never clicks.
var nextE1 = fluentPage('United States');
var e1 = driveSignup(DATA, 14);
check('E1 Fluent containers + pre-selected country: Next clicked within 14 ticks', e1.nextClicked === true, e1);

// ---------- E1b: same shape, everything ALREADY showing ----------
// DOB + country already in the filter inputs — the verify path alone
// must accept them and click Next on the first tick.
var nextE1b = fluentPage('United States');
var m1 = ALL.filter(function (e) { return e._input && e._input.getAttribute('aria-label') === 'Month'; })[0];
check('E1b setup: month control is the container (not the input)', !!m1, { found: !!m1 });
// Pre-fill the DOB inputs directly (a previous session's picks).
ALL.forEach(function (e) { if (e.tagName === 'INPUT' && e.getAttribute('aria-label') === 'Month') { e.value = 'May'; e._comboRevert = false; } });
ALL.forEach(function (e) { if (e.tagName === 'INPUT' && e.getAttribute('aria-label') === 'Day') { e.value = '8'; e._comboRevert = false; } });
ALL.forEach(function (e) { if (e.tagName === 'INPUT' && e.getAttribute('aria-label') === 'Year') { e.value = '1990'; e._comboRevert = false; } });
var e1b = driveSignup(DATA, 8);
check('E1b Fluent containers already filled: Next clicked within 8 ticks', e1b.nextClicked === true, e1b);

// ---------- E2: Fluent containers, country EMPTY — v0.43 Item 14 ----------
// Guards the new rule (Shoaib YES, overrides the old fail-LOUD rule):
// the empty Fluent country is picked from the listbox (same DOB
// machinery) instead of failing — an empty country input must NOT be
// read as a value; after the pick the DOB fills and Next clicks
// (the whole flow lands within the 6 ticks in this shape).
var nextE2 = fluentPage('');
var sawCountryFailureE2 = false;
// v0.44: 8 ticks, not 6 — the final DOB pick lands on tick 4 and
// clickNext() paces 900–2500 ms after the last write (noteWrite), so
// with 2000 ms/tick the click can only be GUARANTEED by tick 6.
// 6 ticks failed 1 in 5 runs on the random pace alone (pre-existing
// flake, no engine change).
for (var tE2 = 0; tE2 < 8; tE2++) {
  fakeNow += 2000;
  var stepE2 = E.detectStep();
  var resE2 = E.fillStep(stepE2, DATA);
  if (resE2.dobFailure && /country/i.test(resE2.dobFailure)) sawCountryFailureE2 = true;
  if (resE2.filled && E.allStepFieldsFilled(stepE2, DATA)) E.clickNext();
}
check('E2 Fluent country empty: picked from the listbox, no failure (v0.43 Item 14)', sawCountryFailureE2 === false && E.countryShowsWant('United States') === true, { sawFailure: sawCountryFailureE2 });
check('E2 Fluent country empty: Next IS clicked after pick + DOB fill (v0.43 Item 14)', nextE2.clicked === true);

// ---------- E3: notice modal, page h1 FIRST ----------
// account.microsoft.com '/': the page h1 is 'Welcome back' and the
// modal title is a LATER h2. pageHeading() returns only the first
// heading, so detectStep missed the notice and reported done.
resetDom('account.microsoft.com', '/');
heading('Welcome back');
makeEl('h2', 'A quick note about your Microsoft account');
bodyText('Welcome back Your Microsoft account A quick note about your Microsoft account john.thomas3506@outlook.com');
var okE3 = btn('OK');
var stepE3 = E.detectStep();
check('E3 notice modal behind page h1 detected as notice (not done)', stepE3 === 'notice', { step: stepE3 });
E.fillStep(stepE3, {});
check('E3 notice OK clicked', okE3.clicked === true);

// ---------- E4: notice modal on the inbox page ----------
// outlook.live.com/mail: detectStep returned done before ANY heading
// check, and the CDP/built-in driver scripts short-circuit done there
// without asking the engine. The overlay must win over done.
resetDom('outlook.live.com', '/mail/0/inbox');
heading('A quick note about your Microsoft account');
bodyText('A quick note about your Microsoft account john.thomas3506@outlook.com');
var okE4 = btn('OK');
var stepE4 = E.detectStep();
check('E4 notice on outlook.live.com/mail detected as notice (not done)', stepE4 === 'notice', { step: stepE4 });
E.fillStep(stepE4, {});
check('E4 notice OK clicked on inbox page', okE4.clicked === true);

// ---------- E5: Stay signed in? must click YES ----------
// v0.25 ordered NO (creation browser) — but NO issues a session-only
// cookie: the login dies the moment the browser closes, so Dashboard
// Open asks to sign in again (live v0.41 Edge). The per-account
// profile IS the persistent home for this login, so the session must
// persist: YES. (Reversal of the v0.25 order — flagged in the report.)
resetDom('login.live.com', '/');
heading('Stay signed in?');
bodyText('Stay signed in?');
var yesE5 = btn('Yes');
var noE5 = btn('No');
var stepE5 = E.detectStep();
check('E5 Stay signed in? detects as staysignedin', stepE5 === 'staysignedin', { step: stepE5 });
var rE5 = E.fillStep(stepE5, {});
check('E5 Stay signed in? YES is clicked (login persists)', yesE5.clicked === true && rE5.waiting === true, { yes: yesE5.clicked, no: noE5.clicked });
check('E5 Stay signed in? NO is NOT clicked', noE5.clicked === false);

// ---------- E6: regressions — plain pages still done ----------
resetDom('account.microsoft.com', '/');
heading('Welcome, Emma');
bodyText('Welcome, Emma Your Microsoft account');
check('E6 plain account home still reports done', E.detectStep() === 'done', { step: E.detectStep() });
resetDom('outlook.live.com', '/mail/0/inbox');
heading('Outlook');
bodyText('Inbox Focused Other');
check('E6 plain inbox still reports done', E.detectStep() === 'done', { step: E.detectStep() });

console.log(failures === 0 ? 'ALL PASS' : failures + ' FAILURES');
process.exit(failures === 0 ? 0 : 1);
