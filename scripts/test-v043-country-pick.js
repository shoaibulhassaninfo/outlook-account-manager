// v0.43 (Item 14) — country auto-pick from the ComboBox listbox.
// Run: node scripts/test-v043-country-pick.js
// His YES (2026-12-01) overrides the v0.29 rule: the engine MAY open
// the country ComboBox listbox and CLICK the wanted option, DOB-style.
// HARD BOUNDARY: NEVER type into the ComboBox filter input.
// Cases: pick succeeds (button control + filter-input control) with
// the shown value verified before Next; option missing -> loud
// option-not-found; listbox never opens -> loud dropdown-timeout;
// pick that never sticks -> bounded verify-failed (no infinite loop).
// Self-contained DOM stub adapted from scripts/test-dob-fill.js.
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

// Fake clock: the listbox drive caps at 3 tries / 15 s — advance 5 s/tick.
var fakeNow = 1700000000000;
var realNow = Date.now;
Date.now = function () { return fakeNow; };
function advance(ms) { fakeNow += ms; }

var DOB = '1998-05-14';
var DATA = { dob: DOB, country: 'USA', username: 'testuser05', email: 'testuser05@outlook.com', firstName: 'Test', lastName: 'User', password: 'TestPass123!' };

function resetTest() {
  ALL.length = 0;
  advance(60000);
  window.__oamNextAt = 0; window.__oamNextStep = '';
  document.body.innerText = ''; document.body.textContent = '';
  E.resetDropdownState();
  if (typeof E.resetDobNext === 'function') E.resetDobNext();
  // A non-country step clears the remembered country failure, exactly
  // as the next account's email step does in production.
  E.fillStep('email', {});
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

function mkDobSelects() {
  mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], 'BirthMonth');
  mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31], 'BirthDay');
  mkSelect([1998, 1999, 2000, 2004], 'BirthYear');
}

// Separate-portal listbox (Fluent Layer style): the control toggles
// the popup; an option click sets the control text but does NOT
// close the popup. `sticky=false`: the pick never sticks visibly.
function mkCountryCombo(opts, label, sticky, tag, extraAttrs) {
  var title = label;
  var boxOpen = false;
  var clicks = 0;
  var listbox = makeEl('div', '', { role: 'listbox' });
  listbox._hidden = true;
  var options = opts.map(function (o) {
    var op = makeEl('div', o, { role: 'option' });
    op._hidden = true;
    op._onClick = function () { if (sticky !== false) title = o; op._attrs['aria-selected'] = 'true'; };
    return op;
  });
  listbox.querySelectorAll = function (sel) { return boxOpen ? matchAll(sel, options) : []; };
  listbox.getBoundingClientRect = function () { return boxOpen ? { width: 200, height: 300 } : { width: 0, height: 0 }; };
  var attrs = { role: 'combobox', 'aria-haspopup': 'listbox', 'aria-label': 'Country' };
  if (extraAttrs) for (var k in extraAttrs) attrs[k] = extraAttrs[k];
  var ctl = makeEl(tag || 'button', label, attrs);
  Object.defineProperty(ctl, 'textContent', { get: function () { return sticky === false ? label : title; }, set: function (v) { title = v; }, configurable: true });
  Object.defineProperty(ctl, 'innerText', { get: function () { return sticky === false ? label : title; }, set: function (v) { title = v; }, configurable: true });
  ctl._onClick = function () {
    clicks++;
    if (boxOpen) { boxOpen = false; listbox._hidden = true; options.forEach(function (o) { o._hidden = true; }); }
    else { boxOpen = true; listbox._hidden = false; options.forEach(function (o) { o._hidden = false; }); }
  };
  ctl.dispatchEvent = function (ev) {
    if (ev && ev.type === 'keydown' && ev.key === 'Escape' && boxOpen) {
      boxOpen = false; listbox._hidden = true; options.forEach(function (o) { o._hidden = true; });
    }
    return true;
  };
  return { ctl: ctl, isOpen: function () { return boxOpen; }, title: function () { return title; }, clicks: function () { return clicks; }, options: options };
}

function driveCountry(maxTicks) {
  var r = null;
  for (var t = 0; t < (maxTicks || 8); t++) { r = E.fillStep('country', DATA); if (r && r.filled) break; advance(5000); }
  return r;
}

// --- Case 1: button ComboBox, empty value -> listbox pick -> verified -> Next.
resetTest();
makeEl('h1', 'Add some details');
var c1 = mkCountryCombo(['United States', 'United Kingdom', 'Canada'], 'Country/region');
mkDobSelects();
var r1 = driveCountry(8);
check('1a listbox pick fills the country + DOB (filled true)', r1 && r1.filled === true, r1);
check('1b the country control was opened (clicked)', c1.clicks() >= 1, c1.clicks());
check('1c the shown value is the wanted country (verified)', c1.title() === 'United States' && E.countryShowsWant('United States') === true, { title: c1.title() });
check('1d the driver gate passes (Next may click)', E.allStepFieldsFilled('country', DATA) === true);
check('1e no failure is surfaced', r1 && !r1.dobFailure, r1 && r1.dobFailure);

