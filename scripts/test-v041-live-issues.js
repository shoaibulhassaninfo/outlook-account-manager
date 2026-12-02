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

// ---------- A1: DOB + country ALREADY showing, Next must click ----------
// His live state (2026-12-01 09:11 EST): DOB put ho gaya, country sahi
// khadi hai — phir bhi Next nahi gaya. Fresh engine, already-filled page.
resetDom('signup.live.com', '/');
heading('Add some details');
bodyText('Add some details Country Date of birth');
input({ 'aria-label': 'Country', value: 'United States' });
mkControl('month', MONTH_NAMES, 'May', 'Month');
mkControl('day', daysList(), '8', 'Day');
mkControl('year', yearsList(), '1990', 'Year');
var nextA1 = btn('Next', { type: 'submit' });
var a1 = driveSignup(DATA, 10);
check('A1 DOB+country showing: Next clicked within 10 ticks', a1.nextClicked === true, a1);

// ---------- A2: DOB from placeholders, full drive ----------
// Same page, controls at placeholders — the engine must drive all three
// dropdowns, fill the country input, then click Next.
resetDom('signup.live.com', '/');
heading('Add some details');
bodyText('Add some details Country Date of birth');
input({ 'aria-label': 'Country', value: '' });
mkControl('month', MONTH_NAMES, 'Month', 'Month');
mkControl('day', daysList(), 'Day', 'Day');
mkControl('year', yearsList(), 'Year', 'Year');
var nextA2 = btn('Next', { type: 'submit' });
var a2 = driveSignup(DATA, 12);
check('A2 DOB from placeholders: Next clicked within 12 ticks', a2.nextClicked === true, a2);

// ---------- A3: Fluent ComboBox month/day (filter inputs revert) ----------
// Live page shape: month/day are ComboBox filter inputs (aria-label
// matched by MONTH/DAY_SELECTORS, so the engine writes into them
// instead of driving the dropdown). Typed text reverts on blur, so
// every tick rewrites them, noteWrite() resets the pace every tick,
// and clickNext()'s pace gate never opens — DOB looks filled, Next
// never clicks. The fix routes ComboBox inputs to the custom-dropdown
// drive (a real option pick sticks, no rewrite, pace clears).
resetDom('signup.live.com', '/');
heading('Add some details');
bodyText('Add some details Country Date of birth');
input({ 'aria-label': 'Country', value: 'United States' });
mkComboInput('month', MONTH_NAMES, 'Month');
mkComboInput('day', daysList(), 'Day');
input({ 'aria-label': 'Year', value: '' });
var nextA3 = btn('Next', { type: 'submit' });
var a3 = driveSignup(DATA, 10);
check('A3 ComboBox month/day: Next clicked within 10 ticks (no per-tick rewrite stall)', a3.nextClicked === true, a3);

// ---------- A4: ComboBox country, empty — v0.43 Item 14 (Shoaib YES) ----------
// The old rule (fail LOUD, never open the dropdown) is overridden:
// the engine opens the country listbox and clicks the wanted option
// (same DOB listbox machinery), verifies the shown value, then DOB
// fills and Next clicks. The HARD boundary stands: the filter input
// is NEVER typed — the old silent stall (fillField into the input,
// value reverts on blur, Next never clicks, no failure) must not
// come back. The single dispatch on the input is the Escape close
// after the pick, not a value write — typing would dispatch input +
// change via setNativeValue on top of it.
resetDom('signup.live.com', '/');
heading('Add some details');
bodyText('Add some details Country Date of birth');
var comboCountry = mkComboInput('country', ['United States', 'Pakistan', 'United Kingdom'], 'Country');
mkControl('month', MONTH_NAMES, 'Month', 'Month');
mkControl('day', daysList(), 'Day', 'Day');
input({ 'aria-label': 'Year', value: '' });
var nextA4 = btn('Next', { type: 'submit' });
var sawCountryFailure = false;
for (var tA4 = 0; tA4 < 6; tA4++) {
  fakeNow += 2000;
  var stepA4 = E.detectStep();
  var resA4b = E.fillStep(stepA4, DATA);
  if (resA4b.dobFailure && /country/i.test(resA4b.dobFailure)) sawCountryFailure = true;
  if (resA4b.filled && E.allStepFieldsFilled(stepA4, DATA)) E.clickNext();
}
check('A4 ComboBox country empty: picked from the listbox, no failure (v0.43 Item 14)', sawCountryFailure === false && E.countryShowsWant('United States') === true, { sawFailure: sawCountryFailure });
check('A4 ComboBox country empty: Next IS clicked after pick + DOB verify', nextA4.clicked === true);
check('A4 ComboBox country empty: filter input never typed (v0.43 Item 14 boundary)', (comboCountry._dispatchCount || 0) === 1 && comboCountry._comboRevert === false, { dispatches: comboCountry._dispatchCount, revert: comboCountry._comboRevert });

