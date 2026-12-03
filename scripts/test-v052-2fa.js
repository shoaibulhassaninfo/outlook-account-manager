// v0.52 repro: the live 2026-12-03 pages that v0.51 failed on
// (installed Edge, account robert.anderson310).
//
//   K1  key page, top document (regression — v0.51 also reads it)
//   K2  "Secret key:" label + 4 groups in following sibling divs
//       (v0.51: element scan sees single groups, body fallback sees
//        newlines — nothing matches; v0.52 labeled sibling-join)
//   K3  key page content inside a same-origin iframe
//       (v0.51 scans the top frame only)
//   K4  qr guard: key visible but unreadable (dot separators) +
//       "Can't scan the bar code" link — must NOT click the link
//       (v0.51 clicked it and hid the key, silently)
//   R1  recovery page, Next = <input type="button">
//   R2  recovery page, Next button labelled "Next →"
//   R3  recovery page, no Next button -> noAdvanceButton + code
//   R4  driver script passthrough of noAdvanceButton (R3 page)
//   N1  notice page inside a same-origin iframe
//   N2  top-document notice (regression — v0.51 also clicks it)
//   D1  'unknown' wizard page -> diag (step/url/keyDiag/frames)
//       reported to the driver
//
// Secrets in this file are FAKE (test.user123, QK7M ZX2P LM4N 9RTV,
// ABCD1-EFGH2-IJKL3-MNOP4-QRST5) — never a real key/code.
//
// Usage: node scripts/test-v052-2fa.js [--tree <dir>]
//        --tree defaults to the repo root (this tree). Pass the
//        v0.51 tree (release tag checkout / staged v0.51-push files)
//        to prove the cases FAIL there.
// Same stub style as test-v051-notice.js. Exit 1 on any failure.
'use strict';
const fs = require('fs');
const path = require('path');

let root = path.resolve(__dirname, '..');
for (let i = 2; i < process.argv.length; i++) {
  if (process.argv[i] === '--tree') root = path.resolve(process.argv[++i]);
}
const enginePath = path.join(root, 'extension', 'fill-engine.js');
const csharpPath = path.join(root, 'src', 'OutlookAccountManager', 'Services', 'CdpBrowserService.cs');
const engineJs = fs.readFileSync(enginePath, 'utf8');
const csharp = fs.readFileSync(csharpPath, 'utf8');

// ---------- stub DOM (same shape as test-v051-notice.js) ----------
function makeEl(tag, text, attrs, pool) {
  const el = {
    tagName: tag.toUpperCase(),
    id: (attrs && attrs.id) || '',
    name: (attrs && attrs.name) || '',
    value: (attrs && attrs.value) || '',
    type: (attrs && attrs.type) || '',
    textContent: text || '',
    innerText: text || '',
    className: (attrs && attrs['class']) || '',
    children: [],
    parentElement: null,
    nextElementSibling: (attrs && attrs.nextElementSibling) || null,
    readOnly: !!(attrs && attrs.readOnly),
    contentDocument: (attrs && attrs.contentDocument) || null,
    href: (attrs && attrs.href) || '',
    disabled: false,
    clicked: false,
    _attrs: attrs || {},
    _children: [],
    _hidden: false,
    getAttribute(n) { return this._attrs[n] !== undefined ? String(this._attrs[n]) : ''; },
    hasAttribute(n) { return this._attrs[n] !== undefined; },
    setAttribute(n, v) { this._attrs[n] = String(v); },
    click() { this.clicked = true; },
    focus() { this.focused = true; },
    scrollIntoView() { this.scrolled = true; },
    getBoundingClientRect() { return { width: this._hidden ? 0 : 100, height: this._hidden ? 0 : 20, top: 0, left: 0, bottom: 20, right: 100 }; },
    querySelector(sel) { const r = matchAll(sel, this._children); return r.length ? r[0] : null; },
    querySelectorAll(sel) { return matchAll(sel, this._children); },
    closest() { return null; },
    matches(sel) { return !!matchOne(this, sel); },
    appendChild(c) { this._children.push(c); c.parentElement = this; return c; },
  };
  (pool || ALL).push(el);
  return el;
}
function attrOf(el, name) {
  if (name === 'class') return el.className || '';
  const v = el.getAttribute(name);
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
    const idm = part.match(/^#([A-Za-z0-9_-]+)/);
    if (!idm || el.id !== idm[1]) return false;
    part = part.slice(idm[0].length);
    if (!part) return true;
  } else if (part[0] === '.') {
    const cm = part.match(/^\.([A-Za-z0-9_-]+)/);
    if (!cm || (' ' + (el.className || '') + ' ').indexOf(' ' + cm[1] + ' ') === -1) return false;
    part = part.slice(cm[0].length);
    if (!part) return true;
  }
  const m = part.match(/^([a-zA-Z][a-zA-Z0-9]*)/);
  if (m) { if (el.tagName !== m[1].toUpperCase()) return false; part = part.slice(m[0].length); }
  const re = /\[([^\]]+)\]/g;
  let am;
  while ((am = re.exec(part)) !== null) {
    const inner = am[1].trim();
    const mm = inner.match(/^([a-zA-Z-]+)\s*(\*?=|~=)?\s*"?([^"]*)"?\s*(i)?$/);
    if (!mm) return false;
    const attr = mm[1], op = mm[2] || '', want = mm[3] || '', ci = !!mm[4];
    const has = el.getAttribute(attr) !== '' || attr === 'name' || attr === 'id' || attr === 'type' || attr === 'placeholder' || attr === 'class' || attr === 'role';
    const actual = attrOf(el, attr);
    if (!op) { if (!has && actual === '') return false; continue; }
    const a = ci ? actual.toLowerCase() : actual, w = ci ? want.toLowerCase() : want;
    if (op === '=') { if (a !== w) return false; }
    else if (op === '*=') { if (a.indexOf(w) === -1) return false; }
  }
  return true;
}
function matchAll(sel, pool) {
  const out = [];
  const parts = String(sel).split(',');
  for (const part of parts) {
    for (const el of pool) {
      if (el._hidden) continue;
      if (matchOne(el, part) && out.indexOf(el) === -1) out.push(el);
    }
  }
  return out;
}
function makeFrameDoc(pool, bodyText) {
  return {
    querySelectorAll(sel) { return matchAll(sel, pool); },
    querySelector(sel) { const r = matchAll(sel, pool); return r.length ? r[0] : null; },
    body: { innerText: bodyText, textContent: bodyText },
  };
}

