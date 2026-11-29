// Browser startup-setup engine test (v0.21, Item 2) — run: node scripts/test-browser-setup.js
// Minimal DOM stub so extension/fill-engine.js (written for a browser) loads in Node.
// Same stub pattern as scripts/test-dob-fill.js (tag + [attr="v"] /
// [attr*="v" i] / #id / .class matcher). Cases:
//   1. edge://welcome + Continue -> 'setup' step, Continue clicked
//   2. chrome://welcome + Get started -> 'setup', clicked
//   3. about:welcome + Start browsing -> 'setup', clicked
//   4. 3-click cap: 4th fillStep('setup') on the same page -> setupStuck, no 4th click
//   5. Skip-only page -> Skip clicked (no Continue exists)
//   6. Continue is preferred over Skip when both exist (Skip first in DOM)
//   7. setup page with NO button -> setupStuck after 3 ticks, no crash
//   8. NO false positive: signup.live.com email page with a Continue
//      button -> 'email' (not 'setup'), the Continue is NOT clicked
//   9. NO false positive: login.live.com password page with a Next
//      button -> 'password' (not 'setup'), the Next is NOT clicked
//  10. Microsoft "Welcome" heading (outlook.live.com) -> 'done' as before
//  11. "Skip to main content" nav link on a setup page is NEVER clicked
//  12. counters reset: a setup click, then an email step, then setup
//      again -> clicks again (no false stuck from the earlier click)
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
    clickCount: 0,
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
    click: function () { this.clicked = true; this.clickCount++; if (this._onClick) this._onClick(); },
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
    var mm = inner.match(/^([A-Za-z0-9-]+)\s*(\*?=|~=)?\s*"?([^"]*)"?\s*(i)?$/);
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
  location: { hostname: '', pathname: '/', href: '' },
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

function setPage(href, hostname, pathname) {
  global.window.location.href = href;
  global.window.location.hostname = hostname;
  global.window.location.pathname = pathname;
}

function resetDom() { ALL.length = 0; }

// Mirror reality: leaving the setup page (navigation to a signup
// step) resets the engine's per-page setup counters. Called between
// independent setup cases so one case never consumes another's
// 3-click budget.
function leaveSetup() {
  setPage('https://signup.live.com/signup', 'signup.live.com', '/signup');
  makeEl('input', '', { type: 'email', name: 'loginfmt' });
  E.fillStep('email', FILL);
  resetDom();
}

var FILL = {
  email: 'emmawilson05@outlook.com', username: 'emmawilson05',
  firstName: 'Emma', lastName: 'Wilson', password: 'Secret123!',
  dob: '1998-05-14', country: 'United States',
  recoveryEmail: '', skipRecovery: true
};

// 1. Edge welcome + Continue.
resetDom();
setPage('edge://welcome/', 'welcome', '/');
makeEl('h1', 'Set up your profile');
var edgeBtn = makeEl('button', 'Continue');
check('1a edge://welcome is a setup page', E.isSetupPage() === true);
check('1b detectStep is setup', E.detectStep() === 'setup');
var r1 = E.fillStep('setup', {});
check('1c Continue clicked', r1.setupClicked === true && edgeBtn.clicked === true && edgeBtn.clickCount === 1);
check('1d setup tick waits (no Next click)', r1.waiting === true);

// 2. Chrome welcome + Get started.
leaveSetup();
resetDom();
setPage('chrome://welcome/', 'welcome', '/');
makeEl('h1', 'Welcome to Chrome');
var chromeBtn = makeEl('button', 'Get started');
check('2a chrome://welcome is a setup page', E.isSetupPage() === true);
check('2b detectStep is setup', E.detectStep() === 'setup');
var r2 = E.fillStep('setup', {});
check('2c Get started clicked', r2.setupClicked === true && chromeBtn.clicked === true);

// 3. Firefox welcome + Start browsing.
leaveSetup();
resetDom();
setPage('about:welcome', '', 'welcome');
makeEl('h1', 'Welcome to Firefox');
var ffBtn = makeEl('button', 'Start browsing');
check('3a about:welcome is a setup page', E.isSetupPage() === true);
check('3b detectStep is setup', E.detectStep() === 'setup');
var r3 = E.fillStep('setup', {});
check('3c Start browsing clicked', r3.setupClicked === true && ffBtn.clicked === true);

