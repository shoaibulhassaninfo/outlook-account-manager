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
// v0.34 (REBUILD): every write is synchronous — the 28 cases below
// assert the sync fill paths (one fillStep call -> filled, or a
// per-call state machine for custom dropdowns).
var failures = 0;
function check(name, cond, extra) {
  if (cond) { console.log('PASS: ' + name); }
  else { failures++; console.log('FAIL: ' + name + (extra !== undefined ? ' — ' + JSON.stringify(extra) : '')); }
}

var DOB = '1998-05-14';
var MONTH_NAMES = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

function resetDom(heading) {
  ALL.length = 0; listboxOpen = false; listboxOptions = [];
  listboxEl = makeEl('div', '', { role: 'listbox', 'class': 'dropdown open' });
  listboxEl._hidden = true;
  listboxEl.querySelectorAll = function (sel) { return listboxOpen ? matchAll(sel, listboxOptions) : []; };
  listboxEl.getBoundingClientRect = function () { return listboxOpen ? { width: 200, height: 300 } : { width: 0, height: 0 }; };
  E.resetDropdownState();
  makeEl('h1', heading || 'When were you born?');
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

// v0.35 (screenshot model, image-d409974b.png): a Fluent-style
// dropdown whose options live INSIDE the combobox element — the
// control's raw textContent includes every option text while the
// listbox is open — and whose option click selects + ticks but does
// NOT close the popup. The control toggles its popup on click
// (real Fluent behaviour) and closes it on Escape.
function mkComboShot(kind, opts, label, ariaLabel) {
  var title = label;
  var boxOpen = false;
  var clicks = 0;
  var listbox = makeEl('div', '', { role: 'listbox' });
  listbox._hidden = true;
  var options = opts.map(function (o) {
    var op = makeEl('div', o, { role: 'option' });
    op._hidden = true;
    op._onClick = function () { title = o; op._attrs['aria-selected'] = 'true'; };
    return op;
  });
  listbox.querySelectorAll = function (sel) { return boxOpen ? matchAll(sel, options) : []; };
  listbox.getBoundingClientRect = function () { return boxOpen ? { width: 200, height: 300 } : { width: 0, height: 0 }; };
  var ctl = makeEl('div', '', { role: 'combobox', 'aria-haspopup': 'listbox', 'aria-label': ariaLabel });
  Object.defineProperty(ctl, 'textContent', { get: function () { return title + ' ' + opts.join(' '); }, configurable: true });
  Object.defineProperty(ctl, 'innerText', { get: function () { return title + ' ' + opts.join(' '); }, configurable: true });
  var titleNode = { nodeType: 3 };
  Object.defineProperty(titleNode, 'textContent', { get: function () { return title; }, configurable: true });
  Object.defineProperty(ctl, 'childNodes', { get: function () { return [titleNode, listbox]; }, configurable: true });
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
  return { ctl: ctl, isOpen: function () { return boxOpen; }, title: function () { return title; }, clicks: function () { return clicks; } };
}

// v0.35: separate-portal listboxes (Fluent Layer style) — the
// control's text is clean, but an option click does NOT close the
// popup and opening one does NOT close the other, so two listboxes
// can stand open at once (the v0.34 screenshot state).
function mkComboPortal(kind, opts, label, ariaLabel) {
  var title = label;
  var boxOpen = false;
  var clicks = 0;
  var listbox = makeEl('div', '', { role: 'listbox' });
  listbox._hidden = true;
  var options = opts.map(function (o) {
    var op = makeEl('div', o, { role: 'option' });
    op._hidden = true;
    op._onClick = function () { title = o; op._attrs['aria-selected'] = 'true'; };
    return op;
  });
  listbox.querySelectorAll = function (sel) { return boxOpen ? matchAll(sel, options) : []; };
  listbox.getBoundingClientRect = function () { return boxOpen ? { width: 200, height: 300 } : { width: 0, height: 0 }; };
  var ctl = makeEl('button', label, { role: 'combobox', 'aria-haspopup': 'listbox', 'aria-label': ariaLabel });
  Object.defineProperty(ctl, 'textContent', { get: function () { return title; }, set: function (v) { title = v; }, configurable: true });
  Object.defineProperty(ctl, 'innerText', { get: function () { return title; }, set: function (v) { title = v; }, configurable: true });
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
  return { ctl: ctl, isOpen: function () { return boxOpen; }, title: function () { return title; }, clicks: function () { return clicks; } };
}

// v0.36: the REAL-PAGE model (user CONFIRMED on 0.35, 11:49 EST —
// the v0.35 fix passed its tests and failed live, because neither
// stub model covered this shape): Fluent DOB buttons with NO
// aria-label — the label is a separate <label> referenced by
// aria-labelledby; Month/Day/Year labels + controls share ONE row
// container; an option click does NOT close the popup; a synthetic
// Escape does NOT close it either (only a toggle-click closes).
function mkComboReal(opts, labelText, labelId, sticky) {
  var title = labelText;
  var boxOpen = false;
  var clicks = 0;
  var listbox = makeEl('div', '', { role: 'listbox' });
  listbox._hidden = true;
  var options = opts.map(function (o) {
    var op = makeEl('div', o, { role: 'option' });
    op._hidden = true;
    op._onClick = function () { title = o; op._attrs['aria-selected'] = 'true'; /* pick does NOT close */ };
    return op;
  });
  listbox.querySelectorAll = function (sel) { return boxOpen ? matchAll(sel, options) : []; };
  listbox.getBoundingClientRect = function () { return boxOpen ? { width: 200, height: 300 } : { width: 0, height: 0 }; };
  var ctl = makeEl('button', labelText, { role: 'combobox', 'aria-haspopup': 'listbox', 'aria-labelledby': labelId });
  // sticky=false: the pick never sticks visibly (the control keeps
  // showing its placeholder) — the verify-failed / bounded-retry case.
  Object.defineProperty(ctl, 'textContent', { get: function () { return sticky === false ? labelText : title; }, set: function (v) { title = v; }, configurable: true });
  Object.defineProperty(ctl, 'innerText', { get: function () { return sticky === false ? labelText : title; }, set: function (v) { title = v; }, configurable: true });
  ctl._onClick = function () {
    clicks++;
    if (boxOpen) { boxOpen = false; listbox._hidden = true; options.forEach(function (o) { o._hidden = true; }); }
    else { boxOpen = true; listbox._hidden = false; options.forEach(function (o) { o._hidden = false; }); }
  };
  // A synthetic Escape is ignored entirely on the real page.
  ctl.dispatchEvent = function (ev) { return true; };
  return { ctl: ctl, isOpen: function () { return boxOpen; }, title: function () { return title; }, clicks: function () { return clicks; } };
}

// The shared row container: labels + controls all parented to ONE
// div, labels preceding their control (the live page's layout).
function mkRealRow(stickyDay) {
  var row = makeEl('div', '', {});
  var lblM = makeEl('label', 'Month', { id: 'lbl-month' });
  var m = mkComboReal(MONTH_NAMES, 'Month', 'lbl-month', true);
  var lblD = makeEl('label', 'Day', { id: 'lbl-day' });
  var d = mkComboReal(daysList(), 'Day', 'lbl-day', stickyDay !== false);
  var lblY = makeEl('label', 'Year', { id: 'lbl-year' });
  var y = makeEl('input', '', { type: 'text', 'aria-label': 'Year' });
  row._children = [lblM, m.ctl, lblD, d.ctl, lblY, y];
  [lblM, m.ctl, lblD, d.ctl, lblY, y].forEach(function (el) { el.parentElement = row; });
  return { row: row, m: m, d: d, y: y };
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

// v0.39 (live stall, 2026-11-30 16:27 EST): the real page carries a
// blank NATIVE country element beside the VISIBLE custom dropdown —
// a <select> whose selected option shows a country as TEXT but
// carries an EMPTY value (or is empty altogether), so it can never
// be set to the wanted country. The engine must read the SHOWN
// text (native or custom), never trust the native .value alone.
// pairs: [[value, text], ...] for the native options.
function mkBlankNativeCountry(pairs) {
  var s = makeEl('select', '', {});
  s.name = 'Country';
  s.options = pairs.map(function (p) { return { value: p[0], text: p[1] }; });
  s._v = '';
  Object.defineProperty(s, 'value', {
    get: function () { if (this.selectedIndex >= 0 && this.options[this.selectedIndex]) return this.options[this.selectedIndex].value; return this._v || ''; },
    set: function (v) { this._v = v; }, configurable: true
  });
  s.selectedIndex = 0;
  return s;
}

function daysList() { var a = []; for (var d = 1; d <= 31; d++) a.push(String(d)); return a; }
function yearsList() { var a = []; for (var y = 1990; y <= 2008; y++) a.push(String(y)); return a; }


function dobVal() { return (typeof E.dobPageValue === 'function') ? E.dobPageValue() : '<missing>'; }

function tickDob(times) {
  var r = null;
  for (var i = 0; i < times; i++) { r = E.fillStep('dob', { dob: DOB }); if (r.filled) break; }
  return r;
}

// 1. Empty custom dropdowns: needDob, nothing filled, nothing clicked.
resetDom();
var m1 = mkControl('month', MONTH_NAMES, 'Month', 'Month');
var d1 = mkControl('day', daysList(), 'Day', 'Day');
var y1 = mkControl('year', yearsList(), 'Year', 'Year');
var r1 = E.fillStep('dob', { dob: DOB });
check('1a empty DOB page reports needDob', r1 && r1.needDob === true, r1);
check('1b empty DOB page is NOT filled', r1 && r1.filled !== true, r1);
check('1c empty DOB page reports no typed DOB', r1 && (r1.dobTyped || '') === '', r1);
check('1d engine never clicks Next on a DOB page', !(r1 && r1.clickedNext), r1);
check('1e engine did NOT write into the empty fields (placeholders stay)', m1.textContent === 'Month' && d1.textContent === 'Day' && y1.textContent === 'Year', { m: m1.textContent, d: d1.textContent, y: y1.textContent });
check('1f dobPageValue is empty on an empty page', dobVal() === '');
check('1g Next gate is FALSE on an empty DOB page', E.allStepFieldsFilled('dob', { dob: DOB }) === false);

// 2. The user picks the DOB by hand on the custom dropdowns.
resetDom();
var m2 = mkControl('month', MONTH_NAMES, 'Month', 'Month');
var d2 = mkControl('day', daysList(), 'Day', 'Day');
var y2 = mkControl('year', yearsList(), 'Year', 'Year');
m2.textContent = 'May'; m2.innerText = 'May';
d2.textContent = '14'; d2.innerText = '14';
y2.textContent = '1998'; y2.innerText = '1998';
var r2 = E.fillStep('dob', { dob: DOB });
check('2a hand-picked DOB reports dobManualFilled', r2 && r2.dobManualFilled === true, r2);
check('2b hand-picked DOB is reported as yyyy-MM-dd', r2 && r2.dobTyped === '1998-05-14', r2);
check('2c hand-picked DOB is STILL not filled (engine never clicks Next here)', r2 && r2.filled !== true, r2);
check('2d dobPageValue reads the hand-picked custom dropdowns', dobVal() === '1998-05-14');
check('2e Next gate is TRUE once the user typed a valid DOB', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 3. input[type=date] with a value the user typed.
resetDom();
var dt3 = makeEl('input', '', { type: 'date', value: '1995-05-17', 'aria-label': 'Date of birth' });
var r3 = E.fillStep('dob', { dob: DOB });
check('3a date input reports dobManualFilled', r3 && r3.dobManualFilled === true, r3);
check('3b date input DOB is reported verbatim', r3 && r3.dobTyped === '1995-05-17', r3);
check('3c date input page is STILL not filled', r3 && r3.filled !== true, r3);
check('3d dobPageValue reads the date input', dobVal() === '1995-05-17');

// 4. input[type=date] empty: needDob.
resetDom();
makeEl('input', '', { type: 'date', value: '', 'aria-label': 'Date of birth' });
var r4 = E.fillStep('dob', { dob: DOB });
check('4a empty date input reports needDob', r4 && r4.needDob === true, r4);
check('4b dobPageValue is empty on an empty date input', dobVal() === '');

// 5. Single MM/DD/YYYY text input (autocomplete=bday).
resetDom();
makeEl('input', '', { type: 'text', autocomplete: 'bday', value: '05/14/1998', 'aria-label': 'Date of birth' });
var r5 = E.fillStep('dob', { dob: DOB });
check('5a MM/DD/YYYY input reports dobManualFilled', r5 && r5.dobManualFilled === true, r5);
check('5b MM/DD/YYYY input normalises to yyyy-MM-dd', r5 && r5.dobTyped === '1998-05-14', r5);
check('5c dobPageValue normalises MM/DD/YYYY', dobVal() === '1998-05-14');

// 6. Native month/day/year selects, hand-picked by the user.
resetDom();
var selM6 = mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], 'BirthMonth');
var selD6 = mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15], 'BirthDay');
var selY6 = mkSelect([1998, 2000, 2005], 'BirthYear');
selM6.selectedIndex = 4; selD6.selectedIndex = 13; selY6.selectedIndex = 0;
var r6 = E.fillStep('dob', { dob: DOB });
check('6a hand-picked native selects report dobManualFilled', r6 && r6.dobManualFilled === true, r6);
check('6b hand-picked native selects report the typed DOB', r6 && r6.dobTyped === '1998-05-14', r6);
check('6c dobPageValue reads native selects', dobVal() === '1998-05-14');

