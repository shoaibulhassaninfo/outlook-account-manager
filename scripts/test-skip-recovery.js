// Recovery-email skip engine test (v0.14, Task 4) — run: node scripts/test-skip-recovery.js
// Minimal DOM stub so extension/fill-engine.js (written for a browser) loads in Node.
// Cases:
//   1. skip ON + "Skip for now" button  -> skip control clicked, recoverySkipped, NO "Add email" click, NO fill
//   2. skip ON + "I'll do this later" link (aria-label) -> clicked
//   3. skip ON + only "Add email" button -> needRecoverySkipManual, "Add email" NOT clicked, nothing filled
//   4. skip ON + no controls at all -> needRecoverySkipManual
//   5. skip ON + user already typed an address -> filled, Next proceeds, no skip click
//   6. skip ON + skip clicked twice, still on the step -> 3rd call pauses (no infinite clicking)
//   7. skip OFF + stored email + field -> old behaviour: field filled
//   8. skip OFF + "Add email" + no field yet -> old behaviour: "Add email" clicked, waiting
//   9. skip OFF + no stored email -> old behaviour: needRecoveryEmail (never invent an address)
'use strict';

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
    getAttribute: function (n) { return attrs[n] || ''; },
    getBoundingClientRect: function () { return { width: 120, height: 24 }; },
    focus: function () { this.focused = true; },
    click: function () { this.clicked = true; },
    dispatchEvent: function () { return true; },
    closest: function () { return null; }
  };
  return el;
}

var buttons = [];
var inputs = [];

global.window = {
  location: { hostname: 'signup.live.com', pathname: '/' },
  getComputedStyle: function () { return { display: 'block', visibility: 'visible' }; },
  HTMLInputElement: { prototype: {} },
  HTMLTextAreaElement: { prototype: {} },
  HTMLSelectElement: { prototype: {} }
};
global.document = {
  querySelectorAll: function (sel) {
    if (/input/i.test(sel)) return inputs;
    if (/button/i.test(sel) || /(^|,\s*)a(,|$)/.test(sel)) return buttons;
    return [];
  },
  querySelector: function () { return null; },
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

function setup(btns, ins) {
  buttons = btns || [];
  inputs = ins || [];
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

// 6. skip ON + skip clicked twice, still on the step -> 3rd call pauses.
skipBtn = makeEl('button', 'Not now');
setup([skipBtn], []);
E.fillStep('recovery', { skipRecovery: true });
E.fillStep('recovery', { skipRecovery: true });
var r6 = E.fillStep('recovery', { skipRecovery: true });
check('6 third skip click on the same page pauses instead', r6.needRecoverySkipManual === true, r6);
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

if (failures > 0) { console.log('test-skip-recovery FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-skip-recovery OK (9 cases: skip click / aria-label link / no-control pause / typed value / double-click cap + reset / skip-OFF old behaviour x3).');