// --- Case 2: filter-input ComboBox -> pick works AND the input is never typed into.
resetTest();
makeEl('h1', 'Add some details');
var c2 = mkCountryCombo(['United States', 'United Kingdom', 'Canada'], 'Country/region', true, 'input', { type: 'text' });
mkDobSelects();
var filterVal = '';
var r2 = null;
for (var t2 = 0; t2 < 8; t2++) { r2 = E.fillStep('country', DATA); if (c2.ctl.value !== '') filterVal = c2.ctl.value; if (r2 && r2.filled) break; advance(5000); }
check('2a filter-input ComboBox also fills via the listbox pick', r2 && r2.filled === true, r2);
check('2b HARD BOUNDARY: the filter input was never typed into', c2.ctl.value === '' && filterVal === '', { value: c2.ctl.value });
check('2c the shown value is the wanted country', c2.title() === 'United States', c2.title());

// --- Case 3: wanted option NOT in the listbox -> loud option-not-found, never silent.
resetTest();
makeEl('h1', 'Add some details');
mkCountryCombo(['United Kingdom', 'Canada', 'Mexico'], 'Country/region');
mkDobSelects();
var r3 = driveCountry(8);
check('3a option-not-found keeps the step unfilled', r3 && r3.filled !== true, r3);
check('3b the failure names option-not-found (loud, not silent)', r3 && typeof r3.dobFailure === 'string' && r3.dobFailure.indexOf('option-not-found') !== -1, r3 && r3.dobFailure);

// --- Case 4: listbox never opens (dead control) -> loud failure, never silent.
// (pickOption's no-listbox fallback searches the document, so the
// surfaced reason is option-not-found with what WAS seen — the
// control's own text — rather than dropdown-timeout, which only
// fires when nothing option-like exists at all. Either way it is
// loud and specific, never a silent stall.)
resetTest();
makeEl('h1', 'Add some details');
var dead = makeEl('button', 'Country/region', { role: 'combobox', 'aria-haspopup': 'listbox', 'aria-label': 'Country' });
dead._onClick = function () { /* never opens */ };
mkDobSelects();
var r4 = driveCountry(8);
check('4a dead listbox keeps the step unfilled', r4 && r4.filled !== true, r4);
check('4b the failure is loud and specific (option-not-found + what was seen)', r4 && typeof r4.dobFailure === 'string' && r4.dobFailure.indexOf('option-not-found') !== -1 && r4.dobFailure.indexOf('saw:') !== -1, r4 && r4.dobFailure);

// --- Case 5: pick never sticks visibly -> bounded verify-failed (no infinite loop).
resetTest();
makeEl('h1', 'Add some details');
mkCountryCombo(['United States', 'United Kingdom', 'Canada'], 'Country/region', false);
mkDobSelects();
var r5 = driveCountry(10);
check('5a non-sticking pick keeps the step unfilled', r5 && r5.filled !== true, r5);
check('5b the failure names verify-failed (bounded re-drive, then loud)', r5 && typeof r5.dobFailure === 'string' && r5.dobFailure.indexOf('verify-failed') !== -1, r5 && r5.dobFailure);