// 7. No DOB in the data at all: still needDob, no crash (data.dob is
// irrelevant now — the gate is the PAGE, not the data).
resetDom();
mkControl('month', MONTH_NAMES, 'Month', 'Month');
mkControl('day', daysList(), 'Day', 'Day');
mkControl('year', yearsList(), 'Year', 'Year');
var r7 = E.fillStep('dob', {});
check('7a no data.dob: needDob, no crash', r7 && r7.needDob === true, r7);
check('7b no data.dob: gate is FALSE on the empty page', E.allStepFieldsFilled('dob', {}) === false);

// 8. Partial DOB (only the month picked): still needDob.
resetDom();
var m8 = mkControl('month', MONTH_NAMES, 'Month', 'Month');
mkControl('day', daysList(), 'Day', 'Day');
mkControl('year', yearsList(), 'Year', 'Year');
m8.textContent = 'May'; m8.innerText = 'May';
var r8 = E.fillStep('dob', { dob: DOB });
check('8a partial DOB reports needDob', r8 && r8.needDob === true, r8);
check('8b dobPageValue is empty on a partial DOB', dobVal() === '');

// 9. Invalid DOB (year text that is not a year): still needDob.
resetDom();
var m9 = mkControl('month', MONTH_NAMES, 'Month', 'Month');
var d9 = mkControl('day', daysList(), 'Day', 'Day');
var y9 = makeEl('input', '', { type: 'text', 'aria-label': 'Year', value: 'abcd' });
m9.textContent = 'May'; m9.innerText = 'May';
d9.textContent = '14'; d9.innerText = '14';
var r9 = E.fillStep('dob', { dob: DOB });
check('9a invalid year reports needDob', r9 && r9.needDob === true, r9);
check('9b dobPageValue is empty on an invalid year', dobVal() === '');