// ---------- B1: notice page, OK must click ----------
resetDom('account.microsoft.com', '/');
heading('A quick note about your Microsoft account');
bodyText('A quick note about your Microsoft account john.thomas3506@outlook.com Your important things are right here Your privacy is our priority You\'re in control');
var okB1 = btn('OK');
var stepB1 = E.detectStep();
var resB1 = E.fillStep(stepB1, {});
check('B1 notice page detected as notice (not done)', stepB1 === 'notice', { step: stepB1 });
check('B1 notice OK button clicked', okB1.clicked === true, { clicked: okB1.clicked, res: resB1 });

// ---------- B2: notice heading on the account home page ----------
// Same heading over home-page content — the engine must still see the
// notice first, never report the home page as done while it shows.
resetDom('account.microsoft.com', '/');
heading('A quick note about your Microsoft account');
bodyText('Your info Welcome back john.thomas3506@outlook.com A quick note about your Microsoft account');
var okB2 = btn('OK');
var stepB2 = E.detectStep();
check('B2 notice over home content detected as notice', stepB2 === 'notice', { step: stepB2 });
E.fillStep(stepB2, {});
check('B2 notice OK clicked on home page', okB2.clicked === true);

// ---------- C1: 2FA intro page (with the step-3 recovery-code text) ----------
// The intro lists 4 steps; step 3 says "Print or write down your recovery
// code." — the old recovery check matched that + "recovery code" in the
// body and stalled forever on a page with no code to read.
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Set up two-step verification');
bodyText('Set up two-step verification Two-step verification adds an extra layer of protection to your account. 1. Download an authenticator app. 2. Scan the code. 3. Print or write down your recovery code. 4. Turn on two-step verification.');
var nextC1 = btn('Next');
var cancelC1 = btn('Cancel');
var stepC1 = E.detectTwoFactorStep();
check('C1 intro page detected as intro (not recovery)', stepC1 === 'intro', { step: stepC1 });
var rC1 = E.twoFactorStep();
check('C1 intro Next clicked', nextC1.clicked === true && !cancelC1.clicked, { action: rC1.action, step: rC1.step });

// ---------- C2: intro page without any recovery-code wording ----------
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Set up two-step verification');
bodyText('Set up two-step verification Two-step verification adds an extra layer of protection to your account.');
var nextC2 = btn('Next');
check('C2 clean intro detected as intro', E.detectTwoFactorStep() === 'intro');
var rC2 = E.twoFactorStep();
check('C2 clean intro Next clicked', nextC2.clicked === true, { action: rC2.action });

// ---------- D1: lowercase secret key on the QR page ----------
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Set up an authenticator app');
bodyText('Set up an authenticator app Secret key: abcd efgh ijkl mnop Enter this key in your authenticator app');
div('abcd efgh ijkl mnop');
check('D1 lowercase spaced key read + uppercased', E.twoFactorReadKey() === 'ABCDEFGHIJKLMNOP', { got: E.twoFactorReadKey() });
var rD1 = E.twoFactorStep();
check('D1 key step reports the key', rD1.step === 'key' && rD1.key === 'ABCDEFGHIJKLMNOP', { step: rD1.step, key: rD1.key });

// ---------- D2: lowercase dashed key ----------
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Set up an authenticator app');
bodyText('Set up an authenticator app Secret key: abcd-efgh-ijkl-mnop');
div('abcd-efgh-ijkl-mnop');
check('D2 lowercase dashed key read + uppercased', E.twoFactorReadKey() === 'ABCDEFGHIJKLMNOP', { got: E.twoFactorReadKey() });

// ---------- D3: uppercase key still works (regression guard) ----------
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Set up your authenticator app');
bodyText('Enter the secret key manually if you cannot scan the code');
div('ABCD EFGH IJKL MNOP');
check('D3 uppercase spaced key still read', E.twoFactorReadKey() === 'ABCDEFGHIJKLMNOP');