const ALL = [];
let E;
function resetDom(host, pathname, bodyText, url) {
  const doc = {
    body: { innerText: bodyText || '', textContent: bodyText || '' },
    querySelectorAll(sel) { return matchAll(sel, ALL); },
    querySelector(sel) { const r = matchAll(sel, ALL); return r.length ? r[0] : null; },
    getElementById(id) { return ALL.find(e => e.id === id) || null; },
  };
  ALL.length = 0;
  const win = {
    location: {
      host,
      hostname: host,
      pathname: pathname || '/',
      href: url || ('https://' + host + (pathname || '/')),
    },
    getComputedStyle: () => ({ display: 'block', visibility: 'visible', opacity: '1' }),
    // The driver scripts read window.OAMFillEngine (the extension /
    // CDP injection sets it live); the stub window gets it here.
    OAMFillEngine: (typeof E !== 'undefined' && E) ? E : undefined,
  };
  const keys = [
    'window', 'document', 'location', 'navigator', 'localStorage', 'sessionStorage',
    'setTimeout', 'setInterval', 'clearInterval', 'clearTimeout',
  ];
  const engineGlobals = Object.create(null);
  for (const k of keys) engineGlobals[k] = undefined;
  global.window = win;
  global.document = doc;
  global.location = win.location;
  global.localStorage = { getItem: () => null, setItem: () => {}, removeItem: () => {} };
  global.sessionStorage = { getItem: () => null, setItem: () => {}, removeItem: () => {} };
  global.setTimeout = (f) => { try { f(); } catch (_) {} return 0; };
  global.setInterval = () => 0;
  global.clearInterval = () => {};
  global.clearTimeout = () => {};
  // E is loaded once via require() below; the engine reads the stub
  // globals at call time, so nothing to reload per case.
}

// Extract a C# verbatim-string driver script (doubled quotes "" -> ").
// Same approach as test-v051-notice.js: the JS uses single quotes for
// strings, so the first '";' is the const terminator.
function extractDriver(constName) {
  const marker = 'private const string ' + constName + ' = @"';
  const i = csharp.indexOf(marker);
  if (i < 0) throw new Error('C# marker not found: ' + constName);
  const bodyStart = i + marker.length;
  const j = csharp.indexOf('";', bodyStart);
  if (j < 0) throw new Error('C# end marker not found for ' + constName);
  return csharp.slice(bodyStart, j).replace(/""/g, '"');
}
const fillScript = extractDriver('FillDriverScript');
const twoFactorScript = extractDriver('TwoFactorDriverScript');
function runFill(host, pathname, watch) {
  const js = fillScript
    .replace('__FILL_JSON__', JSON.stringify({ fill: {}, watch: !!watch, host, pathname }));
  // Driver scripts return JSON.stringify(R) — parse like the C# caller.
  return JSON.parse(eval(js));
}
function runTwoFactor(host, pathname, email) {
  return JSON.parse(eval(twoFactorScript));
}