// 10. Country + DOB on one page: the country still fills, the DOB is
// never written, needDob is reported while it is empty.
resetDom('Add some details');
var cCb10 = mkControl('country', ['Pakistan', 'United States', 'United Kingdom'], 'Country/region', 'Country');
var m10 = mkControl('month', MONTH_NAMES, 'Month', 'Month');
var d10 = mkControl('day', daysList(), 'Day', 'Day');
var y10 = mkControl('year', yearsList(), 'Year', 'Year');
var r10 = null;
for (var t10 = 0; t10 < 12; t10++) { r10 = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r10 && r10.needDob) break; }
check('10a shared page reports needDob while the DOB is empty', r10 && r10.needDob === true, r10);
check('10b shared page: the DOB fields were NOT written', m10.textContent === 'Month' && d10.textContent === 'Day' && y10.textContent === 'Year', { m: m10.textContent, d: d10.textContent, y: y10.textContent });
check('10c shared page: the country DID fill', r10 && cCb10.textContent === 'United States', { country: cCb10.textContent });

// 11. Same shared page, DOB typed by hand: country filled + typed DOB
// reported (the driver clicks Next only then — pinned in
// test-v050-manual-dob.js via the needDob early return).
resetDom('Add some details');
var cCb11 = mkControl('country', ['Pakistan', 'United States', 'United Kingdom'], 'Country/region', 'Country');
var m11 = mkControl('month', MONTH_NAMES, 'Month', 'Month');
var d11 = mkControl('day', daysList(), 'Day', 'Day');
var y11 = mkControl('year', yearsList(), 'Year', 'Year');
m11.textContent = 'May'; m11.innerText = 'May';
d11.textContent = '14'; d11.innerText = '14';
y11.textContent = '1998'; y11.innerText = '1998';
var r11 = null;
for (var t11 = 0; t11 < 12; t11++) { r11 = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r11 && r11.dobManualFilled) break; }
check('11a shared page with typed DOB reports dobManualFilled', r11 && r11.dobManualFilled === true, r11);
check('11b shared page with typed DOB reports the typed DOB', r11 && r11.dobTyped === '1998-05-14', r11);
check('11c shared page with typed DOB: the country DID fill', r11 && cCb11.textContent === 'United States', { country: cCb11.textContent });

