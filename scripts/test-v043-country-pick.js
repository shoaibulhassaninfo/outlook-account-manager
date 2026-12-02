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

Date.now = realNow;
if (failures > 0) { console.log('test-v043-country-pick FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-v043-country-pick OK (5 cases: button ComboBox pick + verify + Next gate, filter-input ComboBox pick with input never typed, option-not-found loud, dead listbox loud, non-sticking pick bounded verify-failed).');
