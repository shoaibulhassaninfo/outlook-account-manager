// DOB auto-fill engine test (v0.15, Task 12) — run: node scripts/test-dob-fill.js
// Minimal DOM stub so extension/fill-engine.js (written for a browser) loads in Node.
// The stub implements a small CSS matcher (tag + [attr="v"] / [attr*="v" i]
// / #id / .class) because the engine's selectors depend on attribute matching.
// Cases:
//   1. native <select> month/day/year -> fills + Next gate passes
//   2. custom dropdowns (Month/Day/Year buttons + listbox) -> fills over
//      several ticks; Next gate is FALSE mid-fill and TRUE once picked
//   3. three text inputs with only aria-labels (Fluent style) -> fills
//   4. single input[type=date] -> fills + gate passes
//   5. single input[autocomplete=bday] -> fills + gate passes
//   6. stale pick: custom dropdown picked, then the page re-renders the
//      control back to its placeholder -> engine re-drives instead of
//      trusting the stale pick (gate FALSE until re-picked)
//   7. native text input holding a WRONG number gets corrected
//   8. no DOB in the data -> filled=false, gate false, no crash
//   9. mixed page: month native <select>, day/year custom -> fills + gate
//  10. country + DOB on one page: fillStep('country') fills both
//  12. "Add some details" heading (v0.17, Task 1): the heading alone
//      detects the dob step, and the screenshot markup (Month/Day
//      custom dropdown buttons + Year text input) fills + gates.
//  13. month NAME in a text input naming the WRONG month ("July" for
//      a May DOB) is corrected to 5; the gate is FALSE before, TRUE after.
//  14. a custom dropdown button SHOWING the wrong month NAME ("July")
//      fails the Next gate until re-driven.
//  15. the engine re-drives that wrong-name button to the wanted month.
//  16. DOB failure reasons: control-not-found / option-not-found (with
//      what the listbox showed) / no-dob-data — surfaced on fillStep.
//  17. (v0.43, Item 14 — OVERRIDES v0.29 Item 11) fillStep('dob')
//      on a shared page with a CUSTOM country dropdown: the engine
//      OPENS the listbox and CLICKS the wanted country (DOB-style
//      pick, never typing into the filter input) — the DOB fills
//      AND the country fills, so Next proceeds. The old hand-pick
//      path is kept as the fallback (case 43c): when the listbox
//      cannot be opened or the option is not found, the reason is
//      surfaced and the user picks by hand.
//  18. Fluent ComboBox input: controlShowsValue reads .value, not
//      .textContent ("July" in the value is seen, "May" counts).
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

var E = require('../extension/fill-engine.js');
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

function tickDob(times) {
  var r = null;
  for (var i = 0; i < times; i++) { r = E.fillStep('dob', { dob: DOB }); if (r.filled) break; }
  return r;
}

