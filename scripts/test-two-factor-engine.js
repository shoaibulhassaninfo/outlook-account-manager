'use strict';
// Node test for the 2FA wizard functions in extension/fill-engine.js
// (v0.16 Task 5). Same DOM-stub pattern as scripts/test-dob-fill.js:
// the engine is loaded in Node with a hand-rolled fake DOM, then the
// 2FA functions are driven against fake Microsoft wizard screens.
// Run: node scripts/test-two-factor-engine.js   (exit 0 = all pass)
const path = require('path');

let pass = 0, fail = 0;
function check(cond, label) {
  if (cond) { pass++; console.log('PASS ' + label); }
  else { fail++; console.log('FAIL ' + label); }
}

// ---------- fake DOM ----------
const ALL = [];
let BODY_TEXT = '';
function matchOne(el, sel) {
  if (!el || typeof sel !== 'string') return false;
  let s = sel.trim().replace(/\s+/g, ' ');
  if (s === '*') return true;
  // Leading tag name (span, div, code, input, button, h1, ...).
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
// v0.25 (Item 10): controllable clock — the engine's Can't-scan
// re-click guard (10 s) would otherwise make every QR case after
// the first see "waiting" instead of a click: the cases run
// milliseconds apart in one process, while real ticks are 2 s
// apart. Each resetDom advances the clock past the guard.
let fakeNow = Date.now();
Date.now = () => fakeNow;

function resetDom(hostname, pathname) {
  ALL.length = 0;
  BODY_TEXT = '';
  fakeNow += 11000; // past the 10 s Can't-scan re-click guard
  global.window.location = { hostname: hostname || 'account.microsoft.com', pathname: pathname || '/security' };
  global.document.body.innerText = '';
}
global.window = {
  location: { hostname: 'account.microsoft.com', pathname: '/security' },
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
function link(text, attrs) { return makeEl('a', text, attrs); }
function div(text, attrs) { return makeEl('div', text, attrs); }
function input(attrs) { return makeEl('input', '', attrs); }

// ---------- cases ----------

// 1. Choose-app step: "Other" is clicked.
resetDom(); heading('How can Microsoft verify your identity');
bodyText('How can Microsoft verify your identity');
btn('An app'); const other = btn('Other');
let r = E.twoFactorStep();
check(r.step === 'choose-app' && r.action === 'clickedOther' && other.clicked, 'choose-app: "Other" clicked');

// 2. Choose-app step: new wizard variant "I want to use a different authenticator app".
resetDom(); heading('Set up an authenticator app');
bodyText('How can Microsoft verify your identity');
const diff = btn('I want to use a different authenticator app');
r = E.twoFactorStep();
check(r.step === 'choose-app' && r.action === 'clickedOther' && diff.clicked, 'choose-app: "different authenticator app" clicked');

// 3. Choose-app step WITHOUT "Other": pause, never click Authenticator.
resetDom(); heading('How can Microsoft verify your identity');
bodyText('How can Microsoft verify your identity');
btn('An app'); btn('Android'); btn('iPhone'); const getIt = btn('Get it now');
r = E.twoFactorStep();
check(r.step === 'choose-app' && r.needOther === true && !getIt.clicked && ALL.every((e) => !e.clicked),
  'choose-app without Other: needOther, nothing clicked (no Get it now)');

// 4. QR step: "Can't scan the QR code?" clicked.
resetDom(); heading('Scan the QR code');
bodyText('Scan the QR code with your authenticator app');
const cant = link("Can't scan the QR code?");
r = E.twoFactorStep();
check(r.step === 'qr' && r.action === 'clickedCantScan' && cant.clicked, 'qr: "Can\'t scan the QR code?" clicked');

// 5. QR step variant: "I can't scan the code".
resetDom(); heading('Scan the QR code'); bodyText('Scan the QR code');
const cant2 = link("I can't scan the code");
r = E.twoFactorStep();
check(r.step === 'qr' && cant2.clicked, 'qr: "I can\'t scan the code" clicked');

// 6. QR step variant: "I do not see a key".
resetDom(); heading('Scan the QR code'); bodyText('Scan the QR code');
const cant3 = link('I do not see a key');
r = E.twoFactorStep();
check(r.step === 'qr' && cant3.clicked, 'qr: "I do not see a key" clicked');

// 7. Key reveal: spaced secret read, normalised.
resetDom(); heading('Set up your authenticator app');
bodyText('Enter the secret key manually if you cannot scan the code');
div('ABCD EFGH IJKL MNOP');
check(E.twoFactorReadKey() === 'ABCDEFGHIJKLMNOP', 'key: spaced secret read as ABCDEFGHIJKLMNOP');
r = E.twoFactorStep();
check(r.step === 'key' && r.key === 'ABCDEFGHIJKLMNOP', 'key: step key with key returned');

// 8. Key reveal: dashed spelling normalised the same way.
resetDom(); heading('Set up your authenticator app');
bodyText('Enter the secret key manually');
div('ABCD-EFGH-IJKL-MNOP');
check(E.twoFactorReadKey() === 'ABCDEFGHIJKLMNOP', 'key: dashed secret normalised');

// 9. Key guard: a long text blob is NOT taken as the key.
resetDom(); heading('Set up your authenticator app');
bodyText('Enter the secret key manually');
div('Some long help text that happens to mention ABCD EFGH IJKL MNOP inside a paragraph of more than eighty characters of filler words and more filler here.');
check(E.twoFactorReadKey() === '', 'key: long blob ignored (short-element guard)');

// 10. Verify-code step: code filled, Next clicked.
resetDom(); heading('Enter the code');
bodyText('Enter the code from your authenticator app');
const codeIn = input({ name: 'verificationCode', inputmode: 'numeric' });
const next = btn('Next');
r = E.twoFactorStep();
check(r.step === 'verify-code' && r.needCode === true, 'verify-code: step detected, needCode');
const ok = E.twoFactorEnterCode('123456');
check(ok === true && codeIn.value === '123456' && next.clicked, 'verify-code: 123456 filled and Next clicked');

// 11. Verify-code: wrong format refused.
resetDom(); heading('Enter the code'); bodyText('Enter the code from your authenticator app');
const codeIn2 = input({ name: 'verificationCode', inputmode: 'numeric' });
check(E.twoFactorEnterCode('123') === false && codeIn2.value === '', 'verify-code: 3-digit code refused, field untouched');
check(E.twoFactorEnterCode('abcdef') === false, 'verify-code: non-digit code refused');

// 12. Recovery code step: dashed code read.
resetDom(); heading('Save your recovery code');
bodyText('Save your recovery code somewhere safe');
div('ABCDE-FGHIJ-KLMNO-PQRST-UVWXY');
check(E.twoFactorReadRecoveryCode() === 'ABCDE-FGHIJ-KLMNO-PQRST-UVWXY', 'recovery: dashed code read');
r = E.twoFactorStep();
check(r.step === 'recovery' && r.recoveryCode === 'ABCDE-FGHIJ-KLMNO-PQRST-UVWXY', 'recovery: step recovery with code');

// 13. Done step.
resetDom(); heading('Two-step verification is on');
bodyText('Two-step verification is on for your account');
r = E.twoFactorStep();
check(r.step === 'done' && r.done === true, 'done: wizard complete detected');

// 14. Identity-verify step: pause, never auto-filled.
resetDom(); heading('Verify your identity');
bodyText('We sent a code to your email');
input({ name: 'code', inputmode: 'numeric' });
r = E.twoFactorStep();
check(r.step === 'identity' && r.needIdentity === true, 'identity: step detected, needIdentity (pause)');

// 16. Update 3: exact live text "set up a different Authenticator app"
// is clicked; "Get it now" (Microsoft Authenticator) is NEVER clicked.
resetDom(); heading('Set up an authenticator app');
bodyText('How can Microsoft verify your identity');
const diff3 = link('set up a different Authenticator app'); const getIt3 = btn('Get it now');
r = E.twoFactorStep();
check(r.step === 'choose-app' && r.action === 'clickedOther' && diff3.clicked && !getIt3.clicked,
  'update3: "set up a different Authenticator app" clicked, "Get it now" NOT clicked');

// 17. Update 4: "Set it up" button after the different-app link.
resetDom(); heading('Set up your authenticator app'); bodyText('Set up your authenticator app');
const setupBtn = btn('Set it up');
r = E.twoFactorStep();
check(r.step === 'setup-app' && r.action === 'clickedSetupApp' && setupBtn.clicked, 'update4: "Set it up" clicked');

// 18. Update 4 fallback: no "Set it up" — the page's own Next is used,
// but ONLY on the authenticator-setup page (heading-gated).
resetDom(); heading('Set up your authenticator app'); bodyText('Set up your authenticator app');
const setupNext = btn('Next');
r = E.twoFactorStep();
check(r.step === 'setup-app' && r.action === 'clickedSetupApp' && setupNext.clicked, 'update4: Next fallback clicked on setup page');

// 19. Update 5: QR page WITH a code input — still 'qr' (Can't scan),
// never mis-detected as 'verify-code'.
resetDom(); heading('Scan the QR code'); bodyText('Scan the QR code with your authenticator app');
const cant5 = link("Can't scan the QR code?");
input({ name: 'verificationCode', inputmode: 'numeric' });
r = E.twoFactorStep();
check(r.step === 'qr' && r.action === 'clickedCantScan' && cant5.clicked, 'update5: QR page with code input still qr, Can\'t scan clicked');

// 20. Update 5: key page WITH a code input — 'key' + needCode (the TOTP
// is entered on THIS page, not on a verify step that never comes).
resetDom(); heading('Set up your authenticator app');
bodyText('Enter the secret key manually if you cannot scan the code');
div('ABCD EFGH IJKL MNOP');
input({ name: 'verificationCode', inputmode: 'numeric' });
r = E.twoFactorStep();
check(r.step === 'key' && r.key === 'ABCDEFGHIJKLMNOP' && r.needCode === true, 'update5: key page with code input returns key + needCode');

// 21. Update 6 step 3: recovery page WITH Next — code reported AND Next
// clicked (the wizard finishes Next, Next, Finish instead of sitting).
resetDom(); heading('Save your recovery code');
bodyText('Save your recovery code somewhere safe');
div('ABCDE-FGHIJ-KLMNO-PQRST-UVWXY');
const recNext = btn('Next');
r = E.twoFactorStep();
check(r.step === 'recovery' && r.recoveryCode === 'ABCDE-FGHIJ-KLMNO-PQRST-UVWXY' && r.action === 'clickedRecoveryNext' && recNext.clicked,
  'update6: recovery page reports code and clicks Next');

// 22. Update 6 step 3: finishing page (done-heading + Finish) —
// 'finishing', Finish clicked (not 'done' while a click is still owed).
resetDom(); heading('Two-step verification is on');
bodyText('Two-step verification is on for your account');
const finBtn = btn('Finish');
r = E.twoFactorStep();
check(r.step === 'finishing' && r.action === 'clickedFinish' && finBtn.clicked, 'update6: finishing page clicks Finish');

// 23. Update 6 step 4: /additional + "Generate a new code" —
// 'recovery-generate'. The body ALSO says "Two-step verification is
// on", so this proves the /additional check runs BEFORE the 'done'
// check (without that order the page would read as done).
resetDom('account.live.com', '/proofs/manage/additional');
heading('Additional security');
bodyText('Two-step verification is on for your account. Recovery code — Generate a new code');
const genBtn = btn('Generate a new code');
r = E.twoFactorStep();
check(r.step === 'recovery-generate' && r.action === 'clickedGenerateRecovery' && genBtn.clicked,
  'update6: /additional "Generate a new code" clicked (ordering: not done)');

// 24. v0.37 (Item 4): "Two-step verification is turned on" page
// shows the recovery code as "Your new code is …" — it IS the
// recovery step (save first), not 'finishing' (which would click Next
// and lose the once-shown code forever).
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Two-step verification is turned on');
bodyText('Two-step verification is turned on If you ever need to recover access to your account, this code will help you get back in. Your new code is ABCD-EFGH-IJKL Print code');
div('ABCD-EFGH-IJKL');
const recNext2 = btn('Next');
r = E.twoFactorStep();
check(r.step === 'recovery' && r.recoveryCode === 'ABCD-EFGH-IJKL' && r.action === 'clickedRecoveryNext' && recNext2.clicked,
  'v0.37: "turned on" page reports the recovery code and clicks Next (not lost)');

// 25. v0.37 (Item 4): app-password tail page — 'app-password', Next clicked.
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Set up your smart phone with an app password');
bodyText('Set up your smart phone with an app password If you don\'t sync your Outlook.com email with any of the above devices, tap or click Next.');
const appNext = btn('Next');
r = E.twoFactorStep();
check(r.step === 'app-password' && r.action === 'clickedAppPasswordNext' && appNext.clicked,
  'v0.37: app-password page clicks Next');

// 26. v0.37 (Item 4): final Finish page ("Some other apps…") —
// 'finishing', Finish clicked (not 'unknown').
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Some other apps and devices need an app password too');
bodyText('Some other apps and devices need an app password too');
const finBtn2 = btn('Finish');
r = E.twoFactorStep();
check(r.step === 'finishing' && r.action === 'clickedFinish' && finBtn2.clicked,
  'v0.37: Finish page clicks Finish');

// 27. v0.37 (Item 5): done page with NO advance button — 'done'
// (the driver completes, and the tab auto-closes after it).
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Two-step verification is turned on');
bodyText('Two-step verification is turned on Your account is more secure');
r = E.twoFactorStep();
check(r.step === 'done' && r.done === true,
  'v0.37: done page (no button) reports done');

// 28. v0.37 (Item 4, negative): a dash-grouped code on an unrelated
// page is NOT read as a recovery code (no recovery/new-code context).
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Your order');
bodyText('Your order ABCD-EFGH-IJKL has shipped');
div('ABCD-EFGH-IJKL');
check(E.twoFactorReadRecoveryCode() === '',
  'v0.37: unrelated dash-grouped code is not a recovery code');

// 29. v0.40 (Item 5, link 2 — DEADLOCK): the key page shows the key
// but NO code input — the code input only appears after this page's
// Next. Before the fix NOTHING clicked Next on a 'key' step.
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Set up your authenticator app');
bodyText('Set up your authenticator app Enter the following key into your authenticator app ABCD EFGH IJKL MNOP');
div('ABCD EFGH IJKL MNOP');
const keyNextBtn = btn('Next');
r = E.twoFactorStep();
check(r.step === 'key' && r.action === 'clickedKeyNext' && r.key === 'ABCDEFGHIJKLMNOP' && keyNextBtn.clicked,
  'v0.40: key page with NO code input clicks Next (was a deadlock)');

// 30. v0.40 (Item 5, link 1): the manual key is held in a readonly
// <input> value, not in a div/span — and the page wording is "Enter
// the following key into your authenticator app" (no "secret" /
// "manual setup" / "enter the code" anywhere).
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Set up your authenticator app');
bodyText('Set up your authenticator app Enter the following key into your authenticator app');
input({ type: 'text', value: 'ABCD EFGH IJKL MNOP', readonly: '' });
r = E.twoFactorStep();
check(r.step === 'key' && r.key === 'ABCDEFGHIJKLMNOP',
  'v0.40: manual key held in an input value is read (no "secret" wording)');

// 31. v0.40 (Item 5, link 1): split-group key — each group in its own
// element, no single element holds the full key.
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Set up your authenticator app');
bodyText('Set up your authenticator app Enter the key manually ABCD EFGH IJKL MNOP');
div('ABCD'); div('EFGH'); div('IJKL'); div('MNOP');
r = E.twoFactorStep();
check(r.step === 'key' && r.key === 'ABCDEFGHIJKLMNOP',
  'v0.40: split-group key (one group per element) is read via the body fallback');

// 32. v0.40 (Item 5, link 4): twoFactorEnterCode with a STALE code in
// the input — the fresh code must REPLACE it, never click Next on
// the expired one.
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Enter the code generated by your authenticator app');
bodyText('Enter the code generated by your authenticator app');
const staleCodeInput = input({ type: 'text', name: 'verificationCode', value: '111111' });
const verifyBtn = btn('Verify');
check(E.twoFactorEnterCode('222222') === true && staleCodeInput.value === '222222' && verifyBtn.clicked,
  'v0.40: twoFactorEnterCode replaces a stale code and clicks Verify');

// 33. v0.40 (Item 5, link 3): "I can't scan the bar code" — the exact
// live wording — is found and clicked on the QR page.
resetDom('account.live.com', '/proofs/EnableTfa');
heading('Set up your authenticator app');
bodyText('Set up your authenticator app Scan the QR code');
const cantScanLink = link("I can't scan the bar code");
r = E.twoFactorStep();
check(r.step === 'qr' && r.action === 'clickedCantScan' && cantScanLink.clicked,
  'v0.40: "I can\'t scan the bar code" link is found and clicked');

console.log(`\nTwoFactorEngineTest: ${pass} passed, ${fail} failed`);
process.exit(fail ? 1 : 0);
