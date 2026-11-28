// Recovery-email skip engine test (v0.14, Task 4; extended v0.15, Task 13)
// Run: node scripts/test-skip-recovery.js
// Minimal DOM stub so extension/fill-engine.js (written for a browser) loads in Node.
// The stub implements a small CSS matcher (tag + [attr="v"] / [attr*="v" i]
// / #id / .class) because the engine's selectors depend on attribute matching.
// Cases:
//   1. skip ON + "Skip for now" button  -> skip control clicked, recoverySkipped, NO "Add email" click, NO fill
//   2. skip ON + "I'll do this later" link (aria-label) -> clicked
//   3. skip ON + only "Add email" button -> needRecoverySkipManual, "Add email" NOT clicked, nothing filled
//   4. skip ON + no controls at all -> needRecoverySkipManual
//   5. skip ON + user already typed an address -> filled, Next proceeds, no skip click
//   6. skip ON + skip clicked three times, still on the step -> 4th call pauses (no infinite clicking)
//      [v0.15: cap is 3, was 2 — a slow redirect after the click no longer false-pauses]
//   7. skip OFF + stored email + field -> old behaviour: field filled
//   8. skip OFF + "Add email" + no field yet -> old behaviour: "Add email" clicked, waiting
//   9. skip OFF + no stored email -> old behaviour: needRecoveryEmail (never invent an address)
//  10. v0.15 (Task 13): heading "Add a recovery email" -> step 'recovery' (was 'email')
//  11. v0.15 (Task 13): heading "Help us secure your account" -> step 'recovery' (was 'unknown')
//  12. v0.15 (Task 13): heading "Keep your account secure" -> step 'recovery' (was 'unknown')
//  13. v0.15 (Task 13): "Add a recovery email" page WITH a visible email field -> step
//      'recovery', NOT 'email' (the username must never be filled into the recovery field)
//  14. v0.15 (Task 13): more skip labels are found + clicked — "Remind me later",
//      "I'll add it later", "Continue without adding", "No thanks", "Add later",
//      and a bare X (aria-label "Close" / text "×")
//  15. v0.15 (Task 13): "Skip to main content" is a NAV link, NOT a skip control —
//      never clicked; the step pauses instead
//  16. v0.15 (Task 13): "Add email" alone is never mistaken for a skip control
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
// Leaving the recovery step resets the engine's skip-click counter.
function resetSkipState() { E.fillStep('email', { username: 'testuser' }); }

function setup(btns, ins, heads) {
  // Elements are created BEFORE setup() is called (like the old test),
  // so clear the pool and re-register exactly the elements this case uses.
  ALL.length = 0;
  (heads || ["Let's protect your account"]).forEach(function (h) { makeEl('h1', h); });
  (btns || []).forEach(function (b) { ALL.push(b); });
  (ins || []).forEach(function (i) { ALL.push(i); });
  global.document.body = { innerText: (heads || ["Let's protect your account"]).join(' '), textContent: (heads || ["Let's protect your account"]).join(' ') };
  resetSkipState();
}

var skipBtn, addBtn, laterLink, recField;

// 1. skip ON + "Skip for now" button (and an "Add email" button present too).
skipBtn = makeEl('button', 'Skip for now');
addBtn = makeEl('button', 'Add email');
setup([skipBtn, addBtn], []);
var r1 = E.fillStep('recovery', { skipRecovery: true, recoveryEmail: 'rec@example.com' });
check('1a skip ON clicks the Skip control', skipBtn.clicked === true, r1);
check('1b skip ON reports recoverySkipped', r1.recoverySkipped === true, r1);
check('1c skip ON waits for the page to advance', r1.waiting === true, r1);
check('1d skip ON never clicks "Add email"', addBtn.clicked === false, r1);

// 2. skip ON + "I'll do this later" as an aria-label link.
laterLink = makeEl('a', '', { 'aria-label': "I'll do this later" });
setup([laterLink], []);
var r2 = E.fillStep('recovery', { skipRecovery: true });
check('2 skip ON clicks the aria-label skip link', laterLink.clicked === true && r2.recoverySkipped === true, r2);

// 3. skip ON + only "Add email" — no skip control anywhere.
addBtn = makeEl('button', 'Add email');
setup([addBtn], []);
var r3 = E.fillStep('recovery', { skipRecovery: true, recoveryEmail: 'rec@example.com' });
check('3a skip ON without a skip control pauses', r3.needRecoverySkipManual === true, r3);
check('3b skip ON without a skip control never clicks "Add email"', addBtn.clicked === false, r3);
check('3c skip ON without a skip control reports no skip', r3.recoverySkipped !== true, r3);

// 4. skip ON + no controls at all.
setup([], []);
var r4 = E.fillStep('recovery', { skipRecovery: true });
check('4 skip ON with no controls pauses', r4.needRecoverySkipManual === true, r4);

// 5. skip ON + user already typed an address on the page.
recField = makeEl('input', '', { type: 'email', name: 'recovery', value: 'typed@example.com' });
skipBtn = makeEl('button', 'Skip for now');
setup([skipBtn], [recField]);
var r5 = E.fillStep('recovery', { skipRecovery: true });
check('5a typed address is respected (filled)', r5.filled === true && r5.fields.indexOf('recovery email') !== -1, r5);
check('5b typed address does not click Skip', skipBtn.clicked === false, r5);