// 12. detectStep still detects the DOB step (heading + fields).
resetDom('When were you born?');
mkControl('month', MONTH_NAMES, 'Month', 'Month');
check('12a detectStep returns dob on the DOB page', E.detectStep() === 'dob', E.detectStep());

// 13. The deleted auto-fill symbols are gone from the exports.
check('13a fillDobFields is gone', typeof E.fillDobFields === 'undefined');
check('13b dobNextStuck is gone', typeof E.dobNextStuck === 'undefined');
check('13c dobNextAttempts is gone', typeof E.dobNextAttempts === 'undefined');
check('13d resetDobNext is gone', typeof E.resetDobNext === 'undefined');
check('13e dobPageValue is exported', typeof E.dobPageValue === 'function');
check('13f dobFilledOnPage is exported', typeof E.dobFilledOnPage === 'function');

// 14. A DOB the user typed that DIFFERS from data.dob still counts —
// the gate is "any valid DOB the user typed", never data.dob.
resetDom();
var m14 = mkControl('month', MONTH_NAMES, 'Month', 'Month');
var d14 = mkControl('day', daysList(), 'Day', 'Day');
var y14 = mkControl('year', yearsList(), 'Year', 'Year');
m14.textContent = 'January'; m14.innerText = 'January';
d14.textContent = '3'; d14.innerText = '3';
y14.textContent = '1990'; y14.innerText = '1990';
check('14a a different typed DOB still passes the gate', E.allStepFieldsFilled('dob', { dob: DOB }) === true);
check('14b the different typed DOB is reported as typed', dobVal() === '1990-01-03');

