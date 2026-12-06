// v0.54 repro: the live 2026-12-06 pages that v0.53 failed on
// (installed browsers, lindamartinez397 + linda.martinez149):
// the 2FA wizard lands on login.live.com/login.srf (RE-AUTH) and the
// engine only pauses "twofactor-help" forever; the notice never
// advances (no notice line at all); account 2 is treated as done
// when account 1 finishes; identical diag lines log twice
// (13:54:31 + 13:54:33, same hash 4a04e00); the half-loaded page
// body is JS-bundle script text.
//
//   R1  re-auth sign-in, password field pre-filled -> engine fills
//       nothing new, clicks Next, action 'signedInPassword'
//   R1b re-auth sign-in, password field empty -> engine writes the
//       password, clicks Next, action 'signedInPassword'
//   R2  re-auth sign-in, challenge page (captcha) -> challenge
//       reported, nothing filled, nothing clicked; the driver still
//       reports needSignIn (pause)
//   R3  CONTROL (passes on v0.53 too): after sign-in, EnableTfa
//       key page -> step 'key', key read, no re-auth needed (the
//       wizard continues). The key page itself was already readable;
//       the fix is getting PAST the sign-in (R1/R1b/R4).
//   R4  re-auth sign-in, email-only page -> email filled, Next
//       clicked, action 'signedInEmail'
//   B1  bulk two-account gating (C# static): every FinishBulk call
//       site requires !BulkTwoFactorPending(); the queue refuses a
//       running email; 2FA wiring is guarded against double
//       subscription
//   B2  engine per-account isolation: a diag suppressed as a repeat
//       is re-logged after twoFactorSessionStart (a new wizard)
//   N1  notice modal over a page with a visible password field ->
//       'notice' (strict overlay wins over the field step), OK clicked
//   N2  notice variant with NO heading: a sole OK inside a
//       [role="dialog"] + a background Next button -> 'notice', the
//       dialog's OK clicked (whole-page scan would veto on Next)
//   N3  GUARD: OK + Cancel as background buttons (no dialog) -> NOT
//       a notice, OK not clicked (passes on v0.53 too)
//   D1  identical consecutive diag -> one line (second tick: diag ''
//       + diagRepeat true)
//   D2  JS-bundle body -> diag says '[loading]', no script noise
//
// Every case must FAIL on the v0.53 tree and PASS on v0.54 (N3 is
// the deliberate exception: a guard, it passes on both; R3 is a
// control, it passes on both too).
// Secrets in this file are FAKE (test.user123, FakePass1!, QK7M
// ZX2P LM4N 9RTV) — never a real key/code/password.
//
// Usage: node scripts/test-v054-2fa.js [--tree <dir>]
//        --tree defaults to the repo root (this tree). Pass the
//        v0.53 tree (release tag checkout / staged v0.53-push files)
//        to prove the cases FAIL there.
// Same stub style as test-v051-notice.js. Exit 1 on any failure.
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
function clearSettling() { if (typeof E.twoFactorSessionStart === 'function') { try { E.twoFactorSessionStart(0); } catch (_) {} } }

// Fake credentials only — never a real password/key.
const FAKE_EMAIL = 'test.user123@outlook.com';
const FAKE_PASS = 'FakePass1!';
const SIGNIN_BODY = 'Sign in | Sign in Use your Microsoft account. Email or phone number Forgot your username? Next New to Microsoft? Create an account Help and feedback Terms of use Privacy and cookies Use private browsing if this is not your device. Learn more';

function signinPageElements(pwValue) {
  // login.live.com/login.srf, live 2026-12-06 capture text.
  makeEl('h1', 'Sign in');
  makeEl('input', '', { name: 'loginfmt', type: 'text', value: FAKE_EMAIL });
  const pw = makeEl('input', '', { name: 'passwd', type: 'password', value: pwValue || '' });
  const next = makeEl('button', 'Next', { type: 'submit' });
  return { pw, next };
}

