'use strict';
// Node test for the post-creation steps in extension/fill-engine.js
// (v0.40, Item 4 + Items 7–9 of v0.25): the Microsoft notice,
// passkey prompt and "Stay signed in?" page that appear AFTER an
// account is created. Same DOM-stub pattern as
// scripts/test-two-factor-engine.js.
// Run: node scripts/test-post-creation-steps.js   (exit 0 = all pass)
const path = require('path');

let pass = 0, fail = 0;
function check(cond, label) {
  if (cond) { pass++; console.log('PASS ' + label); }
  else { fail++; console.log('FAIL ' + label); }
}

// ---------- fake DOM (same pattern as test-two-factor-engine.js) ----------
const ALL = [];
let BODY_TEXT = '';
function matchOne(el, sel) {
  if (!el || typeof sel !== 'string') return false;
  let s = sel.trim().replace(/\s+/g, ' ');
  if (s === '*') return true;
  const tagM = s.match(/^([a-zA-Z][a-zA-Z0-9]*)/);
  if (tagM) {
    if (el.tagName !== tagM[1].toUpperCase()) return false;
    s = s.slice(tagM[1].length);
  }
  if (!s) return true;
  if (s.startsWith('#')) return el.id === s.slice(1);
  if (s.startsWith('.')) return (el.className || '').split(' ').includes(s.slice(1));
  const attrRe = /^\[([^\]=\*\s]+)(?:(\*?=)"?([^"\]]*)"?)?\s*(i)?\]$/;
  const m = s.match(attrRe);
  if (m) {
    const attr = m[1];
    if (m[2] === undefined) return el.getAttribute(attr) != null;
    const val = (el.getAttribute(attr) || '').toString();
    const want = m[4] ? m[3].toLowerCase() : m[3];
    const got = m[4] ? val.toLowerCase() : val;
    return m[2] === '=' ? got === want : got.includes(want);
  }
  return false;
}
function matchAll(sel) {
  const parts = sel.split(',').map((x) => x.trim());
  return ALL.filter((el) => parts.some((p) => matchOne(el, p)));
}
function makeEl(tag, text, attrs) {
  const el = {
    tagName: tag.toUpperCase(),
    textContent: text || '',
    innerText: text || '',
    value: (attrs && attrs.value) || '',
    disabled: false,
    clicked: false,
    children: [],
    parentElement: null,
    getBoundingClientRect() { return { width: 120, height: 24 }; },
    getAttribute(name) { return this._attrs[name] || null; },
    setAttribute(name, v) { this._attrs[name] = v; },
    focus() {},
    click() { this.clicked = true; },
    dispatchEvent() { return true; },
    closest() { return null; },
    querySelectorAll(sel) { return matchAll(sel).filter((x) => x !== this); },
    appendChild(child) { this.children.push(child); child.parentElement = this; return child; },
    _attrs: {},
  };
  if (attrs) {
    for (const k of Object.keys(attrs)) {
      if (k === 'value') continue;
      el._attrs[k] = attrs[k];
      if (k === 'id') el.id = attrs[k];
      if (k === 'class') el.className = attrs[k];
    }
  }
  ALL.push(el);
  return el;
}
let fakeNow = Date.now();
Date.now = () => fakeNow;

function resetDom(hostname, pathname) {
  ALL.length = 0;
  BODY_TEXT = '';
  fakeNow += 11000;
  global.window.location = { hostname: hostname || 'account.microsoft.com', pathname: pathname || '/' };
  global.document.body.innerText = '';
}
global.window = {
  location: { hostname: 'account.microsoft.com', pathname: '/' },
  getComputedStyle() { return { display: 'block', visibility: 'visible' }; },
  HTMLInputElement: { prototype: {} },
  HTMLTextAreaElement: { prototype: {} },
  HTMLSelectElement: { prototype: {} },
};
global.document = {
  querySelectorAll(sel) { return matchAll(sel); },
  querySelector(sel) { const r = matchAll(sel); return r[0] || null; },
  body: {
    get innerText() { return BODY_TEXT; },
    set innerText(v) { BODY_TEXT = v; },
  },
};
global.Event = class Event { constructor(type, opts) { this.type = type; this.bubbles = !!(opts && opts.bubbles); } };
global.window.window = global.window;
global.window.document = global.document;

const E = require(path.join(__dirname, '..', 'extension', 'fill-engine.js'));

function heading(text) { makeEl('h1', text); }
function bodyText(t) { BODY_TEXT = t; }
function btn(text, attrs) { return makeEl('button', text, attrs); }

// ---------- cases ----------

// 1. v0.40 (Item 4 — THE live stall): the notice is a modal ON the
// account home page (account.microsoft.com /) — detectStep used to
// return 'done' for that path BEFORE the notice heading check, so
// the engine reported 'done' and never ran the notice branch.
resetDom('account.microsoft.com', '/');
heading('A quick note about your Microsoft account');
bodyText('A quick note about your Microsoft account Your Microsoft account gives you access to ...');
const okBtn1 = btn('OK');
check(E.detectStep() === 'notice', '1a notice on the account home page detects as notice (not done)');
var r1 = E.fillStep('notice', {});
check(okBtn1.clicked === true && r1.waiting === true, '1b notice OK is clicked');

// 2. v0.40 (Item 4): the short heading — "A quick note" without the
// full "about your Microsoft account" tail — still detects.
resetDom('account.microsoft.com', '/');
heading('A quick note');
bodyText('A quick note Your Microsoft account ...');
const okBtn2 = btn('OK');
check(E.detectStep() === 'notice', '2a short "A quick note" heading detects as notice');
var r2 = E.fillStep('notice', {});
check(okBtn2.clicked === true, '2b short-heading notice OK is clicked');

// 3. v0.25 (Item 8): passkey prompt after creation — page-level
// Cancel is clicked (a native Windows Hello dialog is outside the
// page and can never be clicked from here).
resetDom('account.microsoft.com', '/');
heading('Create a passkey');
bodyText('Create a passkey Sign in faster with a passkey');
const cancelBtn = btn('Cancel');
check(E.detectStep() === 'passkey', '3a passkey prompt detects as passkey (not done)');
var r3 = E.fillStep('passkey', {});
check(cancelBtn.clicked === true && r3.waiting === true, '3b passkey Cancel is clicked');

// 4. v0.42 (Edge live): "Stay signed in?" — YES, not NO. v0.25 ordered
// NO, but NO issues a session-only cookie: the login dies the moment
// the browser closes, so Dashboard Open asks to sign in again (live
// v0.41 Edge). The per-account profile is the login's persistent home,
// so YES persists the session. Reversal of the v0.25 order.
resetDom('login.live.com', '/');
heading('Stay signed in?');
bodyText('Stay signed in?');
const yesBtn = btn('Yes');
const noBtn = btn('No');
check(E.detectStep() === 'staysignedin', '4a "Stay signed in?" detects as staysignedin');
var r4 = E.fillStep('staysignedin', {});
check(yesBtn.clicked === true && noBtn.clicked === false && r4.waiting === true, '4b "Stay signed in?" Yes is clicked (No is not)');

// 5. Negative: a plain account home page with NO notice/passkey/stay
// text still reports 'done' — the overlay check must not break the
// normal completion path.
resetDom('account.microsoft.com', '/');
heading('Welcome, Emma');
bodyText('Welcome, Emma Your Microsoft account');
check(E.detectStep() === 'done', '5 plain account home page still reports done');

console.log(`\nPostCreationStepsTest: ${pass} passed, ${fail} failed`);
process.exit(fail ? 1 : 0);