// 6. skip ON + skip clicked three times, still on the step -> 4th call pauses.
skipBtn = makeEl('button', 'Not now');
setup([skipBtn], []);
E.fillStep('recovery', { skipRecovery: true });
E.fillStep('recovery', { skipRecovery: true });
E.fillStep('recovery', { skipRecovery: true });
var r6 = E.fillStep('recovery', { skipRecovery: true });
check('6 fourth skip click on the same page pauses instead', r6.needRecoverySkipManual === true, r6);
// Leaving the step resets the counter: a fresh recovery page gets its clicks back.
resetSkipState();
var r6b = E.fillStep('recovery', { skipRecovery: true });
check('6b counter resets after leaving the step', r6b.recoverySkipped === true, r6b);

// 7. skip OFF + stored email + field -> old behaviour: field filled.
recField = makeEl('input', '', { type: 'email', name: 'recovery', value: '' });
addBtn = makeEl('button', 'Add email');
setup([addBtn], [recField]);
var r7 = E.fillStep('recovery', { skipRecovery: false, recoveryEmail: 'stored@example.com' });
check('7a skip OFF fills the stored recovery email', recField.value === 'stored@example.com' && r7.filled === true, r7);
check('7b skip OFF does not report a skip', r7.recoverySkipped !== true, r7);

// 8. skip OFF + "Add email" + no field yet -> old behaviour: click it, wait.
addBtn = makeEl('button', 'Add email');
setup([addBtn], []);
var r8 = E.fillStep('recovery', { skipRecovery: false, recoveryEmail: 'stored@example.com' });
check('8 skip OFF clicks "Add email" when no field is visible', addBtn.clicked === true && r8.recoveryClicked === true && r8.waiting === true, r8);

// 9. skip OFF + no stored email -> old behaviour: pause, never invent one.
recField = makeEl('input', '', { type: 'email', name: 'recovery', value: '' });
setup([], [recField]);
var r9 = E.fillStep('recovery', { skipRecovery: false, recoveryEmail: '' });
check('9 skip OFF with no stored email pauses for the user', r9.needRecoveryEmail === true && recField.value === '', r9);

// API surface the drivers rely on.
check('api findSkipRecoveryControl is exported', typeof E.findSkipRecoveryControl === 'function');

// 10-12. Recovery-page heading variants are detected as 'recovery'.
setup([makeEl('button', 'Add email')], [], ['Add a recovery email']);
check('10 heading "Add a recovery email" -> recovery step (was email)', E.detectStep() === 'recovery', E.detectStep());
setup([makeEl('button', 'Add email')], [], ['Help us secure your account']);
check('11 heading "Help us secure your account" -> recovery step (was unknown)', E.detectStep() === 'recovery', E.detectStep());
setup([makeEl('button', 'Add email')], [], ['Keep your account secure']);
check('12 heading "Keep your account secure" -> recovery step (was unknown)', E.detectStep() === 'recovery', E.detectStep());

// 13. Recovery page with a visible email field is NOT the 'email' step.
recField = makeEl('input', '', { type: 'email', name: 'recoveryEmail', value: '' });
setup([makeEl('button', 'Add email')], [recField], ['Add a recovery email']);
check('13 recovery page + visible email field -> recovery, not email', E.detectStep() === 'recovery', E.detectStep());

// 14. More skip labels (v0.15).
var variants = [
  ['Remind me later', null],
  ["I'll add it later", null],
  ['Continue without adding', null],
  ['No thanks', null],
  ['Add later', null],
  ['Not right now', null],
  ['Set up later', null],
  ['×', null],
  ['', 'Close'],
  ['', 'Dismiss']
];
variants.forEach(function (v, idx) {
  var label = v[0], aria = v[1];
  var btn = makeEl('button', label, aria ? { 'aria-label': aria } : {});
  setup([btn], []);
  var found = E.findSkipRecoveryControl();
  var rr = E.fillStep('recovery', { skipRecovery: true });
  check('14.' + (idx + 1) + ' skip variant found + clicked: ' + (label || ('aria-label=' + aria)), found === btn && btn.clicked === true && rr.recoverySkipped === true, { found: !!found, clicked: btn.clicked, r: rr });
});

// 15. "Skip to main content" is a nav link, never a skip control.
var navLink = makeEl('a', 'Skip to main content');
setup([navLink], []);
check('15a "Skip to main content" is NOT a skip control', E.findSkipRecoveryControl() === null);
var r15 = E.fillStep('recovery', { skipRecovery: true });
check('15b nav link never clicked; step pauses instead', navLink.clicked === false && r15.needRecoverySkipManual === true, r15);

// 16. "Add email" alone is never a skip control.
addBtn = makeEl('button', 'Add email');
setup([addBtn], []);
check('16 "Add email" is NOT a skip control', E.findSkipRecoveryControl() === null);

if (failures > 0) { console.log('test-skip-recovery FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-skip-recovery OK (16 cases: skip click / aria-label link / no-control pause / typed value / 3-click cap + reset / skip-OFF old behaviour x3 / recovery heading variants x4 / skip label variants x10 / skip-to-content guard / Add-email guard).');
