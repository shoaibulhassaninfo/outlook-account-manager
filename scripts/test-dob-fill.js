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
//  17. fillStep('dob') also fills the country on a shared page.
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

// 17. fillStep('dob') also fills the country on a shared page.
resetDom('Add some details');
var cCb = mkControl('country', ['United States', 'United Kingdom', 'Canada'], 'Country');
mkControl('month', MONTH_NAMES, 'Month');
mkControl('day', daysList(), 'Day');
mkControl('year', yearsList(), 'Year');
var r17 = null;
for (var t17 = 0; t17 < 12; t17++) { r17 = E.fillStep('dob', { dob: DOB, country: 'USA' }); if (r17.filled) break; }
check('17 dob step fills the country too on a shared page', r17 && r17.filled === true && cCb.textContent === 'United States', { r: r17, c: cCb.textContent });

// 18. Fluent ComboBox input: controlShowsValue reads .value.
resetDom();
var fIn = makeEl('input', '', { type: 'text', 'aria-label': 'Month', value: 'July' });
check('18a controlShowsValue sees the WRONG month NAME in .value', E.controlShowsValue(fIn, 'month', 'May') === false);
fIn.value = 'May';
check('18b controlShowsValue accepts the RIGHT month NAME in .value', E.controlShowsValue(fIn, 'month', 'May') === true);
check('18c monthNameToNum parses names ("July" -> 7, "may" -> 5, "xx" -> 0)', E.monthNameToNum('July') === 7 && E.monthNameToNum('may') === 5 && E.monthNameToNum('xx') === 0);

if (failures > 0) { console.log('test-dob-fill FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-dob-fill OK (18 cases: native select / custom dropdown + Next gate / aria-label inputs / date input / bday input / stale-pick re-drive / wrong-value correction / no-DOB / mixed page / country+DOB page / hand-picked DOB / "Add some details" + screenshot markup / wrong month NAME correction + gate / wrong-name button re-drive / dobFailure reasons / dob fills country / ComboBox .value).');
