// v0.54 repro: the live 2026-12-04 pages that v0.52 failed on
// (installed Edge, account jack.clarke35@outlook.com, confirmed
// v0.52 running): the engine never copied the key, never pasted a
// TOTP; the notice was again not accepted, nothing in the log.
//
//   S1  fresh session, choose-app page with no "Other" option ->
//       settling, NO needOther (v0.52: needOther at once — the
//       18 s pause)
//   S2  aged session (65 s), same page -> settling over, needOther
//       returns with its diag (control: the window ends, the flow
//       resumes)
//   S3  loading EnableTfa (unknown step) via the driver script,
//       fresh session -> settling + waiting diag, NO pause flag
//   N3  notice-variant wording (no "A quick note" phrase) + sole
//       OK button -> 'notice', OK clicked (v0.52: 'done', unclicked)
//   N4  same + a "Learn more" LINK -> OK still clicked (links never
//       count as advance controls)
//   N4b GUARD: OK + a second BUTTON (Cancel) -> NOT a notice, OK
//       not clicked (passes on v0.52 too — the fallback must not
//       over-fire)
//   R5  redaction: a body with a fake key / fake recovery code logs
//       only "[key]" / "[code]"; key-shaped prose survives
//   D2  diag carries the live-page capture + content hash; the hash
//       changes when the body text changes (same URL + step)
//   D3  diag URL carries no query string (no uaid session token)
//
// Every case must FAIL on the v0.52 tree and PASS on v0.54 (N4b is
// the deliberate exception: a guard, it passes on both).
// Secrets in this file are FAKE (test.user123, QK7M ZX2P LM4N 9RTV,
// ABCD1-EFGH2-IJKL3-MNOP4-QRST5) — never a real key/code.
//
// Usage: node scripts/test-v053-2fa.js [--tree <dir>]
//        --tree defaults to the repo root (this tree). Pass the
//        v0.52 tree (release tag checkout / staged v0.52-push files)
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
function clearSettling() { if (typeof E.twoFactorSessionStart === 'function') { try { E.twoFactorSessionStart(0); } catch (_) {} } }

// S1: fresh session, choose-app page with NO "Other" option -> the
// pause the engine would fire (needOther) is suppressed while
// settling (live 2026-12-04: the pause fired 18 s after start,
// possibly mid-redirect — the engine must keep ticking, not pause).
resetDom('account.live.com', '/proofs/EnableTfa',
  'How can Microsoft verify your identity?\nChoose how you want to verify.');
makeEl('h1', 'How can Microsoft verify your identity?');
if (typeof E.twoFactorSessionStart === 'function') E.twoFactorSessionStart();
let r = E.twoFactorStep();
check('S1 fresh session: step is choose-app', r.step === 'choose-app', JSON.stringify({ step: r.step }));
check('S1 fresh session: settling reported', r.settling === true, JSON.stringify({ settling: r.settling }));
check('S1 fresh session: NO needOther while settling', r.needOther !== true, JSON.stringify({ needOther: r.needOther }));
check('S1 fresh session: waiting diag, not a pause', typeof r.diag === 'string' && r.diag.indexOf('waiting for wizard to load') === 0, JSON.stringify({ diag: r.diag }));
clearSettling();

// S2: aged session (65 s), same page -> the window ends, needOther
// returns with its diag (control: the flow resumes after the
// window, it does not wait forever).
resetDom('account.live.com', '/proofs/EnableTfa',
  'How can Microsoft verify your identity?\nChoose how you want to verify.');
makeEl('h1', 'How can Microsoft verify your identity?');
check('S2 aged session: session-start API exists', typeof E.twoFactorSessionStart === 'function', typeof E.twoFactorSessionStart);
if (typeof E.twoFactorSessionStart === 'function') E.twoFactorSessionStart(Date.now() - 65000);
r = E.twoFactorStep();
check('S2 aged session: settling is over', r.settling !== true, JSON.stringify({ settling: r.settling }));
check('S2 aged session: needOther returns', r.needOther === true, JSON.stringify({ needOther: r.needOther, step: r.step }));
check('S2 aged session: diag names the stuck step', typeof r.diag === 'string' && r.diag.indexOf('step=choose-app') === 0, JSON.stringify({ diag: r.diag }));
clearSettling();

// S3: loading EnableTfa (unknown step) via the driver script, fresh
// session -> settling + waiting diag, NO pause flag reaches C#.
resetDom('account.live.com', '/proofs/EnableTfa',
  'Set up an authenticator app\nChoose how to set up your authenticator.');
makeEl('h1', 'Something else');
if (typeof E.twoFactorSessionStart === 'function') E.twoFactorSessionStart();
r = runTwoFactor('account.live.com', '/proofs/EnableTfa', 'test.user123@outlook.com');
check('S3 driver: settling reaches the C# result', r.settling === true, JSON.stringify({ settling: r.settling }));
check('S3 driver: waiting diag reaches the C# result', typeof r.diag === 'string' && r.diag.indexOf('waiting for wizard to load') === 0, JSON.stringify({ diag: r.diag }));
check('S3 driver: NO pause flag while settling', r.needOther !== true && r.needSignIn !== true && r.needIdentity !== true && r.needCode !== true, JSON.stringify({ needOther: r.needOther, needSignIn: r.needSignIn, needIdentity: r.needIdentity, needCode: r.needCode }));
clearSettling();

// N3: notice-variant wording (no "A quick note" phrase) + sole OK
// button -> 'notice', OK clicked. Live 2026-12-04: the notice was
// again not accepted, nothing in the log.
resetDom('account.microsoft.com', '/',
  'Your account is ready. You can now use your Microsoft account. OK');