// 4. 3-click cap: same page, 4 ticks.
leaveSetup();
resetDom();
setPage('edge://welcome/', 'welcome', '/');
var capBtn = makeEl('button', 'Continue');
E.fillStep('setup', {});
E.fillStep('setup', {});
E.fillStep('setup', {});
check('4a three clicks landed', capBtn.clickCount === 3);
var r4 = E.fillStep('setup', {});
check('4b 4th tick is setupStuck, no 4th click', r4.setupStuck === true && capBtn.clickCount === 3);

// 5. Skip-only page.
leaveSetup();
resetDom();
setPage('chrome://welcome/', 'welcome', '/');
var skipBtn = makeEl('button', 'Skip');
var r5 = E.fillStep('setup', {});
check('5 Skip clicked when no Continue exists', r5.setupClicked === true && skipBtn.clicked === true);

// 6. Continue preferred over Skip (Skip first in DOM).
leaveSetup();
resetDom();
setPage('edge://welcome/', 'welcome', '/');
var skipFirst = makeEl('button', 'Skip');
var contSecond = makeEl('button', 'Continue');
var r6 = E.fillStep('setup', {});
check('6 Continue wins over Skip', r6.setupClicked === true && contSecond.clicked === true && skipFirst.clicked === false);

// 7. Setup page with NO button -> stuck after 3 ticks, no crash.
leaveSetup();
resetDom();
setPage('edge://welcome/', 'welcome', '/');
makeEl('h1', 'Set up your profile');
E.fillStep('setup', {});
E.fillStep('setup', {});
var r7 = E.fillStep('setup', {});
check('7 no-button setup page is setupStuck after 3 ticks', r7.setupStuck === true && r7.setupClicked !== true);

// 8. NO false positive: signup.live.com email page with a Continue button.
resetDom();
setPage('https://signup.live.com/signup', 'signup.live.com', '/signup');
makeEl('h1', 'Create account');
makeEl('input', '', { type: 'email', name: 'loginfmt' });
var signupCont = makeEl('button', 'Continue');
check('8a signup page is NOT a setup page', E.isSetupPage() === false);
check('8b detectStep is email, not setup', E.detectStep() === 'email');
var r8 = E.fillStep('email', FILL);
check('8c signup Continue is NOT clicked as setup', signupCont.clicked === false);

// 9. NO false positive: login.live.com password page with a Next button.
resetDom();
setPage('https://login.live.com/', 'login.live.com', '/');
makeEl('h1', 'Enter password');
makeEl('input', '', { type: 'password', name: 'passwd' });
var loginNext = makeEl('button', 'Next');
check('9a password page is NOT a setup page', E.isSetupPage() === false);
check('9b detectStep is password, not setup', E.detectStep() === 'password');
E.fillStep('password', FILL);
check('9c login Next is NOT clicked as setup', loginNext.clicked === false);

// 10. Microsoft "Welcome" heading (inbox) -> 'done' as before.
resetDom();
setPage('https://outlook.live.com/', 'outlook.live.com', '/');
makeEl('h1', 'Welcome');
check('10a inbox page is NOT a setup page', E.isSetupPage() === false);
check('10b detectStep is done', E.detectStep() === 'done');

// 11. "Skip to main content" nav link is NEVER clicked.
resetDom();
setPage('edge://welcome/', 'welcome', '/');
var navLink = makeEl('a', 'Skip to main content');
E.fillStep('setup', {});
E.fillStep('setup', {});
var r11 = E.fillStep('setup', {});
check('11 nav link never clicked (stuck, not a setup click)', navLink.clicked === false && r11.setupStuck === true);

// 12. Counters reset across steps.
leaveSetup();
resetDom();
setPage('edge://welcome/', 'welcome', '/');
var firstBtn = makeEl('button', 'Continue');
E.fillStep('setup', {});
check('12a first setup click', firstBtn.clickCount === 1);
setPage('https://signup.live.com/signup', 'signup.live.com', '/signup');
makeEl('input', '', { type: 'email', name: 'loginfmt' });
E.fillStep('email', FILL); // resets the setup counters
resetDom();
setPage('edge://welcome/', 'welcome', '/');
var secondBtn = makeEl('button', 'Continue');
var r12 = E.fillStep('setup', {});
check('12b setup clicks again after an email step (no false stuck)', r12.setupClicked === true && secondBtn.clickCount === 1);

if (failures) { console.log('test-browser-setup: ' + failures + ' FAILURE(S)'); process.exit(1); }
console.log('test-browser-setup: ALL PASS');