// Load the engine once (module.exports = api); the stub globals are
// swapped per case by resetDom, which the engine reads at call time.
E = require(enginePath);
global.window = { location: { host: 'account.live.com', hostname: 'account.live.com', pathname: '/proofs/EnableTfa', href: 'https://account.live.com/proofs/EnableTfa' }, getComputedStyle: () => ({ display: 'block', visibility: 'visible', opacity: '1' }), OAMFillEngine: E };
global.document = { body: { innerText: '', textContent: '' }, querySelectorAll: () => [], querySelector: () => null, getElementById: () => null };
global.location = global.window.location;

// ---------- page builders ----------
// Fake key/code only — never a real secret.
const FAKE_KEY = 'QK7M ZX2P LM4N 9RTV';
const FAKE_KEY_BARE = 'QK7MZX2PLM4N9RTV';
const FAKE_RECOVERY = 'ABCD1-EFGH2-IJKL3-MNOP4-QRST5';

function keyPageElements(pool, frameDoc) {
  // Returns { cant, input, next, cancel } on the given pool.
  const h = makeEl('h1', 'Set up an authenticator app', {}, pool);
  makeEl('div', 'Account name:', {}, pool);
  makeEl('div', 'Microsoft:test.user123@outlook.com', {}, pool);
  const cant = makeEl('a', "I'll scan a bar code instead", { href: '#' }, pool);
  const lbl = makeEl('label', 'Code generated by app', {}, pool);
  const input = makeEl('input', '', { name: 'verificationCode', type: 'text' }, pool);
  lbl.appendChild(input);
  const cancel = makeEl('button', 'Cancel', {}, pool);
  const next = makeEl('button', 'Next', {}, pool);
  return { h, cant, input, next, cancel };
}
function recoveryPageElements(pool, nextKind) {
  // nextKind: 'input-button' | 'text-arrow' | 'none'
  const h = makeEl('h1', 'Two-step verification is turned on', {}, pool);
  makeEl('div', 'If you ever need to recover access to your account, this code will help. Print it or write it down.', {}, pool);
  makeEl('div', 'Your new code is ' + FAKE_RECOVERY + ' Print code', {}, pool);
  let next = null;
  if (nextKind === 'input-button') next = makeEl('input', '', { type: 'button', value: 'Next' }, pool);
  if (nextKind === 'text-arrow') next = makeEl('button', 'Next →', {}, pool);
  return { h, next };
}

// ---------- cases ----------
let pass = 0, fail = 0;
function check(name, cond, extra) {
  if (cond) { pass++; console.log('PASS: ' + name); }
  else { fail++; console.log('FAIL: ' + name + (extra ? ' — ' + extra : '')); }
}

// K1 regression: top-document key page (v0.51 also reads it).
resetDom('account.live.com', '/proofs/EnableTfa',
  'Set up an authenticator app\n1. Search for "authenticator" in your app store.\n2. Open the app.\n3. Pair the app with your Microsoft account by scanning this bar code.\nAccount name:\nMicrosoft:test.user123@outlook.com\nSecret key: ' + FAKE_KEY + ' (Spaces don\'t matter.)\nI\'ll scan a bar code instead\n4. Verify the pairing was successful by entering a code below.\nCode generated by app\nCancel Next');
makeEl('h1', 'Set up an authenticator app');
makeEl('div', 'Account name:');
makeEl('div', 'Microsoft:test.user123@outlook.com');
makeEl('div', 'Secret key: ' + FAKE_KEY + ' (Spaces don\'t matter.)');
const k1cant = makeEl('a', "I'll scan a bar code instead", { href: '#' });
const k1lbl = makeEl('label', 'Code generated by app');
const k1input = makeEl('input', '', { name: 'verificationCode', type: 'text' });
k1lbl.appendChild(k1input);
makeEl('button', 'Cancel');
makeEl('button', 'Next');
let r = E.twoFactorStep();
check('K1 top-doc key page: step key + key read', r.step === 'key' && r.key === FAKE_KEY_BARE, JSON.stringify({ step: r.step, key: r.key }));

// K2: "Secret key:" label + 4 groups in following sibling divs
// (newlines in body text — the v0.51 body fallback cannot match them).
resetDom('account.live.com', '/proofs/EnableTfa',
  'Set up an authenticator app\nSecret key:\nQK7M\nZX2P\nLM4N\n9RTV\n(Spaces don\'t matter.)\nI\'ll scan a bar code instead\nCode generated by app\nCancel Next');