// ---------- E1: turned-on page, code in its own bold element ----------
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Two-step verification is turned on');
bodyText('Two-step verification is turned on Your new code is ABCDE-FGHIJ-KLMNO-PQRST-UVWXY Print code or write it down and keep it somewhere safe.');
makeEl('strong', 'ABCDE-FGHIJ-KLMNO-PQRST-UVWXY');
var nextE1 = btn('Next');
var stepE1 = E.detectTwoFactorStep();
check('E1 turned-on page detected as recovery', stepE1 === 'recovery', { step: stepE1 });
check('E1 recovery code read from bold element', E.twoFactorReadRecoveryCode() === 'ABCDE-FGHIJ-KLMNO-PQRST-UVWXY', { got: E.twoFactorReadRecoveryCode() });
var rE1 = E.twoFactorStep();
check('E1 recovery code reported + Next clicked', rE1.recoveryCode === 'ABCDE-FGHIJ-KLMNO-PQRST-UVWXY' && nextE1.clicked === true, { recoveryCode: rE1.recoveryCode, nextClicked: nextE1.clicked });

// ---------- E2: code inside the sentence element ----------
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Two-step verification is turned on');
bodyText('Two-step verification is turned on Your new code is ABCDE-FGHIJ-KLMNO-PQRST-UVWXY Print code');
div('Your new code is ABCDE-FGHIJ-KLMNO-PQRST-UVWXY');
var nextE2 = btn('Next');
check('E2 code read from sentence element', E.twoFactorReadRecoveryCode() === 'ABCDE-FGHIJ-KLMNO-PQRST-UVWXY');
var rE2 = E.twoFactorStep();
check('E2 recovery code reported + Next clicked', rE2.recoveryCode === 'ABCDE-FGHIJ-KLMNO-PQRST-UVWXY' && nextE2.clicked === true);

// ---------- E3: code space-separated (tolerant reader path) ----------
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Two-step verification is turned on');
bodyText('Two-step verification is turned on Your new code is ABCD3 FGH1J KLMN0 PQRST UVWX9 Print code');
div('Your new code is ABCD3 FGH1J KLMN0 PQRST UVWX9');
var nextE3 = btn('Next');
check('E3 space-separated code read via tolerant path (dash-normalised)', E.twoFactorReadRecoveryCode() === 'ABCD3-FGH1J-KLMN0-PQRST-UVWX9', { got: E.twoFactorReadRecoveryCode() });
var rE3 = E.twoFactorStep();
check('E3 recovery code reported + Next clicked', !!rE3.recoveryCode && nextE3.clicked === true, { recoveryCode: rE3.recoveryCode, nextClicked: nextE3.clicked });

// ---------- F1: Finish page clicks Finish; done page reports done ----------
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Two-step verification is turned on');
bodyText('Two-step verification is turned on for your account. Select Finish to complete setup.');
var finBtn = btn('Finish');
var stepF1 = E.detectTwoFactorStep();
check('F1 Finish page detected as finishing', stepF1 === 'finishing', { step: stepF1 });
var rF1 = E.twoFactorStep();
check('F1 Finish button clicked (not reported done)', finBtn.clicked === true && rF1.done !== true, { action: rF1.action, done: rF1.done });
resetDom('account.microsoft.com', '/security');
heading('Two-step verification is on');
bodyText('Two-step verification is on for your account');
var rF2 = E.twoFactorStep();
check('F2 done page reports done', rF2.step === 'done' && rF2.done === true, { step: rF2.step, done: rF2.done });

// ---------- H1/H2: after Finish, the account home page is 'unknown' ----------
// The C# drivers complete the wizard after 2 consecutive 'unknown'
// ticks following a clickedFinish (Item H) — the engine input for
// that counter must be a STABLE 'unknown' (not 'done', not a wizard
// step) on the account home page. Fail-before: the old 'finishing'
// no-button branch reported done=true here, so the browser closed
// before Finish was ever clicked (Item F); and the drivers had no
// post-Finish completion at all, so HasTwoFactor never set.
resetDom('account.microsoft.com', '/');
heading('Your info');
bodyText('Your info. Manage your Microsoft account. Security. Privacy. Devices.');
var stepH1 = E.detectTwoFactorStep();
check('H1 account home page after Finish detects as unknown (not done, not a wizard step)', stepH1 === 'unknown', { step: stepH1 });
var rH1 = E.twoFactorStep();
check('H1 home-page tick reports unknown, not done, no action', rH1.step === 'unknown' && rH1.done !== true && !rH1.action, { step: rH1.step, done: rH1.done, action: rH1.action });
var rH2 = E.twoFactorStep();
check('H2 second consecutive home-page tick is still unknown (the C# counter reaches 2 and completes)', rH2.step === 'unknown' && rH2.done !== true, { step: rH2.step, done: rH2.done });

console.log(failures === 0 ? 'ALL PASS' : failures + ' FAILURES');
process.exit(failures === 0 ? 0 : 1);