// --- Case 6 (v0.44, Item 8 — CORRECTED per Shoaib 2026-12-02):
// Microsoft's DOB form shows the FULL country name — "United
// Kingdom", "United States" — NEVER "UK" or "US". The first alias
// reading ("UK" == "United Kingdom") was WRONG and is removed: the
// pick must click the full-name option, the control must show the
// full name, and the verify must KEEP failing on abbreviations.
// 6a: form country "UK" (the old combo value) -> want "United
// Kingdom"; listbox offers FULL names -> pick + verify pass, the
// control shows "United Kingdom".
resetTest();
makeEl('h1', 'Add some details');
DATA.country = 'UK';
var c6a = mkCountryCombo(['United States', 'United Kingdom', 'Canada'], 'Country/region');
mkDobSelects();
var r6a = driveCountry(8);
check('6a form country "UK" + full-name listbox — pick + verify PASS, control shows "United Kingdom"', r6a && r6a.filled === true && c6a.title() === 'United Kingdom', { filled: r6a && r6a.filled, title: c6a.title() });
check('6a2 the driver gate passes (Next may click)', E.allStepFieldsFilled('country', DATA) === true);
DATA.country = 'USA';
// 6b: listbox offers the abbreviation "USA" FIRST, then the full
// name — the pick must skip the abbreviation and click
// "United States" (never settle for an abbreviated option).
resetTest();
makeEl('h1', 'Add some details');
var c6b = mkCountryCombo(['USA', 'United States', 'Canada'], 'Country/region');
mkDobSelects();
var r6b = driveCountry(8);
check('6b listbox offers "USA" first — the pick clicks "United States", never the abbreviation', r6b && r6b.filled === true && c6b.title() === 'United States', { filled: r6b && r6b.filled, title: c6b.title() });
// 6c: want "United Kingdom" but the listbox has NO full-name UK
// option — the pick must NEVER click a wrong country; step stays
// unfilled, loud.
resetTest();
makeEl('h1', 'Add some details');
DATA.country = 'UK';
var c6c = mkCountryCombo(['United States', 'USA', 'Canada'], 'Country/region');
mkDobSelects();
var r6c = driveCountry(8);
check('6c no full-name UK in the listbox — the pick never picks the wrong country', c6c.title() === 'Country/region', c6c.title());
check('6c2 the step stays unfilled with option-not-found (loud, not silent)', r6c && r6c.filled !== true && typeof r6c.dobFailure === 'string' && r6c.dobFailure.indexOf('option-not-found') !== -1, r6c && r6c.dobFailure);
DATA.country = 'USA';
// 6d: control already shows "UK", want "United Kingdom" — the strict
// verify must FAIL (the abbreviation is wrong, never accepted).
resetTest();
makeEl('h1', 'Add some details');
var c6d = mkCountryCombo(['United States', 'UK', 'Canada'], 'UK');
mkDobSelects();
check('6d control already shows "UK", want "United Kingdom" — verify FAILS on the abbreviation', E.countryShowsWant('United Kingdom') === false);
// 6d2: same listbox, control EMPTY — the pick must refuse the "UK"
// option (loud option-not-found) instead of clicking it.
resetTest();
makeEl('h1', 'Add some details');
DATA.country = 'UK';
var c6d2 = mkCountryCombo(['United States', 'UK', 'Canada'], 'Country/region');
mkDobSelects();
var r6d2 = driveCountry(8);
check('6d2 the pick refuses the "UK" option — loud option-not-found, control untouched', r6d2 && r6d2.filled !== true && typeof r6d2.dobFailure === 'string' && r6d2.dobFailure.indexOf('option-not-found') !== -1 && c6d2.title() === 'Country/region', { filled: r6d2 && r6d2.filled, dobFailure: r6d2 && r6d2.dobFailure, title: c6d2.title() });
DATA.country = 'USA';
// 6e: (Item 8c) the control holds a HIDDEN input with the code "UK"
// plus the VISIBLE filter input showing "United Kingdom" — the reader
// must return what the user sees, never the hidden code. (In this
// stub a type=hidden input still has layout size, so only the type
// guard is exercised here; the isVisible guard covers display:none
// inputs in the real browser.)
resetTest();
makeEl('h1', 'Add some details');
var c6eCtl = makeEl('div', '', { role: 'combobox', 'aria-haspopup': 'listbox', 'aria-label': 'Country' });
var c6eHidden = makeEl('input', '', { type: 'hidden' });
c6eHidden.value = 'UK';
var c6eVis = makeEl('input', '', { type: 'text', 'aria-label': 'Country' });
c6eVis.value = 'United Kingdom';
c6eCtl._children = [c6eHidden, c6eVis];
mkDobSelects();
check('6e hidden code input + visible full-name input — the reader returns the visible full name', E.controlShownText(c6eCtl) === 'United Kingdom', E.controlShownText(c6eCtl));
check('6e2 the verify passes on the visible full name (not the hidden code)', E.countryShowsWant('United Kingdom') === true);
// 6f: native SELECT — the control shows the option TEXT.
// Good: value "GB", text "United Kingdom" -> pick + verify pass.
// Trap: value "United Kingdom", text "UK" -> the display is "UK",
// so the verify must FAIL even though the value matches.
resetTest();
makeEl('h1', 'Add some details');
var s6f = makeEl('select', '', { name: 'BirthCountry' });
s6f.options = [{ value: 'GB', text: 'United Kingdom' }, { value: 'US', text: 'United States' }];
s6f.selectedIndex = -1;
mkDobSelects();
DATA.country = 'GB';
var r6f = driveCountry(8);
check('6f native select (value GB, text "United Kingdom") — pick + verify PASS', r6f && r6f.filled === true && s6f.selectedIndex === 0 && E.countryShowsWant('United Kingdom') === true && E.controlShownText(s6f) === 'United Kingdom', { filled: r6f && r6f.filled, idx: s6f.selectedIndex });
DATA.country = 'USA';
resetTest();
makeEl('h1', 'Add some details');
var s6fT = makeEl('select', '', { name: 'BirthCountry' });
s6fT.options = [{ value: 'United Kingdom', text: 'UK' }, { value: 'United States', text: 'USA' }];
s6fT.selectedIndex = 0;
mkDobSelects();
check('6f2 trap select (value "United Kingdom", text "UK") — the reader reports the display "UK"', E.controlShownText(s6fT) === 'UK', E.controlShownText(s6fT));
check('6f3 trap select — the verify FAILS on the abbreviated display', E.countryShowsWant('United Kingdom') === false);

Date.now = realNow;
if (failures > 0) { console.log('test-v043-country-pick FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-v043-country-pick OK (6 cases: button ComboBox pick + verify + Next gate, filter-input ComboBox pick with input never typed, option-not-found loud, dead listbox loud, non-sticking pick bounded verify-failed, v0.44 full-name country: form "UK" expands to "United Kingdom", abbreviation never picked, verify fails on "UK", hidden code input ignored, native select judged by its displayed text).');