makeEl('h1', 'Set up an authenticator app');
const k2label = makeEl('div', 'Secret key:');
const k2g1 = makeEl('div', 'QK7M');
const k2g2 = makeEl('div', 'ZX2P');
const k2g3 = makeEl('div', 'LM4N');
const k2g4 = makeEl('div', '9RTV');
const k2note = makeEl('div', "(Spaces don't matter.)");
k2label.nextElementSibling = k2g1;
k2g1.nextElementSibling = k2g2;
k2g2.nextElementSibling = k2g3;
k2g3.nextElementSibling = k2g4;
k2g4.nextElementSibling = k2note;
makeEl('a', "I'll scan a bar code instead", { href: '#' });
const k2lbl = makeEl('label', 'Code generated by app');
const k2input = makeEl('input', '', { name: 'verificationCode', type: 'text' });
k2lbl.appendChild(k2input);
makeEl('button', 'Cancel');
makeEl('button', 'Next');
r = E.twoFactorStep();
check('K2 sibling-split key: step key + key read', r.step === 'key' && r.key === FAKE_KEY_BARE, JSON.stringify({ step: r.step, key: r.key }));

// K3: key page content inside a same-origin iframe.
resetDom('account.live.com', '/proofs/EnableTfa',
  'Set up an authenticator app\n1. Search for "authenticator" in your app store.\n2. Open the app.\n3. Pair the app with your Microsoft account by scanning this bar code.');
makeEl('h1', 'Set up an authenticator app');
const framePool = [];
const frameBody = 'Account name:\nMicrosoft:test.user123@outlook.com\nSecret key: ' + FAKE_KEY + ' (Spaces don\'t matter.)\nI\'ll scan a bar code instead\nCode generated by app\nCancel Next';
const frameDoc = makeFrameDoc(framePool, frameBody);
makeEl('h1', 'Set up an authenticator app', {}, framePool);
makeEl('div', 'Account name:', {}, framePool);
makeEl('div', 'Microsoft:test.user123@outlook.com', {}, framePool);
makeEl('div', 'Secret key: ' + FAKE_KEY + ' (Spaces don\'t matter.)', {}, framePool);
makeEl('a', "I'll scan a bar code instead", { href: '#' }, framePool);
const k3lbl = makeEl('label', 'Code generated by app', {}, framePool);
const k3input = makeEl('input', '', { name: 'verificationCode', type: 'text' }, framePool);
k3lbl.appendChild(k3input);
makeEl('button', 'Cancel', {}, framePool);
makeEl('button', 'Next', {}, framePool);
makeEl('iframe', '', { src: 'https://account.live.com/proofs/EnableTfa', contentDocument: frameDoc });
r = E.twoFactorStep();
check('K3 framed key page: step key + key read', r.step === 'key' && r.key === FAKE_KEY_BARE, JSON.stringify({ step: r.step, key: r.key }));

// K4: qr guard — key visible but unreadable (dot separators), CantScan link present.
resetDom('account.live.com', '/proofs/EnableTfa',
  'Set up an authenticator app\nSecret key: QK7M.ZX2P.LM4N.9RTV\nI\'ll scan a bar code instead\nCode generated by app\nCancel Next');
makeEl('h1', 'Set up an authenticator app');
makeEl('div', 'Secret key: QK7M.ZX2P.LM4N.9RTV');
const k4cant = makeEl('a', "Can't scan the bar code", { href: '#' });
const k4lbl = makeEl('label', 'Code generated by app');
const k4input = makeEl('input', '', { name: 'verificationCode', type: 'text' });
k4lbl.appendChild(k4input);
makeEl('button', 'Cancel');
makeEl('button', 'Next');
r = E.twoFactorStep();
check('K4 qr guard: CantScan link NOT clicked while key text is visible', k4cant.clicked === false, 'clicked=' + k4cant.clicked);
check('K4 qr guard: keyUnreadable + keyDiag reported', r.keyUnreadable === true && !!r.keyDiag, JSON.stringify({ keyUnreadable: r.keyUnreadable, keyDiag: r.keyDiag }));

// R1: recovery page, Next = <input type="button">.
resetDom('account.live.com', '/proofs/EnableTfa',
  'Two-step verification is turned on\nIf you ever need to recover access to your account, this code will help. Print it or write it down.\nYour new code is ' + FAKE_RECOVERY + ' Print code');