// 15. Blank native country element beside a visible custom dropdown
// (v0.39 live stall): the blank native fails first, so the custom
// dropdown is never opened by the engine — but the placeholder still
// blocks Next, and a hand-picked country clears the failure guard.
resetDom('Add some details');
mkBlankNativeCountry([['', '']]);
var cCb15 = mkControl('country', ['Pakistan', 'United States', 'United Kingdom'], 'Country/region', 'Country');
mkControl('month', MONTH_NAMES, 'Month', 'Month');
mkControl('day', daysList(), 'Day', 'Day');
mkControl('year', yearsList(), 'Year', 'Year');
var r15 = null;
for (var t15 = 0; t15 < 12; t15++) { r15 = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r15 && r15.needDob) break; }
check('15a blank native + placeholder custom country blocks Next (filled stays false)', r15 && r15.filled !== true, r15);
check('15b blank native select fails first, so the custom dropdown is never reached', cCb15.clicked !== true, { clicked: cCb15.clicked });
check('15c blank native + placeholder still reports needDob', r15 && r15.needDob === true, r15);
// The user picks the country by hand on the custom dropdown.
cCb15.textContent = 'United States'; cCb15.innerText = 'United States';
var r15b = null;
for (var t15b = 0; t15b < 12; t15b++) { r15b = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r15b && r15b.filled) break; }
check('15d hand-picked country clears the failure guard and resumes (filled + needDob)', r15b && r15b.filled === true && r15b.needDob === true, r15b);

// 16. The DOB page is NOT an OTP page (v0.27): Day/Year inputs carry
// inputmode="numeric" — a bare numeric input never reports 'otp' on
// its own. OTP needs a corroborating name or code-sent page text.
resetDom('When were you born?');
makeEl('input', '', { type: 'text', 'aria-label': 'Day', inputmode: 'numeric', value: '' });
makeEl('input', '', { type: 'text', 'aria-label': 'Year', inputmode: 'numeric', value: '' });
check('16a inputmode="numeric" day/year inputs is NOT a challenge', E.detectStep() === 'dob', E.detectStep());
check('16b bare inputmode="numeric" reports no challenge', !E.challengePresent(), E.challengePresent());
resetDom('Verify your identity');
document.body.innerText = 'We sent a code to your email';
document.body.textContent = 'We sent a code to your email';
makeEl('input', '', { type: 'text', name: 'otp', 'aria-label': 'Enter the code' });
check('16c bare inputmode="numeric" + "we sent a code" IS a challenge', !!E.challengePresent(), E.challengePresent());

if (failures > 0) { console.log('test-dob-fill FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-dob-fill OK (v0.50 MANUAL DOB: 16 numbered cases — needDob on empty pages, dobManualFilled + dobTyped on hand-typed pages, engine never writes the DOB or clicks Next on a DOB page, dobPageValue readers, shared country+DOB page, detectStep, deleted auto-fill exports gone, gate is any valid typed DOB).');