// 1. Native selects.
resetDom();
var selM = mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], 'BirthMonth');
var selD = mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15], 'BirthDay');
var selY = mkSelect([1998, 2000, 2005], 'BirthYear');
var r1 = E.fillStep('dob', { dob: DOB });
check('1a native selects fill', r1 && r1.filled === true, r1);
check('1b native selects pass the Next gate', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 2. Custom dropdowns: gate FALSE mid-fill, TRUE once picked.
resetDom();
mkControl('month', MONTH_NAMES, 'Month');
mkControl('day', daysList(), 'Day');
mkControl('year', yearsList(), 'Year');
var r2a = E.fillStep('dob', { dob: DOB });
check('2a custom DOB first tick waits (dropdown opening)', r2a && r2a.waiting === true && r2a.filled !== true, r2a);
check('2b Next gate is FALSE mid-fill (nothing picked yet)', E.allStepFieldsFilled('dob', { dob: DOB }) === false);
var r2 = tickDob(9);
check('2c custom DOB fills over several ticks', r2 && r2.filled === true, r2);
check('2d custom DOB passes the Next gate once picked (was false forever pre-0.15)', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 3. Aria-label-only text inputs.
resetDom();
var inM = makeEl('input', '', { type: 'text', 'aria-label': 'Month' });
var inD = makeEl('input', '', { type: 'text', 'aria-label': 'Day' });
var inY = makeEl('input', '', { type: 'text', 'aria-label': 'Year' });
check('3a aria-label inputs are detected as the dob step', E.detectStep() === 'dob', E.detectStep());
var r3 = E.fillStep('dob', { dob: DOB });
check('3b aria-label inputs fill (month/day/year)', r3 && r3.filled === true && inM.value === '5' && inD.value === '14' && inY.value === '1998', { r: r3, m: inM.value, d: inD.value, y: inY.value });
check('3c aria-label inputs pass the Next gate', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 4. Single input[type=date].
resetDom();
var dateEl = makeEl('input', '', { type: 'date' });
var r4 = E.fillStep('dob', { dob: DOB });
check('4a input[type=date] fills', r4 && r4.filled === true && dateEl.value === DOB, { r: r4, v: dateEl.value });
check('4b input[type=date] passes the Next gate', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 5. Single input[autocomplete=bday].
resetDom();
var bdayEl = makeEl('input', '', { type: 'text', autocomplete: 'bday' });
var r5 = E.fillStep('dob', { dob: DOB });
check('5a input[autocomplete=bday] fills', r5 && r5.filled === true && bdayEl.value === DOB, { r: r5, v: bdayEl.value });
check('5b input[autocomplete=bday] passes the Next gate', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 6. Stale pick: page re-renders the controls back to placeholders.
resetDom();
var cM = mkControl('month', MONTH_NAMES, 'Month');
var cD = mkControl('day', daysList(), 'Day');
var cY = mkControl('year', yearsList(), 'Year');
var r6a = tickDob(9);
check('6a custom DOB fills first', r6a && r6a.filled === true, r6a);
check('6b gate true while the picks show', E.allStepFieldsFilled('dob', { dob: DOB }) === true);
// Simulate a re-render: the buttons are back to placeholders.
cM.textContent = 'Month'; cM.innerText = 'Month';
cD.textContent = 'Day'; cD.innerText = 'Day';
cY.textContent = 'Year'; cY.innerText = 'Year';
check('6c gate is FALSE after the re-render (stale pick not trusted)', E.allStepFieldsFilled('dob', { dob: DOB }) === false);
var r6b = tickDob(9);
check('6d engine re-drives and fills again after the re-render', r6b && r6b.filled === true, r6b);
check('6e gate true again after re-pick', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 7. Wrong number in a text input gets corrected.
resetDom();
var wM = makeEl('input', '', { type: 'text', 'aria-label': 'Month', value: '3' });
var wD = makeEl('input', '', { type: 'text', 'aria-label': 'Day', value: '14' });
var wY = makeEl('input', '', { type: 'text', 'aria-label': 'Year', value: '1998' });
var r7 = E.fillStep('dob', { dob: DOB });
check('7 wrong month number is corrected (3 -> 5)', r7 && r7.filled === true && wM.value === '5' && wD.value === '14' && wY.value === '1998', { r: r7, m: wM.value });

// 8. No DOB in the data: no fill, no crash, gate false.
resetDom();
mkControl('month', MONTH_NAMES, 'Month');
mkControl('day', daysList(), 'Day');
mkControl('year', yearsList(), 'Year');
var r8 = E.fillStep('dob', {});
check('8a no DOB -> not filled', r8 && r8.filled !== true, r8);
check('8b no DOB -> Next gate false', E.allStepFieldsFilled('dob', {}) === false);

// 9. Mixed page: month native select, day/year custom.
resetDom();
var mSel = mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], 'BirthMonth');
mkControl('day', daysList(), 'Day');
mkControl('year', yearsList(), 'Year');
var r9 = tickDob(9);
check('9a mixed month-select + day/year-custom fills', r9 && r9.filled === true, r9);
check('9b mixed page passes the Next gate', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 10. Country + DOB on one page: fillStep('country') fills both.
resetDom();
ALL.length = 0; listboxOpen = false; listboxOptions = [];
listboxEl = makeEl('div', '', { role: 'listbox', 'class': 'dropdown open' });
listboxEl._hidden = true;
listboxEl.querySelectorAll = function (sel) { return listboxOpen ? matchAll(sel, listboxOptions) : []; };
listboxEl.getBoundingClientRect = function () { return listboxOpen ? { width: 200, height: 300 } : { width: 0, height: 0 }; };
E.resetDropdownState();
makeEl('h1', 'Where are you from?');
var cSel = mkSelect(['United States', 'United Kingdom', 'Canada'], 'Country');
mkControl('month', MONTH_NAMES, 'Month');
mkControl('day', daysList(), 'Day');
mkControl('year', yearsList(), 'Year');
var r10 = null;
for (var t10 = 0; t10 < 10; t10++) { r10 = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r10.filled) break; }
check('10 country + DOB page fills both before Next', r10 && r10.filled === true && r10.fields.indexOf('date of birth') !== -1, r10);

// 11. User picked the custom DOB by hand (engine never picked).
resetDom();
var hM = mkControl('month', MONTH_NAMES, 'Month', 'Birth month');
var hD = mkControl('day', daysList(), 'Day', 'Birth day');
var hY = mkControl('year', yearsList(), 'Year', 'Birth year');
hM.textContent = 'May'; hM.innerText = 'May';
hD.textContent = '14'; hD.innerText = '14';
hY.textContent = '1998'; hY.innerText = '1998';
check('11 hand-picked custom DOB passes the Next gate (controls show the values)', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 12. "Add some details" heading + screenshot markup.
resetDom('Add some details');
check('12a "Add some details" heading alone detects the dob step', E.detectStep() === 'dob', E.detectStep());
resetDom('Add some details');
var sM = mkControl('month', MONTH_NAMES, 'Month');
var sD = mkControl('day', daysList(), 'Day');
var sY = makeEl('input', '', { type: 'text', 'aria-label': 'Year' });
check('12b screenshot markup detects the dob step', E.detectStep() === 'dob', E.detectStep());
var r12 = tickDob(9);
check('12c screenshot markup (Month/Day dropdowns + Year text) fills', r12 && r12.filled === true && sY.value === '1998', { r: r12, y: sY.value });
check('12d screenshot markup passes the Next gate', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 13. Month NAME in a text input naming the WRONG month is corrected.
resetDom();
var nM = makeEl('input', '', { type: 'text', 'aria-label': 'Month', value: 'July' });
var nD = makeEl('input', '', { type: 'text', 'aria-label': 'Day', value: '14' });
var nY = makeEl('input', '', { type: 'text', 'aria-label': 'Year', value: '1998' });
check('13a gate is FALSE while the month input shows the wrong NAME "July" for a May DOB', E.allStepFieldsFilled('dob', { dob: DOB }) === false);
var r13 = E.fillStep('dob', { dob: DOB });
check('13b wrong month NAME "July" is corrected to 5 (not left alone)', r13 && r13.filled === true && nM.value === '5', { r: r13, m: nM.value });
check('13c gate is TRUE after the correction', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 13d. The RIGHT month name stays untouched.
resetDom();
var gM = makeEl('input', '', { type: 'text', 'aria-label': 'Month', value: 'May' });
makeEl('input', '', { type: 'text', 'aria-label': 'Day', value: '14' });
makeEl('input', '', { type: 'text', 'aria-label': 'Year', value: '1998' });
var r13d = E.fillStep('dob', { dob: DOB });
check('13d right month NAME "May" is left alone', r13d && r13d.filled === true && gM.value === 'May', { r: r13d, m: gM.value });

// 14 + 15. Custom dropdown button SHOWING the wrong month NAME.
// The button keeps its aria-label ("Month") even while it shows
// "July" — that is how the engine still finds it (a button whose
// only label is its text would be unfindable once it shows a name).
resetDom();
var wMb = mkControl('month', MONTH_NAMES, 'Month', 'Month');
mkControl('day', daysList(), 'Day');
mkControl('year', yearsList(), 'Year');
wMb.textContent = 'July'; wMb.innerText = 'July';
check('14 gate is FALSE while the month button shows the wrong NAME "July"', E.allStepFieldsFilled('dob', { dob: DOB }) === false);
var r15 = tickDob(9);
check('15 engine re-drives the wrong-name button to the wanted month "May"', r15 && r15.filled === true && wMb.textContent === 'May', { r: r15, m: wMb.textContent });
check('15b gate is TRUE after the re-drive', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

// 16. DOB failure reasons (never silent).
resetDom('Add some details');
var r16a = E.fillStep('dob', { dob: DOB });
check('16a no DOB controls -> dobFailure names month control-not-found', r16a && r16a.filled !== true && typeof r16a.dobFailure === 'string' && r16a.dobFailure.indexOf('month: control-not-found') !== -1, r16a && r16a.dobFailure);
resetDom();
mkControl('month', ['January', 'February', 'March'], 'Month');
mkControl('day', daysList(), 'Day');
mkControl('year', yearsList(), 'Year');
var r16b = tickDob(9);
check('16b wanted month missing from the listbox -> dobFailure names option-not-found + what was seen', r16b && r16b.filled !== true && typeof r16b.dobFailure === 'string' && r16b.dobFailure.indexOf('option-not-found') !== -1 && r16b.dobFailure.indexOf('January') !== -1, r16b && r16b.dobFailure);
resetDom();
mkControl('month', MONTH_NAMES, 'Month');
mkControl('day', daysList(), 'Day');
mkControl('year', yearsList(), 'Year');
var r16c = E.fillStep('dob', {});
check('16c no DOB in the data -> dobFailure names no-dob-data', r16c && r16c.filled !== true && typeof r16c.dobFailure === 'string' && r16c.dobFailure.indexOf('no-dob-data') !== -1, r16c && r16c.dobFailure);

// 17. (v0.43, Item 14) dob step on a shared page with a CUSTOM
// country dropdown: the engine opens the listbox and picks the
// wanted country — the DOB fills AND the country fills, so Next
// proceeds (filled === true). No failure is surfaced on success.
resetDom('Add some details');
var cCb = mkControl('country', ['United States', 'United Kingdom', 'Canada'], 'Country');
mkControl('month', MONTH_NAMES, 'Month');
mkControl('day', daysList(), 'Day');
mkControl('year', yearsList(), 'Year');
var r17 = null;
for (var t17 = 0; t17 < 12; t17++) { r17 = E.fillStep('dob', { dob: DOB, country: 'USA' }); if (r17 && r17.filled) break; }
check('17a dob step fills the DOB on a shared page even with a custom country control', r17 && r17.fields && r17.fields.indexOf('date of birth') !== -1, r17);
check('17b custom country dropdown IS opened on the dob step and the wanted country is picked (Item 14)', cCb.clicked === true && cCb.textContent === 'United States', { clicked: cCb.clicked, shown: cCb.textContent });
check('17c country picked + DOB filled, so the flow proceeds (filled true)', r17 && r17.filled === true, r17);
check('17d no failure is surfaced once the country is picked', r17 && !r17.dobFailure, r17 && r17.dobFailure);
// The user picks the country by hand -> the flow resumes by itself
// (still the fallback when the listbox pick cannot run).
cCb.textContent = 'United States'; cCb.innerText = 'United States';
var r17b = E.fillStep('dob', { dob: DOB, country: 'USA' });
check('17e hand-picked country resumes the flow (filled + Next)', r17b && r17b.filled === true, r17b);

// 18. Fluent ComboBox input: controlShowsValue reads .value.
resetDom();
var fIn = makeEl('input', '', { type: 'text', 'aria-label': 'Month', value: 'July' });
check('18a controlShowsValue sees the WRONG month NAME in .value', E.controlShowsValue(fIn, 'month', 'May') === false);
fIn.value = 'May';
check('18b controlShowsValue accepts the RIGHT month NAME in .value', E.controlShowsValue(fIn, 'month', 'May') === true);
check('18c monthNameToNum parses names ("July" -> 7, "may" -> 5, "xx" -> 0)', E.monthNameToNum('July') === 7 && E.monthNameToNum('may') === 5 && E.monthNameToNum('xx') === 0);

// 19. SIGNUP-SEQUENCE REGRESSION GUARD (v0.25, Item 6 update (a)):
// the start order is email -> password -> name -> country -> dob ->
// CAPTCHA. The post-creation additions (notice / passkey /
// stay-signed-in / 2FA wizard, Items 7-11) run ONLY after the account
// exists — they must never fire mid-signup, and no start step may
// change order or behaviour.
var SEQ_DATA = { email: 'emmawilson05@outlook.com', password: 'Xk9#mQ2!vB7', firstName: 'Emma', lastName: 'Wilson', country: 'USA', dob: DOB, recoveryEmail: 'recovery.test@example.com' };
var seqSteps = [];
resetDom('Create account');
var seqEmail = makeEl('input', '', { type: 'email', name: 'loginfmt' });
seqSteps.push(E.detectStep());
var r19a = E.fillStep('email', SEQ_DATA);
check('19a email step detects + fills the FULL address', seqSteps[0] === 'email' && r19a && r19a.filled === true && seqEmail.value === SEQ_DATA.email, { step: seqSteps[0], r: r19a, v: seqEmail.value });
resetDom('Create a password');
var seqPass = makeEl('input', '', { type: 'password', name: 'passwd' });
seqSteps.push(E.detectStep());
var r19b = E.fillStep('password', SEQ_DATA);
check('19b password step detects + fills', seqSteps[1] === 'password' && r19b && r19b.filled === true && seqPass.value === SEQ_DATA.password, { step: seqSteps[1], r: r19b, v: seqPass.value });
resetDom('Create account');
var seqFirst = makeEl('input', '', { type: 'text', name: 'FirstName' });
var seqLast = makeEl('input', '', { type: 'text', name: 'LastName' });
seqSteps.push(E.detectStep());
var r19c = E.fillStep('name', SEQ_DATA);
check('19c name step detects + fills first/last', seqSteps[2] === 'name' && r19c && r19c.filled === true && seqFirst.value === 'Emma' && seqLast.value === 'Wilson', { step: seqSteps[2], r: r19c, f: seqFirst.value, l: seqLast.value });
resetDom('Add some details');
var seqCountry = mkSelect(['United States', 'United Kingdom', 'Canada'], 'Country');
seqSteps.push(E.detectStep());
var r19d = E.fillStep('country', SEQ_DATA);
check('19d country step detects + fills', seqSteps[3] === 'country' && r19d && r19d.filled === true && seqCountry.value === 'United States', { step: seqSteps[3], r: r19d, v: seqCountry.value });
resetDom('Add some details');
mkControl('month', MONTH_NAMES, 'Month');
mkControl('day', daysList(), 'Day');
mkControl('year', yearsList(), 'Year');
seqSteps.push(E.detectStep());
var r19e = tickDob(9);
check('19e dob step detects + fills', seqSteps[4] === 'dob' && r19e && r19e.filled === true, { step: seqSteps[4], r: r19e });
check('19f step order is exactly email,password,name,country,dob', seqSteps.join(',') === 'email,password,name,country,dob', seqSteps);
check('19g no post-creation step fires mid-signup', seqSteps.indexOf('notice') === -1 && seqSteps.indexOf('passkey') === -1 && seqSteps.indexOf('staysignedin') === -1, seqSteps);

// 20. Country will not fill -> reason surfaced AND DOB still filled
// (v0.25, Item 6): the old code returned bare on a country failure —
// no reason, DOB never attempted, the driver waited forever.
resetDom('Add some details');
mkControl('country', ['Canada', 'Mexico'], 'Country');
mkControl('month', MONTH_NAMES, 'Month');
mkControl('day', daysList(), 'Day');
mkControl('year', yearsList(), 'Year');
var r20 = null;
for (var t20 = 0; t20 < 15; t20++) { r20 = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r20.fields && r20.fields.indexOf('date of birth') !== -1) break; }
check('20a country failure surfaces a dobFailure reason (no silent stall)', r20 && typeof r20.dobFailure === 'string' && r20.dobFailure.length > 0, r20 && r20.dobFailure);
check('20b DOB still fills even though the country failed', r20 && r20.fields && r20.fields.indexOf('date of birth') !== -1, r20);
check('20c a failed country never reports filled (no Next)', r20 && r20.filled !== true, r20);

// 21. Post-creation landing: account.microsoft.com home counts as
// done (v0.25, Item 10) — the old code never fired FillFinished there.
resetDom('Microsoft account');
global.window.location.hostname = 'account.microsoft.com';
global.window.location.pathname = '/';
check('21a account home page (/) detects as done', E.detectStep() === 'done', E.detectStep());
global.window.location.pathname = '/security';
check('21b /security is NOT done (wizard page)', E.detectStep() !== 'done', E.detectStep());
global.window.location.pathname = '/proofs/EnableTfa';
check('21c /proofs/EnableTfa is NOT done (wizard page)', E.detectStep() !== 'done', E.detectStep());
global.window.location.hostname = 'signup.live.com';
global.window.location.pathname = '/';

// 22. Post-creation steps (v0.25, Items 7-9): notice OK, passkey
// Cancel, Stay-signed-in No — all automatic, none a verification.
resetDom('A quick note about your Microsoft account');
var okBtn = makeEl('button', 'OK', {});
check('22a notice step detects', E.detectStep() === 'notice', E.detectStep());
var r22a = E.fillStep('notice', {});
check('22b notice clicks OK and waits for the page to advance', r22a && r22a.waiting === true && okBtn.clicked === true, r22a);
resetDom('Create a passkey');
var cancelBtn = makeEl('button', 'Cancel', {});
check('22c passkey step detects', E.detectStep() === 'passkey', E.detectStep());
var r22c = E.fillStep('passkey', {});
check('22d passkey clicks the page-level Cancel and waits', r22c && r22c.waiting === true && cancelBtn.clicked === true, r22c);
resetDom('Create a passkey');
var r22e = E.fillStep('passkey', {});
check('22e passkey with NO page-level cancel waits without clicking anything', r22e && r22e.waiting !== true && r22e.filled !== true, r22e);
resetDom('Stay signed in?');
var yesBtn = makeEl('button', 'Yes', {});
var noBtn = makeEl('button', 'No', {});
check('22f stay-signed-in step detects', E.detectStep() === 'staysignedin', E.detectStep());
var r22f = E.fillStep('staysignedin', {});
// v0.42 (Edge live): YES, not NO — NO issues a session-only cookie, so
// the login died on browser close (live v0.41 Edge). Reversal of the
// v0.25 order; see test-post-creation-steps.js 4b.
check('22g stay-signed-in clicks Yes, never No', r22f && r22f.waiting === true && yesBtn.clicked === true && noBtn.clicked !== true, r22f);

// 23. Recovery-email fill (v0.25, Item 6 update (b)): a PROVIDED
// address is ALWAYS filled — the skip setting only decides what
// happens when NO address was given at all.
resetDom('Help protect your account');
var addBtn23 = makeEl('button', 'Add email', {});
var recField23 = null;
addBtn23._onClick = function () { recField23 = makeEl('input', '', { type: 'email', name: 'recoveryEmail' }); };
var r23a1 = E.fillStep('recovery', { recoveryEmail: 'recovery.test@example.com', skipRecovery: true });
check('23a1 skip-ON + address: first tick clicks Add email', r23a1 && r23a1.recoveryClicked === true && r23a1.waiting === true, r23a1);
var r23a2 = E.fillStep('recovery', { recoveryEmail: 'recovery.test@example.com', skipRecovery: true });
check('23a2 skip-ON + address: second tick FILLS the stored address (the v0.25 fix)', r23a2 && r23a2.filled === true && recField23 && recField23.value === 'recovery.test@example.com', { r: r23a2, v: recField23 && recField23.value });
resetDom('Help protect your account');
var skipBtn = makeEl('button', 'Skip for now', {});
var r23b = E.fillStep('recovery', { recoveryEmail: '', skipRecovery: true });
check('23b skip-ON + no address: clicks the page skip control', r23b && r23b.recoverySkipped === true && r23b.waiting === true && skipBtn.clicked === true, r23b);
resetDom('Help protect your account');
var addBtn23c = makeEl('button', 'Add email', {});
var recField23c = null;
addBtn23c._onClick = function () { recField23c = makeEl('input', '', { type: 'email', name: 'recoveryEmail' }); };
var r23c1 = E.fillStep('recovery', { recoveryEmail: '', skipRecovery: false });
check('23c1 skip-OFF + no address: first tick clicks Add email (field must appear first)', r23c1 && r23c1.recoveryClicked === true && r23c1.waiting === true, r23c1);
var r23c2 = E.fillStep('recovery', { recoveryEmail: '', skipRecovery: false });
check('23c2 skip-OFF + no address: second tick pauses for the user (never invents an address)', r23c2 && r23c2.needRecoveryEmail === true, r23c2);
resetDom('Help protect your account');
makeEl('button', 'Add email', {});
var r23d = E.fillStep('recovery', { recoveryEmail: '', skipRecovery: true });
check('23d skip-ON + no address + no skip control: pauses for a manual skip', r23d && r23d.needRecoverySkipManual === true, r23d);

// 24. PAUSE RULE table (v0.25, Item 6 update (c)): the flow pauses
// ONLY for a CAPTCHA / human check, a phone verification, or an OTP.
// Every other step is automatic.
// 25. (v0.27, Item 2) DOB page whose Day/Year inputs carry
//     inputmode="numeric": challengePresent() is '' — the DOB page
//     is NOT an OTP page — and the fill still runs.
// 26. (v0.27, Item 2) a REAL OTP page still pauses: (a) an input
//     named otp/code + "enter the code" text -> 'otp'; (b) a bare
//     inputmode="numeric" input + "we sent a code" text -> 'otp';
//     (c) a bare numeric input with NO code-sent text -> ''.
// 27. (v0.27, Item 2; REBUILT v0.34) a year input that TRUNCATES a
//     native-set value to 3 chars ("200") -> the engine retries,
//     falls back to the SYNC typed write (typeTextSync, one call),
//     and ends with the full 4-digit year; the Next gate fails
//     while the year is partial.
// 28. (v0.34) no typing chain + DOB manual fallback: the email
//     fills in ONE synchronous call, the typing API is deleted and
//     no timer calls remain in the engine; a year that can NEVER
//     be filled pauses with a dobFailure reason after 3 calls —
//     never a loop, never Next on a partial DOB.
// 29-33. (v0.35) THE SCREENSHOT LOOP (image-d409974b.png): month
//     November + day 8 picked, BOTH listboxes open, Year empty —
//     the control's raw textContent included the open listbox's
//     option texts, so the pick was never seen as done. Fix:
//     controlShownText (own display text only) + close after
//     every pick + multi-listbox search. Cases: 29 screenshot
//     model fills + lists closed + gate true; 30 select-once (each
//     dropdown opened exactly once); 31 day found in the SECOND
//     open listbox; 32 Escape closes a popup; 33 missing option
//     pauses with option-not-found, bounded re-opens.
var RULES = E.STEP_RULES;
check('24a table pins the signup start steps auto', RULES && RULES.email === 'auto' && RULES.password === 'auto' && RULES.name === 'auto' && RULES.country === 'auto' && RULES.dob === 'auto', RULES);
check('24b recovery + post-creation steps are auto', RULES.recovery === 'auto' && RULES.notice === 'auto' && RULES.passkey === 'auto' && RULES.staysignedin === 'auto' && RULES.done === 'auto', RULES);
check('24c ONLY challenge / identity / 2FA-identity / 2FA-signin pause', RULES.challenge === 'pause' && RULES.identity === 'pause' && RULES['twofactor-identity'] === 'pause' && RULES['twofactor-signin'] === 'pause', RULES);
check('24d no step is left unlisted (a new step must update the table deliberately)', Object.keys(RULES).sort().join(',') === 'challenge,country,dob,done,email,identity,name,notice,passkey,password,recovery,setup,staysignedin,twofactor-identity,twofactor-signin', Object.keys(RULES).sort().join(','));

// v0.34 (REBUILD): every write is synchronous — no chains, no timers,
// no sleep loops. The custom-dropdown state machine still advances
// one step per fillStep call (open, then pick), so the DOB cases
// tick until filled, exactly as before.
function runNewCases() {
  // 25. DOB page with inputmode="numeric" Day/Year inputs (the 0.26
  // screenshot markup): NOT an OTP page, and the fill still runs.
  resetDom('Add some details');
  mkControl('month', MONTH_NAMES, 'Month');
  var nD = makeEl('input', '', { type: 'text', 'aria-label': 'Day', inputmode: 'numeric' });
  var nY = makeEl('input', '', { type: 'text', 'aria-label': 'Year', inputmode: 'numeric' });
  check('25a DOB page with inputmode="numeric" day/year inputs is NOT a challenge', E.challengePresent() === '', E.challengePresent());
  var r25 = tickDob(9);
  check('25b DOB fill still runs on the inputmode="numeric" page', r25 && r25.filled === true && nY.value === '1998', { r: r25, y: nY.value });
  check('25c inputmode="numeric" DOB page passes the Next gate', E.allStepFieldsFilled('dob', { dob: DOB }) === true);

  // 26. A REAL OTP page still pauses.
  resetDom('Verify your identity');
  makeEl('input', '', { type: 'text', name: 'otp' });
  document.body.innerText = 'Enter the code we sent to your email';
  check('26a named otp input + "enter the code" text -> otp', E.challengePresent() === 'otp', E.challengePresent());
  resetDom('Verify your identity');
  makeEl('input', '', { type: 'text', inputmode: 'numeric' });
  document.body.innerText = 'We sent a code to your phone';
  check('26b bare inputmode="numeric" + "we sent a code" text -> otp', E.challengePresent() === 'otp', E.challengePresent());
  resetDom('Verify your identity');
  makeEl('input', '', { type: 'text', inputmode: 'numeric' });
  document.body.innerText = '';
  check('26c bare inputmode="numeric" with NO code-sent text -> no challenge (unknown step)', E.detectStep() === 'unknown' && E.challengePresent() === '', { step: E.detectStep(), ch: E.challengePresent() });
  document.body.innerText = '';

  // 27. Year input that TRUNCATES a native-set value (the 0.26
  // screenshot: year showing "200"). The mask below stores only
  // the first 3 chars of a 4-char BULK set from empty, but accepts
  // incremental (+1 char) typed appends — Microsoft's handlers
  // accept typed digits where a native-set value is truncated.
  // v0.34: the typed write is typeTextSync — the same per-char
  // native-setter write in ONE synchronous call (no chain, no
  // timers); the year lands full and the Next gate passes.
  resetDom();
  makeEl('input', '', { type: 'text', 'aria-label': 'Month', value: '5' });
  makeEl('input', '', { type: 'text', 'aria-label': 'Day', value: '14' });
  var gY = makeEl('input', '', { type: 'text', 'aria-label': 'Year', value: '200' });
  check('27a Next gate FAILS while the year is partial ("200")', E.allStepFieldsFilled('dob', { dob: DOB }) === false);
  gY.value = '1998';
  check('27b Next gate passes once the year is full ("1998")', E.allStepFieldsFilled('dob', { dob: DOB }) === true);
  resetDom('Add some details');
  mkControl('month', MONTH_NAMES, 'Month');
  mkControl('day', daysList(), 'Day');
  var maskY = makeEl('input', '', { type: 'text', 'aria-label': 'Year' });
  var storedY = '';
  Object.defineProperty(maskY, 'value', {
    get: function () { return storedY; },
    set: function (v) { v = String(v === null || v === undefined ? '' : v); storedY = (v.length === 4 && storedY.length === 0) ? v.slice(0, 3) : v; },
    configurable: true
  });
  var r27 = null;
  for (var t27 = 0; t27 < 20; t27++) {
    r27 = E.fillStep('dob', { dob: DOB });
    if (r27 && r27.filled) break;
  }
  check('27c truncated year retries + sync typed write end with the FULL 4-digit year', r27 && r27.filled === true && maskY.value === '1998' && E.allStepFieldsFilled('dob', { dob: DOB }) === true, { r: r27, y: maskY.value });

  // 28. v0.34 — the typing chain is gone, and the DOB has its
  // manual fallback: a year that can NEVER be filled pauses the
  // flow with a reason instead of looping forever.
  resetDom('Create account');
  var tEmail = makeEl('input', '', { type: 'email', name: 'loginfmt' });
  var r28a = E.fillStep('email', { email: 'emmawilson05@outlook.com' });
  check('28a email fills FULL in ONE synchronous call (no chain, no waiting)', r28a && r28a.filled === true && tEmail.value === 'emmawilson05@outlook.com' && r28a.waiting !== true, r28a);
  var fs = require('fs');
  var engineSrc = fs.readFileSync(__dirname + '/../extension/fill-engine.js', 'utf8');
  check('28b typing API deleted + no timer calls in fill-engine.js', E.setHumanTyping === undefined && E.isTypingActive === undefined && E.typeField === undefined && E.writeTextField === undefined && engineSrc.indexOf('setTimeout(') === -1 && engineSrc.indexOf('setInterval(') === -1 && engineSrc.indexOf('clearTimeout(') === -1);
  // 28c. DOB pause-on-failure: month/day are already right, the year
  // truncates EVERY write to 2 chars — after 3 calls the engine
  // stops trying, reports a dobFailure reason, and never reports
  // filled (the driver banners it and the user types the year by
  // hand — the manual fallback, never a loop, never Next on a
  // partial DOB).
  resetDom('Add some details');
  makeEl('input', '', { type: 'text', 'aria-label': 'Month', value: '5' });
  makeEl('input', '', { type: 'text', 'aria-label': 'Day', value: '14' });
  var badY = makeEl('input', '', { type: 'text', 'aria-label': 'Year' });
  var storedBad = '';
  Object.defineProperty(badY, 'value', {
    get: function () { return storedBad; },
    set: function (v) { v = String(v === null || v === undefined ? '' : v); storedBad = v.slice(0, 2); },
    configurable: true
  });
  var r28c = null;
  for (var t28c = 0; t28c < 4; t28c++) { r28c = E.fillStep('dob', { dob: DOB }); }
  check('28c unfillable year pauses with a dobFailure reason (never filled, never Next)', r28c && typeof r28c.dobFailure === 'string' && r28c.dobFailure.length > 0 && r28c.filled !== true, r28c);
  check('28d the engine stops writing after 3 calls (year still "19" — no infinite retype loop)', badY.value === '19', { y: badY.value });
  check('28e the DOB Next gate stays FALSE on the partial year', E.allStepFieldsFilled('dob', { dob: DOB }) === false);

  // 29-33. (v0.35) THE SCREENSHOT LOOP (image-d409974b.png,
  // 2026-11-30 10:06 EST): month November + day 8 picked, BOTH
  // listboxes open, Year empty, flow stuck re-opening the
  // dropdowns. Root cause (proven by reproduction): the control's
  // raw textContent included the open listbox's option texts, so
  // the pick was never seen as done; and the engine never closed
  // a listbox after picking. Fix: controlShownText (own display
  // text only) + close after every pick + multi-listbox search.
  // The stub needs real event constructors for the Escape path:
  // the engine builds KeyboardEvent/Event at call time.
  global.KeyboardEvent = function (type, init) { this.type = type; this.key = init && init.key; this.bubbles = !!(init && init.bubbles); this.cancelable = !!(init && init.cancelable); };
  global.Event = function (type, init) { this.type = type; this.bubbles = !!(init && init.bubbles); this.cancelable = !!(init && init.cancelable); };
  global.document.dispatchEvent = function (ev) {
    ALL.forEach(function (el) { try { if (el.dispatchEvent) el.dispatchEvent(ev); } catch (e) {} });
    return true;
  };

  // 29. Screenshot model: options inside the control + no close
  // on pick -> the drive finishes (month -> day -> close -> Year).
  resetDom('Add some details');
  var s29m = mkComboShot('month', MONTH_NAMES, 'Month', 'Birth month');
  var s29d = mkComboShot('day', daysList(), 'Day', 'Birth day');
  var s29y = makeEl('input', '', { type: 'text', 'aria-label': 'Year' });
  var r29 = null;
  for (var t29 = 0; t29 < 6; t29++) { r29 = E.fillStep('dob', { dob: '1998-11-08' }); if (r29 && r29.filled) break; }
  check('29a screenshot-model DOB fills (month -> day -> Year)', r29 && r29.filled === true && s29m.title() === 'November' && s29d.title() === '8' && s29y.value === '1998', { r: r29, m: s29m.title(), d: s29d.title(), y: s29y.value });
  check('29b both listboxes are CLOSED once the DOB is filled', s29m.isOpen() === false && s29d.isOpen() === false && E.findOpenListbox() === null);
  check('29c screenshot-model DOB passes the Next gate', E.allStepFieldsFilled('dob', { dob: '1998-11-08' }) === true);

  // 30. Select-once: after the 29 drive + 5 more ticks, each
  // dropdown was opened exactly ONCE — never re-opened.
  for (var t30 = 0; t30 < 5; t30++) { E.fillStep('dob', { dob: '1998-11-08' }); }
  check('30a picked dropdowns are never re-opened (1 click each = open only)', s29m.clicks() === 1 && s29d.clicks() === 1, { m: s29m.clicks(), d: s29d.clicks() });
  check('30b the DOB still reports filled + gate true after the extra ticks', E.allStepFieldsFilled('dob', { dob: '1998-11-08' }) === true);

  // 31. Multi-listbox search: both listboxes open at once, the day
  // option is found in the SECOND open box (old code searched
  // only the first and reported option-not-found).
  resetDom('Add some details');
  var p31m = mkComboPortal('month', MONTH_NAMES, 'Month', 'Birth month');
  var p31d = mkComboPortal('day', daysList(), 'Day', 'Birth day');
  var p31y = makeEl('input', '', { type: 'text', 'aria-label': 'Year' });
  E.fillStep('dob', { dob: '1998-11-08' }); // month opens
  E.fillStep('dob', { dob: '1998-11-08' }); // month picked + closed, day opens
  p31m.ctl.click(); // the page left the month listbox open too (screenshot state)
  check('31a both listboxes are open at once (screenshot state)', p31m.isOpen() === true && p31d.isOpen() === true);
  var r31 = null;
  for (var t31 = 0; t31 < 6; t31++) { r31 = E.fillStep('dob', { dob: '1998-11-08' }); if (r31 && r31.filled) break; }
  check('31b day option found in the SECOND open listbox', r31 && r31.filled === true && p31d.title() === '8' && p31y.value === '1998', { r: r31, d: p31d.title(), y: p31y.value });
  check('31c both listboxes closed once the DOB is filled', p31m.isOpen() === false && p31d.isOpen() === false && E.findOpenListbox() === null);

  // 32. Escape closes a popup: closeOpenDropdown returns true and
  // no listbox stays open.
  resetDom('Add some details');
  var p32m = mkComboPortal('month', MONTH_NAMES, 'Month', 'Birth month');
  p32m.ctl.click();
  check('32a month listbox is open before the close', p32m.isOpen() === true && E.findOpenListbox() !== null);
  var closed32 = E.closeOpenDropdown(p32m.ctl);
  check('32b closeOpenDropdown closes it (Escape path)', closed32 === true && p32m.isOpen() === false && E.findOpenListbox() === null);

  // 33. Pause-on-failure, dropdown variant: the wanted month is
  // not in the list and the listbox stays open — the engine
  // reports option-not-found (never filled, never Next) and the
  // control is only re-opened a bounded number of times.
  resetDom('Add some details');
  var p33m = mkComboPortal('month', ['January', 'February', 'March'], 'Month', 'Birth month');
  mkComboPortal('day', daysList(), 'Day', 'Birth day');
  makeEl('input', '', { type: 'text', 'aria-label': 'Year' });
  var r33 = null;
  for (var t33 = 0; t33 < 12; t33++) { r33 = E.fillStep('dob', { dob: '1998-11-08' }); }
  check('33a missing month option pauses with option-not-found (never filled, never Next)', r33 && r33.filled !== true && typeof r33.dobFailure === 'string' && r33.dobFailure.indexOf('option-not-found') !== -1 && E.allStepFieldsFilled('dob', { dob: '1998-11-08' }) === false, r33 && r33.dobFailure);
  check('33b the control is re-opened a bounded number of times (no per-tick storm)', p33m.clicks() <= 4, { clicks: p33m.clicks() });

  // 34-38. (v0.36) THE REAL-PAGE LOOP (user CONFIRMED on 0.35,
  // 11:49 EST — "behavior change nahi hua"): the live DOB page is
  // the real-page model (aria-labelledby labels, shared row
  // container, no Escape close, no pick close). The old engine
  // looped on it forever — month clicks growing every tick, the day
  // listbox never closing, the Next gate false forever (proven in
  // /tmp/repro-dob36.js: 15 ticks, monthClicks 1..15, gate false).
  // 34. Real-page model: the drive finishes in 3 ticks, both lists
  // closed, Next gate true. Each dropdown is clicked exactly TWICE
  // (open + toggle-close — Escape is ignored on the real page, so
  // there is no 1-click Escape close here).
  resetDom('Add some details');
  var r34 = mkRealRow(true);
  var res34 = null;
  for (var t34 = 0; t34 < 6; t34++) { res34 = E.fillStep('dob', { dob: '1998-11-08' }); if (res34 && res34.filled) break; }
  check('34a real-page model DOB fills (aria-labelledby + shared row, no Escape close)', res34 && res34.filled === true && r34.m.title() === 'November' && r34.d.title() === '8' && r34.y.value === '1998', { r: res34, m: r34.m.title(), d: r34.d.title(), y: r34.y.value });
  check('34b real-page model: both listboxes CLOSED once the DOB is filled', r34.m.isOpen() === false && r34.d.isOpen() === false && E.findOpenListbox() === null);
  check('34c real-page model DOB passes the Next gate', E.allStepFieldsFilled('dob', { dob: '1998-11-08' }) === true);
  check('34d real-page model: each dropdown clicked exactly twice (open + toggle-close, no re-open)', r34.m.clicks() === 2 && r34.d.clicks() === 2, { m: r34.m.clicks(), d: r34.d.clicks() });

  // 35. Select-once on the real-page model: 5 more ticks change
  // nothing — no re-open storm.
  for (var t35 = 0; t35 < 5; t35++) { E.fillStep('dob', { dob: '1998-11-08' }); }
  check('35a real-page model: picked dropdowns are never re-opened (clicks stay 2 + 2)', r34.m.clicks() === 2 && r34.d.clicks() === 2, { m: r34.m.clicks(), d: r34.d.clicks() });
  check('35b real-page model: DOB still filled + gate true after the extra ticks', E.allStepFieldsFilled('dob', { dob: '1998-11-08' }) === true);

  // 36. Verify-once + retry-once-then-pause: the day pick never
  // sticks visibly (the control keeps showing its placeholder, as
  // after a page re-render that clears the pick). The engine
  // re-drives the day ONCE, then fails with verify-failed and the
  // driver pauses — never a per-tick loop.
  resetDom('Add some details');
  var r36 = mkRealRow(false);
  var res36 = null;
  for (var t36 = 0; t36 < 10; t36++) { res36 = E.fillStep('dob', { dob: '1998-11-08' }); }
  check('36a verify-once: a pick that does not stick fails with verify-failed after ONE re-drive (never filled, never Next)', res36 && res36.filled !== true && typeof res36.dobFailure === 'string' && res36.dobFailure.indexOf('verify-failed') !== -1 && E.allStepFieldsFilled('dob', { dob: '1998-11-08' }) === false, res36 && res36.dobFailure);
  check('36b verify-once: the day control is driven a bounded number of times (no per-tick storm)', r36.d.clicks() <= 6, { clicks: r36.d.clicks() });

  // 37. Native selects still work (both variants covered): a 2004
  // year fills and passes the gate — the v0.36 year rule (year 2004
  // or earlier) is a C# generation range; the engine accepts it.
  resetDom();
  var selM37 = mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], 'BirthMonth');
  var selD37 = mkSelect([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31], 'BirthDay');
  var selY37 = mkSelect([1998, 2004], 'BirthYear');
  var r37 = E.fillStep('dob', { dob: '2004-11-08' });
  check('37a native selects fill with a 2004 year', r37 && r37.filled === true && selY37.value === '2004', { r: r37, y: selY37.value });
  check('37b native-select DOB passes the Next gate', E.allStepFieldsFilled('dob', { dob: '2004-11-08' }) === true);

  // 38. dobLog: every DOB action is logged in plain language, and
  // fillStep surfaces the same log on res.dobLog.
  resetDom('Add some details');
  mkRealRow(true);
  var res38 = null;
  for (var t38 = 0; t38 < 6; t38++) { res38 = E.fillStep('dob', { dob: '1998-11-08' }); if (res38 && res38.filled) break; }
  var log38 = E.dobLogText();
  check('38a dobLog lists every DOB action (month/day/year picked + verify)', res38 && res38.filled === true && log38.indexOf('month selected November') !== -1 && log38.indexOf('day selected 8') !== -1 && log38.indexOf('year filled 1998') !== -1 && log38.indexOf('DOB verified 1998-11-08') !== -1, log38);
  check('38b fillStep surfaces the same dobLog on res.dobLog', typeof res38.dobLog === 'string' && res38.dobLog === log38, res38 && res38.dobLog);

  // 39. v0.37 (Item 1) + v0.43 (Item 14): a custom country dropdown
  // showing a REAL country (not the wanted one — Microsoft
  // pre-selected the IP country) — the engine now OPENS the listbox
  // and picks the WANTED country instead of accepting the shown one
  // (the v0.37 any-shown-value acceptance only applies when the
  // pick cannot run). The DOB fills and Next clicks.
  resetDom('Add some details');
  var cCb39 = mkControl('country', ['United States', 'United Kingdom', 'Canada'], 'United Kingdom', 'Country');
  mkControl('month', MONTH_NAMES, 'Month');
  mkControl('day', daysList(), 'Day');
  mkControl('year', yearsList(), 'Year');
  var r39 = null;
  for (var t39 = 0; t39 < 12; t39++) { r39 = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r39 && r39.filled) break; }
  check('39a wanted country picked — DOB fills + Next gate TRUE', r39 && r39.filled === true, r39);
  check('39b the wanted country (United States) is now shown, not the pre-selected one', cCb39.textContent === 'United States', cCb39.textContent);
  check('39c custom country dropdown IS opened and the wanted option is picked', cCb39.clicked === true, { clicked: cCb39.clicked });

  // 40. v0.37 (Item 1, guard) + v0.43 (Item 14): a custom country
  // dropdown showing its placeholder is picked from the listbox —
  // the placeholder no longer blocks Next. (The hand-pick fallback
  // lives on in case 43, where a blank native select sits beside
  // the custom control.)
  resetDom('Add some details');
  mkControl('country', ['United States', 'United Kingdom', 'Canada'], 'Country/region', 'Country');
  mkControl('month', MONTH_NAMES, 'Month');
  mkControl('day', daysList(), 'Day');
  mkControl('year', yearsList(), 'Year');
  var r40 = null;
  for (var t40 = 0; t40 < 12; t40++) { r40 = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r40 && r40.filled) break; }
  check('40a placeholder country is picked from the listbox, so the flow proceeds (filled true)', r40 && r40.filled === true, r40);
  check('40b no failure is surfaced once the placeholder is picked', r40 && !r40.dobFailure, r40 && r40.dobFailure);

  // 41. v0.39 (THE live stall, 2026-11-30 16:27 EST): DOB fills,
  // year fills, the country is visibly CORRECT — but Next never
  // goes. The page carries a blank native country <select> (its
  // selected option shows "Pakistan" as TEXT with an EMPTY value)
  // beside the visible custom dropdown showing "Pakistan".
  // fillStep accepts the shown country (v0.37) but the OLD driver
  // gate read only the native .value ('') and vetoed Next forever.
  resetDom('Add some details');
  mkBlankNativeCountry([['', 'Pakistan']]);
  var cCb41 = mkControl('country', ['Pakistan', 'United States', 'United Kingdom'], 'Pakistan', 'Country');
  mkControl('month', MONTH_NAMES, 'Month');
  mkControl('day', daysList(), 'Day');
  mkControl('year', yearsList(), 'Year');
  var r41 = null;
  for (var t41 = 0; t41 < 12; t41++) { r41 = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r41 && r41.filled) break; }
  check('41a blank native (text-only value) + shown country: DOB fills + fillStep reports filled', r41 && r41.filled === true, r41);
  check('41b the shown country is the visible one (Pakistan)', r41 && r41.countryShown === 'Pakistan', r41 && r41.countryShown);
  check('41c the driver gate passes on the shown country — Next clicks', E.allStepFieldsFilled('country', { dob: DOB, country: 'USA' }) === true);
  check('41d countryShownText reads the shown text, not the empty native value', E.countryShownText() === 'Pakistan', E.countryShownText());
  check('41e the custom country dropdown is still NEVER opened', cCb41.clicked !== true, { clicked: cCb41.clicked });

  // 42. v0.39 (second hole of the same stall): the native element
  // is ENTIRELY blank (empty option, empty text) while the visible
  // custom dropdown shows the real country. The OLD countryShownText
  // early-returned the empty native value and never looked at the
  // custom control, so the v0.37 rescue never fired and the flow
  // sat stuck even though the country was right there on screen.
  resetDom('Add some details');
  mkBlankNativeCountry([['', '']]);
  var cCb42 = mkControl('country', ['Pakistan', 'United States', 'United Kingdom'], 'Pakistan', 'Country');
  mkControl('month', MONTH_NAMES, 'Month');
  mkControl('day', daysList(), 'Day');
  mkControl('year', yearsList(), 'Year');
  var r42 = null;
  for (var t42 = 0; t42 < 12; t42++) { r42 = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r42 && r42.filled) break; }
  check('42a blank native + shown custom country: DOB fills + fillStep reports filled', r42 && r42.filled === true, r42);
  check('42b countryShownText falls through to the custom control', E.countryShownText() === 'Pakistan', E.countryShownText());
  check('42c the driver gate passes — Next clicks', E.allStepFieldsFilled('country', { dob: DOB, country: 'USA' }) === true);
  check('42d the custom country dropdown is still NEVER opened', cCb42.clicked !== true, { clicked: cCb42.clicked });

  // 43. v0.39 (negative + guard): a blank native element beside a
  // custom dropdown still showing its PLACEHOLDER must still block
  // Next — never Next on an empty country. And once the user picks
  // the country by hand on the custom dropdown, the flow resumes
  // (the old countryShowsWant returned false on the blank native
  // without ever checking the custom control, so the failure guard
  // never cleared and the hand-pick stalled too).
  resetDom('Add some details');
  mkBlankNativeCountry([['', '']]);
  var cCb43 = mkControl('country', ['Pakistan', 'United States', 'United Kingdom'], 'Country/region', 'Country');
  mkControl('month', MONTH_NAMES, 'Month');
  mkControl('day', daysList(), 'Day');
  mkControl('year', yearsList(), 'Year');
  var r43 = null;
  for (var t43 = 0; t43 < 12; t43++) { r43 = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r43 && r43.filled) break; }
  check('43a placeholder country still blocks Next (filled stays false)', r43 && r43.filled !== true, r43);
  check('43b the driver gate is FALSE on the placeholder', E.allStepFieldsFilled('country', { dob: DOB, country: 'USA' }) === false);
  // The user picks the country by hand on the custom dropdown.
  cCb43.textContent = 'United States'; cCb43.innerText = 'United States';
  var r43b = null;
  for (var t43b = 0; t43b < 12; t43b++) { r43b = E.fillStep('country', { dob: DOB, country: 'USA' }); if (r43b && r43b.filled) break; }
  check('43c hand-picked country clears the failure guard and resumes (filled + Next)', r43b && r43b.filled === true && E.allStepFieldsFilled('country', { dob: DOB, country: 'USA' }) === true, r43b);
  check('43d blank native select fails first, so the custom dropdown is never reached (unchanged v0.39 shape)', cCb43.clicked !== true, { clicked: cCb43.clicked });
}