// R1: re-auth sign-in, password field ALREADY holds the right value
// -> the engine clicks Next at once, action 'signedInPassword'.
// Runs FIRST: no write has happened yet, so clickNext's pacing
// (paceReady) is open and the click lands.
resetDom('login.live.com', '/login.srf', SIGNIN_BODY);
const r1 = signinPageElements(FAKE_PASS);
check('R1 re-auth API exists', typeof E.twoFactorSignIn === 'function', typeof E.twoFactorSignIn);
if (typeof E.twoFactorSignIn === 'function') {
  const out = E.twoFactorSignIn(FAKE_EMAIL, FAKE_PASS);
  check('R1 pre-filled password: action is signedInPassword', out.action === 'signedInPassword', JSON.stringify(out));
  check('R1 pre-filled password: Next clicked', r1.next.clicked === true, 'clicked=' + r1.next.clicked);
}

// R1b: re-auth sign-in, password field EMPTY -> the engine writes
// the account's own password, then clicks Next.
resetDom('login.live.com', '/login.srf', SIGNIN_BODY);
const r1b = signinPageElements('');
if (typeof E.twoFactorSignIn === 'function') {
  const out = E.twoFactorSignIn(FAKE_EMAIL, FAKE_PASS);
  check('R1b empty password: field filled', r1b.pw.value === FAKE_PASS, JSON.stringify({ value: r1b.pw.value }));
  check('R1b empty password: action is signedInPassword', out.action === 'signedInPassword', JSON.stringify(out));
  check('R1b empty password: Next clicked', r1b.next.clicked === true, 'clicked=' + r1b.next.clicked);
}

// R2: re-auth sign-in, challenge page (captcha iframe) -> the engine
// reports the challenge and fills/clicks NOTHING; the driver still
// reports needSignIn, so the C# side pauses with guidance.
resetDom('login.live.com', '/login.srf', SIGNIN_BODY);
const r2 = signinPageElements('');
makeEl('iframe', '', { src: 'https://example.com/captcha-challenge' });
if (typeof E.twoFactorSignIn === 'function') {
  const out = E.twoFactorSignIn(FAKE_EMAIL, FAKE_PASS);
  check('R2 challenge page: challenge reported', out.challenge === true, JSON.stringify(out));
  check('R2 challenge page: password NOT filled', r2.pw.value === '', JSON.stringify({ value: r2.pw.value }));
  check('R2 challenge page: Next NOT clicked', r2.next.clicked === false, 'clicked=' + r2.next.clicked);
}
clearSettling();
const r2d = runTwoFactor('login.live.com', '/login.srf', FAKE_EMAIL);
check('R2 challenge page: driver still reports needSignIn (pause)', r2d.needSignIn === true, JSON.stringify({ needSignIn: r2d.needSignIn }));

// R3: after the sign-in click, the wizard continues to EnableTfa —
// the key page reads as step 'key' with the key, no re-auth needed.
clearSettling();
resetDom('account.live.com', '/proofs/EnableTfa',
  'Set up an authenticator app\nEnter the following key into your authenticator app\nSecret key: ' + FAKE_KEY);
makeEl('h1', 'Set up an authenticator app');
makeEl('div', 'Enter the following key into your authenticator app');
makeEl('div', 'Secret key: ' + FAKE_KEY);
const r3 = runTwoFactor('account.live.com', '/proofs/EnableTfa', FAKE_EMAIL);
check('R3 after sign-in: wizard step is key', r3.step === 'key', JSON.stringify({ step: r3.step }));
check('R3 after sign-in: no re-auth needed', r3.needSignIn !== true, JSON.stringify({ needSignIn: r3.needSignIn }));
check('R3 after sign-in: key read', typeof r3.key === 'string' && r3.key !== '', JSON.stringify({ key: typeof r3.key }));