makeEl('h1', 'Your account is ready');
makeEl('div', 'You can now use your Microsoft account.');
const n3Ok = makeEl('button', 'OK');
r = runFill('account.microsoft.com', '/', false);
check('N3 variant notice: step is notice', r.step === 'notice', JSON.stringify({ step: r.step }));
check('N3 variant notice: OK clicked', n3Ok.clicked === true, 'clicked=' + n3Ok.clicked);
check('N3 variant notice: noticeClicked reported', r.noticeClicked === true, JSON.stringify({ noticeClicked: r.noticeClicked }));
check('N3 variant notice: diag carries the page words', typeof r.noticeDiag === 'string' && r.noticeDiag.indexOf('Your account is ready') !== -1, JSON.stringify({ noticeDiag: r.noticeDiag }));

// N4: same + a "Learn more" LINK -> OK still clicked (links never
// count as advance controls).
resetDom('account.microsoft.com', '/',
  'Your account is ready. You can now use your Microsoft account. Learn more OK');
makeEl('h1', 'Your account is ready');
makeEl('div', 'You can now use your Microsoft account.');
makeEl('a', 'Learn more', { href: '#' });
const n4Ok = makeEl('button', 'OK');
r = runFill('account.microsoft.com', '/', false);
check('N4 OK + Learn more link: step is notice', r.step === 'notice', JSON.stringify({ step: r.step }));
check('N4 OK + Learn more link: OK clicked', n4Ok.clicked === true, 'clicked=' + n4Ok.clicked);

// N4b GUARD: OK + a second BUTTON (Cancel) -> NOT a notice, OK not
// clicked. Passes on v0.52 too — the fallback must not over-fire.
resetDom('signup.live.com', '/',
  'Your account is ready. You can now use your Microsoft account. OK Cancel');
makeEl('h1', 'Your account is ready');
makeEl('div', 'You can now use your Microsoft account.');
const n4bOk = makeEl('button', 'OK');
makeEl('button', 'Cancel');
r = runFill('signup.live.com', '/', false);
check('N4b guard OK + Cancel: NOT a notice', r.step !== 'notice', JSON.stringify({ step: r.step }));
check('N4b guard OK + Cancel: OK not clicked', n4bOk.clicked === false, 'clicked=' + n4bOk.clicked);

// R5: redaction — a body with a fake key / fake recovery code logs
// only "[key]" / "[code]"; key-shaped prose survives.
check('R5 redaction API exists', typeof E.redactSecretsInText === 'function', typeof E.redactSecretsInText);
if (typeof E.redactSecretsInText === 'function') {
  const redKey = E.redactSecretsInText('Your secret key is ' + FAKE_KEY + ' keep it safe');
  check('R5a fake key redacted to [key]', redKey.indexOf('[key]') !== -1 && redKey.indexOf('QK7M') === -1, JSON.stringify({ redacted: redKey }));
  const redCode = E.redactSecretsInText('Your new code is ' + FAKE_RECOVERY + ' print it');
  check('R5b fake recovery code redacted to [code]', redCode.indexOf('[code]') !== -1 && redCode.indexOf('ABCD1') === -1, JSON.stringify({ redacted: redCode }));
  const redProse = E.redactSecretsInText('Enter the code with your auth app');
  check('R5c key-shaped prose survives', redProse === 'Enter the code with your auth app', JSON.stringify({ redacted: redProse }));
}

// D2: diag carries the live-page capture + content hash; the hash
// changes when the body text changes (same URL + step).
clearSettling();
resetDom('account.live.com', '/proofs/EnableTfa',
  'Set up an authenticator app\nChoose how to set up your authenticator.');
makeEl('h1', 'Something else');
r = runTwoFactor('account.live.com', '/proofs/EnableTfa', 'test.user123@outlook.com');
const d2a = r.diag || '';
const hashA = (d2a.match(/hash=([0-9a-f]{8})/) || [])[1] || '';
check('D2 diag carries the capture + hash', d2a.indexOf('hash=') !== -1 && d2a.indexOf('text="') !== -1 && d2a.indexOf('Choose how to set up') !== -1, JSON.stringify({ diag: d2a }));
resetDom('account.live.com', '/proofs/EnableTfa',
  'Set up an authenticator app\nPick a different way to continue.');
makeEl('h1', 'Something else');
r = runTwoFactor('account.live.com', '/proofs/EnableTfa', 'test.user123@outlook.com');
const d2b = r.diag || '';
const hashB = (d2b.match(/hash=([0-9a-f]{8})/) || [])[1] || '';
check('D2 hash changes when the body text changes', hashA !== '' && hashB !== '' && hashA !== hashB, JSON.stringify({ hashA, hashB }));

// D3: diag URL carries no query string (no uaid session token).
clearSettling();
resetDom('account.live.com', '/proofs/EnableTfa',
  'Set up an authenticator app\nChoose how to set up your authenticator.',
  'https://account.live.com/proofs/EnableTfa?uaid=ABCDEF123456&lang=en-US');
makeEl('h1', 'Something else');
r = runTwoFactor('account.live.com', '/proofs/EnableTfa', 'test.user123@outlook.com');
check('D3 diag URL has no query string', typeof r.diag === 'string' && r.diag.indexOf('uaid') === -1 && r.diag.indexOf('?') === -1, JSON.stringify({ diag: r.diag }));
check('D3 diag URL still names the page', typeof r.diag === 'string' && r.diag.indexOf('https://account.live.com/proofs/EnableTfa') !== -1, JSON.stringify({ diag: r.diag }));

console.log(`test-v053-2fa: ${pass} passed, ${fail} failed (tree: ${root})`);
process.exit(fail ? 1 : 0);