runNewCases();
if (failures > 0) { console.log('test-dob-fill FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-dob-fill OK (43 numbered cases: 24 legacy incl. native select / custom dropdown + Next gate / aria-label inputs / date input / bday input / stale-pick re-drive / wrong-value correction / no-DOB / mixed page / country+DOB page / hand-picked DOB / "Add some details" + screenshot markup / wrong month NAME correction + gate / wrong-name button re-drive / dobFailure reasons / v0.43 Item 14 (overrides v0.29 Item 11): dob step picks the country from the listbox + Next proceeds + hand-picked country resumes as fallback / ComboBox .value / signup-sequence regression guard / country-fail surfacing + DOB still fills / account-home done / notice OK + passkey Cancel + stay-signed-in Yes / recovery-email fill / pause-rule table + v0.27: inputmode="numeric" DOB is not OTP / real OTP still pauses / truncated-year retry + sync typed write / v0.34: no typing chain + DOB pause-on-failure after 3 calls / v0.35: screenshot-loop fix — controlShownText + close-after-pick + multi-listbox search + Escape close + select-once + bounded pause-on-failure / v0.36: real-page model — aria-labelledby + shared row + no Escape close + select-once + verify-once + retry-once-then-pause + native-select 2004 year + dobLog / v0.37: shown country counts + v0.43 Item 14: placeholder is picked from the listbox / v0.39: blank native country element + visible custom dropdown — gate uses the shown country, not the empty native value + placeholder still blocks + hand-picked country clears the guard / v0.42: Fluent container ComboBox value read from the filter input + notice overlay wins over done).');