// R4: re-auth sign-in, email-only page (Microsoft asks email first,
// password on the next screen) -> email filled, Next clicked.
resetDom('login.live.com', '/login.srf', SIGNIN_BODY);
makeEl('h1', 'Sign in');
const r4em = makeEl('input', '', { name: 'loginfmt', type: 'text', value: '' });
const r4next = makeEl('button', 'Next', { type: 'submit' });
if (typeof E.twoFactorSignIn === 'function') {
  const out = E.twoFactorSignIn(FAKE_EMAIL, FAKE_PASS);
  check('R4 email-only page: action is signedInEmail', out.action === 'signedInEmail', JSON.stringify(out));
  check('R4 email-only page: email filled', r4em.value === FAKE_EMAIL, JSON.stringify({ value: r4em.value }));
  check('R4 email-only page: Next clicked', r4next.clicked === true, 'clicked=' + r4next.clicked);
}

// B1: bulk two-account gating (C# static check — the batch must not
// finish while any bulk account's 2FA wizard is running or queued;
// live 2026-12-06: account 2 treated as done when account 1
// finished). Every FinishBulk() call site must require
// !BulkTwoFactorPending().
const mainWinPath = path.join(root, 'src', 'OutlookAccountManager', 'MainWindow.xaml.cs');
const mainWin = fs.readFileSync(mainWinPath, 'utf8');
check('B1 BulkTwoFactorPending helper exists', mainWin.indexOf('bool BulkTwoFactorPending()') !== -1, 'helper missing');
const finishSites = mainWin.split('\n').filter(l => l.indexOf('FinishBulk();') !== -1);
const ungated = finishSites.filter(l => l.indexOf('BulkTwoFactorPending') === -1);
check('B1 every FinishBulk call site gated on !BulkTwoFactorPending', finishSites.length > 0 && ungated.length === 0,
  JSON.stringify({ sites: finishSites.length, ungated: ungated.length }));
check('B1 queue refuses a running email', mainWin.indexOf('string.Equals(target.Email, _twoFactorRunningEmail') !== -1, 'running-email guard missing');
check('B1 2FA wiring guarded against double subscription', mainWin.indexOf('_twoFactorWiredSessions.Add') !== -1, 'wire guard missing');

// N1: notice modal over a page with a visible password field -> the
// STRICT overlay wins over the field step (live 2026-12-06: no
// notice line at all — the old code read the field step and the OK
// was never clicked).
resetDom('signup.live.com', '/',
  'A quick note about your Microsoft account. Your account is ready. OK');
makeEl('h2', 'A quick note about your Microsoft account');
makeEl('input', '', { name: 'passwd', type: 'password', value: '' });
const n1Ok = makeEl('button', 'OK');
const rN1 = runFill('signup.live.com', '/', false);
check('N1 notice over a field page: step is notice', rN1.step === 'notice', JSON.stringify({ step: rN1.step }));
check('N1 notice over a field page: OK clicked', n1Ok.clicked === true, 'clicked=' + n1Ok.clicked);
check('N1 notice over a field page: noticeClicked reported', rN1.noticeClicked === true, JSON.stringify({ noticeClicked: rN1.noticeClicked }));

// N2: notice variant with NO heading — a sole OK inside a
// [role="dialog"] + a background Next button -> 'notice', the
// dialog's OK clicked. The old whole-page scan vetoed on the
// background Next and never fired.
resetDom('signup.live.com', '/',
 'Something happened. Please continue. OK Next');
makeEl('h1', 'Something happened');
const n2Dlg = makeEl('div', '', { role: 'dialog' });
const n2Ok = makeEl('button', 'OK');
n2Dlg.appendChild(n2Ok);
makeEl('button', 'Next');
const rN2 = runFill('signup.live.com', '/', false);
check('N2 dialog-tier OK: step is notice', rN2.step === 'notice', JSON.stringify({ step: rN2.step }));
check('N2 dialog-tier OK: dialog OK clicked', n2Ok.clicked === true, 'clicked=' + n2Ok.clicked);