const r1 = recoveryPageElements(ALL, 'input-button');
r = E.twoFactorStep();
check('R1 recovery Next (input[type=button]): clicked', r1.next.clicked === true && r.action === 'clickedRecoveryNext', JSON.stringify({ clicked: r1.next.clicked, action: r.action }));
check('R1 recovery Next (input[type=button]): code reported', r.recoveryCode === FAKE_RECOVERY, JSON.stringify({ recoveryCode: r.recoveryCode }));

// R2: recovery page, Next button labelled "Next →".
resetDom('account.live.com', '/proofs/EnableTfa',
  'Two-step verification is turned on\nIf you ever need to recover access to your account, this code will help. Print it or write it down.\nYour new code is ' + FAKE_RECOVERY + ' Print code');
const r2 = recoveryPageElements(ALL, 'text-arrow');
r = E.twoFactorStep();
check('R2 recovery Next ("Next →"): clicked', r2.next.clicked === true && r.action === 'clickedRecoveryNext', JSON.stringify({ clicked: r2.next.clicked, action: r.action }));

// R3: recovery page, no Next button at all.
resetDom('account.live.com', '/proofs/EnableTfa',
  'Two-step verification is turned on\nIf you ever need to recover access to your account, this code will help. Print it or write it down.\nYour new code is ' + FAKE_RECOVERY + ' Print code');
const r3 = recoveryPageElements(ALL, 'none');
r = E.twoFactorStep();
check('R3 recovery no Next: noAdvanceButton reported', r.noAdvanceButton === true, JSON.stringify({ noAdvanceButton: r.noAdvanceButton }));
check('R3 recovery no Next: code still reported', r.recoveryCode === FAKE_RECOVERY, JSON.stringify({ recoveryCode: r.recoveryCode }));

// R4: driver script passthrough of noAdvanceButton (same R3 page).
resetDom('account.live.com', '/proofs/EnableTfa',
  'Two-step verification is turned on\nIf you ever need to recover access to your account, this code will help. Print it or write it down.\nYour new code is ' + FAKE_RECOVERY + ' Print code');
recoveryPageElements(ALL, 'none');
r = runTwoFactor('account.live.com', '/proofs/EnableTfa', 'test.user123@outlook.com');
check('R4 driver script: noAdvanceButton reaches the C# result', r.noAdvanceButton === true, JSON.stringify({ noAdvanceButton: r.noAdvanceButton }));

// N1: notice page inside a same-origin iframe.
resetDom('signup.live.com', '/',
  'Create your account');
makeEl('h1', 'Create your account');
const nFramePool = [];
const nFrameDoc = makeFrameDoc(nFramePool, 'A quick note about your Microsoft account\nYour account is almost ready. OK');
makeEl('h2', 'A quick note about your Microsoft account', {}, nFramePool);
makeEl('div', 'Your account is almost ready.', {}, nFramePool);
const nOk = makeEl('button', 'OK', {}, nFramePool);
makeEl('iframe', '', { src: 'https://signup.live.com/', contentDocument: nFrameDoc });
r = runFill('signup.live.com', '/', false);
check('N1 framed notice: OK clicked', nOk.clicked === true, 'clicked=' + nOk.clicked);
check('N1 framed notice: noticeClicked reported', r.noticeClicked === true, JSON.stringify({ step: r.step, noticeClicked: r.noticeClicked }));

// N2 regression: top-document notice still works.
resetDom('signup.live.com', '/',
  'A quick note about your Microsoft account\nYour account is almost ready. OK');
makeEl('h2', 'A quick note about your Microsoft account');
makeEl('div', 'Your account is almost ready.');
const n2Ok = makeEl('button', 'OK');
r = runFill('signup.live.com', '/', false);
check('N2 top-doc notice: OK clicked (regression)', n2Ok.clicked === true && r.noticeClicked === true, JSON.stringify({ clicked: n2Ok.clicked, noticeClicked: r.noticeClicked }));

// D1: 'unknown' wizard page -> diag (step/url/keyDiag/frames) to the driver.
resetDom('account.live.com', '/proofs/EnableTfa',
  'Set up an authenticator app\nChoose how to set up your authenticator.');
makeEl('h1', 'Something else');
r = runTwoFactor('account.live.com', '/proofs/EnableTfa', 'test.user123@outlook.com');
check('D1 unknown wizard: diag carries step + frames', typeof r.diag === 'string' && r.diag.includes('step=unknown') && r.diag.includes('frames='), JSON.stringify({ diag: r.diag }));
check('D1 unknown wizard: keyUnreadable reported', r.keyUnreadable === true, JSON.stringify({ keyUnreadable: r.keyUnreadable }));

console.log(`test-v052-2fa: ${pass} passed, ${fail} failed (tree: ${root})`);
process.exit(fail ? 1 : 0);
