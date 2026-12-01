// Post-creation "Help protect your account" pages test (v0.37, Item 3)
// Run: node scripts/test-protect-recovery.js
// The account-creation flow lands on account.live.com/proofs after the
// account exists: page 1 "Help protect your account" + [Add email],
// page 2 "Add an email address" + email field + [Next]. The engine
// must detect BOTH as the recovery step, fill the STORED
// DefaultRecoveryEmail (never invent one, never fill the USERNAME
// into the recovery field), and report filled so Next clicks.
// Same stub-DOM pattern as scripts/test-skip-recovery.js.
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
  location: { hostname: 'account.live.com', pathname: '/proofs' },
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

function setup(heads, bodyText, btns, ins) {
  ALL.length = 0;
  global.window.location.hostname = 'account.live.com';
  global.window.location.pathname = '/proofs';
  (heads || []).forEach(function (h) { makeEl('h1', h); });
  (btns || []).forEach(function (b) { ALL.push(b); });
  (ins || []).forEach(function (i) { ALL.push(i); });
  global.document.body = { innerText: bodyText || '', textContent: bodyText || '' };
  E.resetDropdownState();
}

var DATA = { username: 'lindasmith68551', email: 'lindasmith68551@outlook.com', recoveryEmail: 'recovery@example.com', skipRecovery: true };

// 1. Protect page 1 detects as recovery (heading + body variants).
var addBtn = makeEl('button', 'Add email');
setup(['Help protect your account'],
  'Help protect your account Add an email so you can safely sign in to your Microsoft account if you ever get locked out. Learn more',
  [addBtn], []);
check('1a Protect page 1 detects as recovery', E.detectStep() === 'recovery', E.detectStep());

// 2. Page 1 + stored recovery email: "Add email" clicked, then the
// stored address fills (skip stays ON but never wins over an address).
var r2 = E.fillStep('recovery', DATA);
check('2a stored address reveals the field first ("Add email")', addBtn.clicked === true && r2.recoveryClicked === true && r2.waiting === true, r2);
var recField = makeEl('input', '', { type: 'email', name: 'recoveryEmail', value: '' });
var r2b = E.fillStep('recovery', DATA);
check('2b stored DefaultRecoveryEmail fills on page 1', recField.value === 'recovery@example.com' && r2b.filled === true, r2b);
check('2c recovery step passes the Next gate', E.allStepFieldsFilled('recovery', DATA) === true);

// 3. Protect page 2 detects as recovery (was 'email' — the username
// would have been filled into the recovery field).
var recField3 = makeEl('input', '', { type: 'email', name: 'recoveryEmail', value: '' });
var nextBtn3 = makeEl('button', 'Next', { type: 'submit' });
setup(['Add an email address'],
  "Add an email address We'll send codes and security alerts for your Microsoft account to this email. We recommend using a personal email, not a work or school one.",
  [nextBtn3], [recField3]);
check('3a Protect page 2 detects as recovery (not email)', E.detectStep() === 'recovery', E.detectStep());
var r3 = E.fillStep('recovery', DATA);
check('3b stored DefaultRecoveryEmail fills on page 2', recField3.value === 'recovery@example.com' && r3.filled === true, r3);
check('3c the USERNAME is never filled into the recovery field', recField3.value.indexOf('lindasmith') === -1, recField3.value);
check('3d page 2 passes the Next gate', E.allStepFieldsFilled('recovery', DATA) === true);

// 4. Page 2 + NO stored email + skip OFF: pause, never invent one.
var recField4 = makeEl('input', '', { type: 'email', name: 'recoveryEmail', value: '' });
setup(['Add an email address'],
  "Add an email address We'll send codes and security alerts for your Microsoft account to this email.",
  [], [recField4]);
var r4 = E.fillStep('recovery', { username: 'lindasmith68551', email: 'lindasmith68551@outlook.com', skipRecovery: false });
check('4 no stored email + skip OFF pauses for the user (needRecoveryEmail)', r4.needRecoveryEmail === true && recField4.value === '', r4);

// 5. Page 2 + NO stored email + skip ON + no skip control: pause for a
// manual skip (never click "Add email" with nothing to fill).
setup(['Add an email address'],
  "Add an email address We'll send codes and security alerts for your Microsoft account to this email.",
  [], []);
var r5 = E.fillStep('recovery', { username: 'lindasmith68551', email: 'lindasmith68551@outlook.com', skipRecovery: true });
check('5 no stored email + skip ON + no skip control pauses (needRecoverySkipManual)', r5.needRecoverySkipManual === true, r5);

// 6. "Add email" as a submit input is found and clicked.
var addInput = makeEl('input', '', { type: 'submit', value: 'Add email' });
setup(['Help protect your account'],
  'Help protect your account Add an email so you can safely sign in to your Microsoft account if you ever get locked out.',
  [addInput], []);
check('6a submit-input "Add email" is found', E.findAddEmailButton() === addInput);
var r6 = E.fillStep('recovery', DATA);
check('6b submit-input "Add email" is clicked', addInput.clicked === true && r6.recoveryClicked === true, r6);

// 7. The engine runs on account.live.com at all (host coverage).
check('7 engine HOSTS include account.live.com', E.HOSTS.indexOf('account.live.com') !== -1, E.HOSTS);

// 8. v0.40 (Item 3 — THE live stall): page 2 reveals a PLAIN text
// field — type="text", name="AlternateEmail", no recover/email
// attribute at all — after "Add email" is clicked. Before the fix
// findRecoveryEmailField() only matched recover/email/name/type-email
// selectors, so the click happened and the fill never did.
var recField8 = makeEl('input', '', { type: 'text', name: 'AlternateEmail', value: '' });
var nextBtn8 = makeEl('button', 'Next', { type: 'submit' });
setup(['Add an email address'],
  "Add an email address We'll send codes and security alerts for your Microsoft account to this email.",
  [nextBtn8], [recField8]);
var r8 = E.fillStep('recovery', DATA);
check('8a plain-text recovery field is found + filled after the reveal', recField8.value === 'recovery@example.com' && r8.filled === true, r8);
check('8b recovery Next gate passes on the plain-text field', E.allStepFieldsFilled('recovery', DATA) === true);

// 9. v0.40 (Item 3): aria-label-only recovery field (no name/id at all).
var recField9 = makeEl('input', '', { type: 'text', value: '', 'aria-label': 'Alternate email address' });
var nextBtn9 = makeEl('button', 'Next', { type: 'submit' });
setup(['Add an email address'],
  "Add an email address We'll send codes and security alerts for your Microsoft account to this email.",
  [nextBtn9], [recField9]);
var r9 = E.fillStep('recovery', DATA);
check('9 aria-label-only recovery field is found + filled', recField9.value === 'recovery@example.com' && r9.filled === true, r9);

if (failures > 0) { console.log('test-protect-recovery FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-protect-recovery OK (9 cases: Protect page 1 detect + Add email + fill + Next gate / page 2 detect + fill + username never in recovery field + Next gate / no-address pauses / submit-input Add email / account.live.com host / v0.40 plain-text + aria-label-only recovery fields fill).');