// N3 GUARD: OK + Cancel as background buttons (no dialog) -> NOT a
// notice, OK not clicked. Passes on v0.53 too — the fallback must
// not over-fire.
resetDom('signup.live.com', '/',
  'Your account is ready. You can now use your Microsoft account. OK Cancel');
makeEl('h1', 'Your account is ready');
makeEl('div', 'You can now use your Microsoft account.');
const n3Ok = makeEl('button', 'OK');
makeEl('button', 'Cancel');
const rN3 = runFill('signup.live.com', '/', false);
check('N3 guard OK + Cancel: NOT a notice', rN3.step !== 'notice', JSON.stringify({ step: rN3.step }));
check('N3 guard OK + Cancel: OK not clicked', n3Ok.clicked === false, 'clicked=' + n3Ok.clicked);

// D1: identical consecutive diag = ONE line (live 2026-12-06:
// 13:54:31 + 13:54:33, same hash). Second tick: diag '' + repeat.
clearSettling();
resetDom('account.live.com', '/proofs/EnableTfa',
  'Set up an authenticator app\nChoose how to set up your authenticator.');
makeEl('h1', 'Something else');
const d1a = runTwoFactor('account.live.com', '/proofs/EnableTfa', FAKE_EMAIL);
check('D1 first tick: diag present', typeof d1a.diag === 'string' && d1a.diag !== '', JSON.stringify({ diag: d1a.diag }));
check('D1 first tick: not a repeat', d1a.diagRepeat !== true, JSON.stringify({ diagRepeat: d1a.diagRepeat }));
const d1b = runTwoFactor('account.live.com', '/proofs/EnableTfa', FAKE_EMAIL);
check('D1 identical second tick: diag suppressed', d1b.diag === '', JSON.stringify({ diag: d1b.diag }));
check('D1 identical second tick: diagRepeat flagged', d1b.diagRepeat === true, JSON.stringify({ diagRepeat: d1b.diagRepeat }));

// B2: engine per-account isolation — a diag suppressed as a repeat
// is re-logged when a NEW wizard starts (session start clears the
// diag-once memory). Aged start, so the settling window is over and
// the normal diag returns, not the waiting one.
if (typeof E.twoFactorSessionStart === 'function') E.twoFactorSessionStart(Date.now() - 65000);
const b2 = runTwoFactor('account.live.com', '/proofs/EnableTfa', FAKE_EMAIL);
check('B2 session restart: suppressed diag re-logged', d1b.diagRepeat === true && b2.diag === d1a.diag && b2.diag !== '', JSON.stringify({ diag: b2.diag }));
check('B2 session restart: not a repeat', b2.diagRepeat !== true, JSON.stringify({ diagRepeat: b2.diagRepeat }));

// D2: JS-bundle body (half-loaded login.srf, live 2026-12-06 hash
// 4a04e00) -> the diag says '[loading]', no script noise.
clearSettling();
resetDom('login.live.com', '/login.srf',
  '(function(e,r){function n(e){return e}var t={};for(var o in t){n(o)}return t})();',
  'https://login.live.com/login.srf');
makeEl('h1', 'Sign in');
const d2 = runTwoFactor('login.live.com', '/login.srf', FAKE_EMAIL);
check('D2 JS-bundle body: diag says [loading]', typeof d2.diag === 'string' && d2.diag.indexOf('[loading]') !== -1, JSON.stringify({ diag: d2.diag }));
check('D2 JS-bundle body: no script noise in diag', typeof d2.diag === 'string' && d2.diag.indexOf('function(e,r)') === -1, JSON.stringify({ diag: d2.diag }));

console.log(`test-v054-2fa: ${pass} passed, ${fail} failed (tree: ${root})`);
process.exit(fail ? 1 : 0);
