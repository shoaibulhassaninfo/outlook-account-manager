// Outlook Account Manager — SHARED auto-fill engine (v0.10).
// ONE canonical implementation of Microsoft's signup/login steps, used by
// BOTH hosts: the extension content script (content.js) AND the built-in
// browser (WebView2 injects this file and calls the same functions).
// Any future host (e.g. the emulator, when the user says "live karo")
// injects this same file — there is never a third copy of the logic.
//
// v0.09: press-and-hold human check is DETECTED (never automated —
// the user does the hold) so drivers pause with the right guidance;
// the "Help protect your account" recovery-email step is a full step
// (Add email -> fill stored recovery email -> Next -> OTP pause);
// username suffixes are ALWAYS 2-4 digits (strip trailing digits
// from the base first — "jenniferjohnson87"+"532" was 5 digits).
// Drivers keep WATCHING while paused (see content.js / BrowserWindow):
// when the challenge disappears, filling resumes by itself — Resume
// is only a manual fallback, never required.
//
// v0.10 (Task 6, CORRECTED per Shoaib 04:42 EST): the email field gets
// the FULL address EVERYWHERE — including signup's "Get a new email
// address" field (username@outlook.com, name to dot-com). His
// experience: typing the full address lets Microsoft pick the domain
// itself, while a bare username errors ("enter the full email"). The
// old username-only-on-signup rule was WRONG and is replaced by this.
// After filling, the domain selector is NEVER touched (v0.29,
// Item 11): the full address carries the domain and Microsoft
// picks it from the value. The old ensureDomainOutlook drive
// opened the domain dropdown and cleared the typed email
// (type→clear loop) — deleted, see the domain-selector section.
//
// v0.14 (Task 4): the recovery step can be SKIPPED (setting default
// ON): the engine clicks the page's "Skip for now" / "I'll do this
// later" control when one exists and reports recoverySkipped; when
// Microsoft offers no skip control it pauses with guidance
// (needRecoverySkipManual) instead of clicking "Add email" or filling
// anything. v0.25 (Item 6 update): the skip applies ONLY when NO
// recovery email was given — a stored address is ALWAYS filled first,
// whatever the skip setting says (skip defaulting ON used to mean the
// address never filled at all). Skip OFF + no address pauses
// (needRecoveryEmail); an address is never invented.
//
// v0.15 (Task 12 — DOB, Task 13 — recovery skip, from Shoaib's live
// test): two engine bugs, both found by stub-DOM reproduction, not
// guessed. (a) DOB: fillDobFields DID pick month/day/year on custom
// dropdowns, but allStepFieldsFilled('dob') only knew native controls
// (`!!(m || d || y)`) — with no native control it returned false
// forever, so all three drivers never clicked Next and the flow sat
// on the DOB page. It now verifies each kind (native value, or the
// custom control's shown text / the engine's pick for this DOB).
// Text inputs with only an aria-label (Fluent TextField style) were
// not matched at all — the month/day/year selectors now cover
// input[aria-label] / input[placeholder] too. A pick from an earlier
// tick is no longer trusted blindly: when the control is findable and
// does not show the picked value (page re-rendered, user changed it),
// the pick is dropped and driven again. (b) Recovery: the skip FLAG
// arrived fine on every path (setting -> checkbox -> fill JSON /
// pending fill -> engine); the break was detection — the recovery
// page's other headings ("Add a recovery email", "Help us secure
// your account", "Keep your account secure") were misdetected as
// the 'email' step (or 'unknown'), so the recovery/skip branch never
// ran; and the skip pattern missed "Remind me later" / "I'll add it
// later" / "Continue without adding" / "No thanks" / "Add later" /
// the X (Close/Dismiss) control. Both are broadened; a "Skip to
// main content" nav link is explicitly NOT a skip control. Skip
// clicks per page: 3 (was 2 — a slow redirect after the click no
// longer false-pauses). No skip control on the page still pauses
// with guidance by design — a skip is never invented.
//
// v0.21 (Item 2, from Shoaib's live test): the BROWSER's own
// startup-setup screens (Edge "Set up your profile", Chrome "Welcome
// to Chrome", Firefox welcome tab) are a 'setup' step — the engine
// clicks the browser's own Continue/Skip itself (max 3 clicks, then
// setupStuck so the user clicks by hand). URL-gated to the browsers'
// own welcome pages ONLY (edge://welcome, chrome://welcome,
// about:welcome) — a Continue/Next on a Microsoft signup page is
// NEVER treated as setup. Microsoft human checks (CAPTCHA/phone/OTP)
// still pause, untouched. On the extension path content scripts do
// not run on chrome:// / edge:// pages, so there the launch flags
// (--no-first-run etc.) are the real fix; CDP/built-in drivers run
// this engine directly via Runtime.evaluate / ExecuteScriptAsync.
//
// Microsoft's real signup order (this is the flow — nothing is skipped,
// and NOTHING pauses except verification):
//   email/username -> Next -> password -> Next -> first+last name -> Next
//   -> country/region -> DOB -> Next -> (CAPTCHA / press-and-hold:
//   PAUSE, the user does it, auto-resume) -> (verification code:
//   PAUSE, the user does it, auto-resume) -> recovery email:
//   Add email -> fill -> Next -> (OTP to that address: PAUSE, the user
//   does it, auto-resume) -> inbox = done. The order varies by
//   country/device/risk, so every step is detected from the PAGE, never
//   assumed from a fixed order.
//
// Why the flow used to stop at DOB / name (v0.06 bug): Microsoft's DOB
// fields are often CUSTOM dropdowns (div/button + listbox), not native
// <select>s — the old selectors only looked for <select>/input, found
// nothing, reported step "unknown" and waited forever. This engine
// detects custom dropdowns too (role=combobox / aria-haspopup=listbox /
// placeholder buttons) and drives them over two ticks (open, then pick
// the option). The same treatment covers the country/region step.
//
// Username format (v0.07): firstname+lastname (letters/digits only, NO
// separator) + random digits, e.g. emmawilson05. The taken-retry
// variants use the same format for the first 3 retries (digits-only
// suffixes, no dot/underscore). From the 4th retry on (v0.15, Task 10)
// the variant switches to the DOTTED form firstname.lastname + new
// 2-4 digits, e.g. emma.wilson47 — plain retries 1-3, dotted 4-8,
// max 8 attempts, then the host pauses for the user. The dot NEVER
// appears in the first fill or the name picker — retry only.
//
// Signup variant (v0.07, corrected v0.10 Task 6): signup.live.com's
// first screen asks for a FULL email ("someone@example.com") and shows
// a "Get a new email address" link. The engine clicks it FIRST (the
// form switches to username mode) and then fills the FULL address
// (username@outlook.com) — Shoaib's experience is that Microsoft
// parses the full address and picks the domain itself, while a bare
// username errors ("enter the full email"). After filling, the domain
// selector (when visible) is confirmed at @outlook.com.
//
// This file must never throw: every function is try/catch-guarded and
// returns a safe default. It has no dependencies and no DOM access at
// load time, so it can also be loaded in Node for unit tests
// (makeVariant / dottedUsernameBase / sanitizeUsername / countryDisplay are pure).
// v0.16 (Task 5): two-step-verification setup — the wizard on
// account.microsoft.com/security is driven by the new twoFactor*
// functions (page-detected, "Other" / "different authenticator app"
// branch only; Microsoft Authenticator branch never clicked; the
// manual secret KEY is read once and saved in Credential Manager;
// the 6-digit code is generated in C# and auto-entered; identity
// steps pause for the user). See Services/TotpService.cs.
//
// v0.17 (Task 1 — DOB auto-fill, Shoaib's 0.16 test): four fixes.
// (a) "Add some details" is now a dob heading (detectStep) — the
// old patterns only knew "date of birth|birthday|when were you
// born". (b) A month NAME showing the WRONG month is corrected,
// not left alone — in text fields (monthNameToNum) and in the Next
// gate (allStepFieldsFilled validates the value, not just that
// something is there). (c) Custom-dropdown drives report WHY they
// failed (control-not-found / option-not-found with what the listbox
// showed / dropdown-timeout) via lastDobFailure, surfaced by
// fillStep as dobFailure — silent waiting is gone. (d) A Fluent
// ComboBox input shows its value in .value, not .textContent —
// controlShowsValue reads .value first. fillStep('dob') also fills
// the country when it shares the page ("Add some details").
//
// v0.25 (Items 6-10, Shoaib's live 0.24 test):
// (Item 6) a country that will not fill no longer stalls silently —
// fillStep('country') surfaces the recorded reason as dobFailure
// AND still attempts the DOB (a country failure never blocks it).
// (Item 7) post-creation notice: "A quick note about your Microsoft
// account" + OK — informational only, auto-OK allowed (same line as
// the other non-verification steps; CAPTCHA/phone/OTP never auto).
// (Item 8) passkey prompt: page-level Cancel/Skip/Not now ONLY —
// a native Windows Hello / OS dialog is outside the page and the
// user cancels that one by hand (accepted fallback).
// (Item 9) "Stay signed in?" — NO is clicked (his order).
// (Item 10) the account home page (account.microsoft.com /) counts
// as 'done' — after the notice/passkey/stay-signed-in steps the
// browser lands there, NOT the inbox, and the old code never fired
// FillFinished (no auto-save, no 2FA queue). 2FA wizard sequence
// (EnableTfa primary, /additional fallback): choose-app ->
// "set up a different authenticator app" link -> "Set it up"
// button -> QR page -> "I can't scan the bar code" -> manual key
// (read + saved by C#) -> 30-second TOTP code (authenticator, NOT
// an SMS/email OTP) entered -> Next -> recovery code (read + saved,
// then Next, Next, Finish) -> done. If the wizard ends with no
// recovery code, the /additional manage page's "Generate a new
// code" is the fallback. The QR page ALSO shows the code input, so
// the 'qr' (Can't scan) check runs BEFORE 'verify-code' — the old
// order mis-detected the QR page as verify-code and tried to enter
// a code with no key yet. The manual-key page shows the code input
// too, so the 'key' step also reports needCode (the old code
// stalled on 'key' forever: the key stays visible, the step never
// changed, no code was ever entered).
//
// v0.27 (Items 2 + 3c, Shoaib's 0.26 live test 2026-11-30):
// (Item 2) the DOB page STOPPED as if it were a CAPTCHA — screenshot
// "Add some details", Country United Kingdom, Month October, Day 14,
// Year showing "200" (half a year). Root cause, proven in code:
// challengePresent() returned 'otp' for ANY visible
// input[inputmode="numeric"] — and the DOB page's Day/Year Fluent
// text inputs carry inputmode="numeric". So the drivers paused
// before fillStep ever ran on that page. A bare numeric input is
// NOT an OTP signal: it now needs corroboration (name/id/
// placeholder/autocomplete says otp/code/verification, OR the page
// shows code-sent text), and when detectStep() reports a fill step
// (email/password/name/country/dob/recovery/setup/notice/passkey/
// staysignedin) the bare-numeric check is skipped entirely — a real
// OTP page detects as no fill step. Press-and-hold, captcha-iframe
// and tel detection are EXACTLY as before. The year is now verified
// after writing: partial/wrong -> clear + setNativeValue again (up
// to 3 times) -> the year is now written TYPED-first (sync per-char
// native-setter write, one call) and then native-set as fallback,
// each verified by an inline blur test — a partial year ("200") is
// retried, never accepted. Next is never clicked with a partial year
// (allStepFieldsFilled('dob') already fails on "200" vs "1998").
// (v0.34 REBUILD) the human-like typing chain is DELETED. v0.27's
// char-by-char chain (timers, 40-120 ms gaps) was cut short again
// and again — a step flip, a re-render or a driver tick mid-chain
// left the email half-typed ("jamesmcca", 08:36 screenshot: Next
// clicked on the partial value -> format error -> retype -> loop).
// The old WORKING approach (pre-v0.27) was one atomic native-setter
// write per field — it cannot be cut short, because there is nothing
// async to cut. Every write is now synchronous; there is NO
// setTimeout/setInterval anywhere in this file. writeVerifiedField
// returns 'done' | 'failed' | 'rejected' | 'waiting': 'rejected'
// means Microsoft shows a validation error and the field holds a
// value — the engine NEVER retypes it (retype only if the field is
// EMPTY); the driver banners the reason and the user fixes it by
// hand, and a hand-fixed exact value resumes by itself. DOB stays
// AUTO-FILL (his 08:41 order: click the dropdowns open, type the
// year if it can be typed, else native-set it) with a manual
// fallback: max 3 calls, then the flow pauses and the user types
// the DOB by hand — never a loop, never Next on a partial DOB.

//
(function () {
  'use strict';

  // v0.37 (Item 3 + Item 4): the post-creation pages live on
  // account.live.com (Protect page, EnableTfa wizard) — without it
  // the drivers never tick there and the signup fill + the 2FA
  // wizard both stop dead after creation.
  var HOSTS = ['login.live.com', 'signup.live.com', 'outlook.live.com', 'login.microsoftonline.com', 'account.live.com'];
  var MAX_USERNAME_ATTEMPTS = 8;

  // ---------- step table: AUTO vs PAUSE (v0.25, Item 6 update (c)) ----------
  // THE PAUSE RULE (his standing order, restated 2026-11-29): the flow
  // pauses ONLY where the USER is needed — a CAPTCHA / human check, a
  // phone-number verification, or an OTP (a code sent to the recovery
  // email/phone). EVERYTHING else is automatic: email, password, name,
  // country, DOB, recovery email (when one was given), the post-creation
  // notice OK, the passkey cancel, Stay-signed-in No, and the 2FA wizard
  // (except its own identity re-verify, which is an OTP pause, and a
  // sign-in the session did not carry). No other step pauses. This
  // table is the pin: the gate test asserts every step below is present
  // with exactly this rule, and the signup-sequence test asserts the
  // start order (email -> password -> name -> country -> dob -> CAPTCHA)
  // is unchanged by the post-creation additions (Items 7-11 run ONLY
  // after the account exists — they never touch the start flow).
  // 'recovery' is auto WHEN an address was given; its two pause flags
  // (needRecoveryEmail / needRecoverySkipManual) fire only when NO
  // address was given at all. 'challenge' is not a detectStep value —
  // it is reported by challengePresent() on any page.
  var STEP_RULES = {
    email: 'auto', password: 'auto', name: 'auto', country: 'auto',
    dob: 'auto', recovery: 'auto', notice: 'auto', passkey: 'auto',
    staysignedin: 'auto', setup: 'auto', done: 'auto',
    challenge: 'pause', identity: 'pause',
    'twofactor-identity': 'pause', 'twofactor-signin': 'pause'
  };

  // ---------- pure helpers (also unit-tested in Node) ----------

  function sanitizeUsername(base) {
    // v0.07 format: letters + digits only, starts with a letter.
    try {
      base = (base || '').split('@')[0];
      base = base.replace(/[^A-Za-z0-9]/g, '');
      if (!/^[A-Za-z]/.test(base)) base = 'user' + base;
      return base || 'user';
    } catch (e) { return 'user'; }
  }

  function randDigits(n) {
    var s = '';
    for (var i = 0; i < n; i++) s += Math.floor(Math.random() * 10);
    return s;
  }

  // Dotted retry base (v0.15, Task 10): "firstname.lastname", both
  // parts letters/digits only, lowercased. Returns '' when either
  // name is missing — the caller then falls back to the plain form
  // (a dot needs two real name parts; never guess a split from the
  // plain base "emmawilson", it cannot be split back reliably).
  function dottedUsernameBase(firstName, lastName) {
    try {
      var f = (firstName || '').toLowerCase().replace(/[^a-z0-9]/g, '');
      var l = (lastName || '').toLowerCase().replace(/[^a-z0-9]/g, '');
      if (!f || !l) return '';
      if (!/^[a-z]/.test(f)) f = 'user' + f;
      return f + '.' + l;
    } catch (e) { return ''; }
  }

  function makeVariant(base, attempt, firstName, lastName) {
    // attempt is 1-based (1..8).
    // Attempts 1-3 PLAIN (v0.07 format, unchanged): firstname+lastname
    // + digits-only suffix, no dot/underscore. Suffix lengths stay
    // exactly as before (2, 3, 2 digits).
    // Attempts 4-8 DOTTED (v0.15, Task 10): firstname.lastname + a
    // FRESH random 2-4 digit suffix every time, e.g. emma.wilson47.
    // The retry fill stays BARE (usernameValueForRetry) — NO
    // @outlook.com, NO .com (v0.12 rule, unchanged).
    // v0.09 (Task 6): the suffix is ALWAYS 2-4 digits, NEVER 5+.
    // The base may already end in digits (a previous variant, e.g.
    // "jenniferjohnson87") — strip them first, or "87" + "532"
    // becomes 5 trailing digits (the jenniferjohnson87532 bug).
    try {
      if (attempt >= 4) {
        var dotted = dottedUsernameBase(firstName, lastName);
        if (dotted) {
          var n = 2 + Math.floor(Math.random() * 3); // 2, 3 or 4
          var dsuffix = randDigits(n);
          var dmax = Math.max(1, 64 - dsuffix.length);
          var d = dotted;
          if (d.length > dmax) {
            // Truncate the LAST part first so the dot + first name survive.
            var dotAt = d.indexOf('.');
            var head = d.slice(0, dotAt + 1);
            var tail = d.slice(dotAt + 1);
            tail = tail.slice(0, Math.max(1, dmax - head.length));
            d = head + tail;
          }
          return d + dsuffix;
        }
        // No usable first/last names: fall through to the plain form
        // rather than failing — the retry still gets fresh digits.
      }
      base = sanitizeUsername(base).replace(/\d+$/, '');
      if (!base) base = 'user';
      var year = String(new Date().getFullYear());
      var suffix = '';
      if (attempt === 1) suffix = randDigits(2);
      else if (attempt === 2) suffix = randDigits(3);
      else if (attempt === 3) suffix = randDigits(2);
      else if (attempt === 4) suffix = year;
      else suffix = randDigits(4);
      var maxBase = Math.max(1, 64 - suffix.length);
      var b = base.length > maxBase ? base.slice(0, maxBase) : base;
      return b + suffix;
    } catch (e) { return 'user' + randDigits(2); }
  }

  var COUNTRY_NAMES = {
    USA: 'United States', US: 'United States',
    UK: 'United Kingdom', GB: 'United Kingdom',
    Canada: 'Canada', Australia: 'Australia',
    Ireland: 'Ireland', 'New Zealand': 'New Zealand',
    Bangladesh: 'Bangladesh', India: 'India'
  };

  // v0.44 (Item 8, CORRECTED per Shoaib 2026-12-02): Microsoft's DOB
  // form shows the FULL country name — "United Kingdom", "United
  // States" — NEVER "UK" or "US". An alias table ("UK" ==
  // "United Kingdom") was written first and REMOVED the same day: it
  // was wrong in both directions — it let the pick click an
  // abbreviated option AND let the verify pass a control showing
  // "UK". There is NO alias table any more: the pick must click the
  // full-name option, the control must show the full name, and the
  // verify keeps failing on abbreviations. countryDisplay() below is
  // the ONE direction that stays: a stored code/abbreviation
  // ("UK", "GB", "USA") expands to the full name for the WANT —
  // never the other way round.

  // Canonical key for a country string: the 2-letter code when the
  // string is a known name/code/alias, else the lowercased string
  // itself (unknown countries compare exactly, as before).
  function countryDisplay(v) {
    try {
      v = (v || '').trim();
      if (!v) return 'United States';
      return COUNTRY_NAMES[v] || COUNTRY_NAMES[v.toUpperCase()] || v;
    } catch (e) { return 'United States'; }
  }

  // v0.17 (Task 1): a month shown as a NAME ("July", "jul", "JULY")
  // parses back to its number (1-12), or 0 when it is not a month
  // name. The old code left a name-showing month field alone even
  // when it named the WRONG month — a name is a value, not a reason
  // to skip the field.
  function monthNameToNum(text) {
    try {
      var names = ['january', 'february', 'march', 'april', 'may', 'june', 'july', 'august', 'september', 'october', 'november', 'december'];
      var t = String(text || '').trim().toLowerCase();
      if (!t) return 0;
      for (var i = 0; i < names.length; i++) {
        if (t === names[i] || t === names[i].slice(0, 3)) return i + 1;
      }
      return 0;
    } catch (e) { return 0; }
  }

  // ---------- DOM helpers ----------

  function isVisible(el) {
    try {
      if (!el) return false;
      if (el.disabled) return false;
      var r = el.getBoundingClientRect();
      if (r.width === 0 && r.height === 0) return false;
      var cs = window.getComputedStyle(el);
      return cs && cs.display !== 'none' && cs.visibility !== 'hidden';
    } catch (e) { return false; }
  }

  function firstVisible(selectors) {
    try {
      for (var i = 0; i < selectors.length; i++) {
        var els = document.querySelectorAll(selectors[i]);
        for (var j = 0; j < els.length; j++) {
          if (isVisible(els[j])) return els[j];
        }
      }
    } catch (e) {}
    return null;
  }

  function allVisible(selectors) {
    var out = [];
    try {
      for (var i = 0; i < selectors.length; i++) {
        var els = document.querySelectorAll(selectors[i]);
        for (var j = 0; j < els.length; j++) {
          if (isVisible(els[j]) && out.indexOf(els[j]) === -1) out.push(els[j]);
        }
      }
    } catch (e) {}
    return out;
  }

  // ---------- human-like pacing (v0.08) ----------
  // Microsoft flags instant, bot-like filling. Every real field write
  // starts a short random pause (0.9–2.5 s) before the engine may click
  // Next — the drivers (extension 2 s poll, WPF 2 s timer) simply call
  // clickNext() again on the next tick, so the delay costs at most one
  // extra tick and needs no async code in either driver.
  var lastWriteAt = 0;
  var paceMs = 0;
  function noteWrite() {
    try { lastWriteAt = Date.now(); paceMs = 900 + Math.floor(Math.random() * 1600); } catch (e) {}
  }
  function paceReady() {
    try { if (!lastWriteAt) return true; return (Date.now() - lastWriteAt) >= paceMs; } catch (e) { return true; }
  }

  // Native prototype setter WITHOUT events (v0.32, React desync fix).
  // React installs its own value tracker on every input: a DIRECT
  // el.value = x updates the tracker's cached value but NOT the
  // component state, so the field LOOKS filled while React's state
  // stays empty — Next validates the empty state ("Enter your email
  // address") and the re-render clears the field (the 07:17
  // screenshot: full email visible, error on Next). The native
  // setter bypasses the tracker, so React sees a real change on
  // the following input event. Every write in this engine must go
  // through here; a direct el.value = ... is only ever a stub-DOM
  // fallback (the Node tests have no prototype setter at all).
  function setNativeValueOnly(el, value) {
    try {
      var proto = el.tagName === 'TEXTAREA' ? window.HTMLTextAreaElement.prototype
        : el.tagName === 'SELECT' ? window.HTMLSelectElement.prototype
        : window.HTMLInputElement.prototype;
      var setter = Object.getOwnPropertyDescriptor(proto, 'value').set;
      setter.call(el, value);
      return true;
    } catch (e) { return false; }
  }

  function setNativeValue(el, value) {
    try {
      if (!setNativeValueOnly(el, value)) return false;
      el.dispatchEvent(new Event('input', { bubbles: true }));
      el.dispatchEvent(new Event('change', { bubbles: true }));
      noteWrite();
      return true;
    } catch (e) { return false; }
  }

  function fillField(el, value) {
    if (!el || value === undefined || value === null || value === '') return false;
    try {
      if (el.value === value) return true;
      el.focus();
      setNativeValue(el, value);
      if (el.value !== value) {
        el.value = value;
        el.dispatchEvent(new Event('input', { bubbles: true }));
        el.dispatchEvent(new Event('change', { bubbles: true }));
        noteWrite();
      }
      return el.value === value || el.value !== '';
    } catch (e) { return false; }
  }

  // ---------- v0.34 REBUILD: synchronous writes only ----------
  // The typing chain is DELETED. v0.27's char-by-char chain (timers,
  // 40-120 ms gaps) was cut short again and again — a step flip, a
  // re-render or a driver tick mid-chain left the email half-typed
  // ("jamesmcca", the 08:36 screenshot: Next clicked on the partial
  // value -> format error -> retype -> loop). The old WORKING
  // approach (pre-v0.27) was one atomic native-setter write per
  // field — it cannot be cut short, because there is nothing async
  // to cut. Every write below is synchronous: fillField (native
  // setter + input/change events) or, for the YEAR only,
  // typeTextSync (the same native-setter write, one char at a time
  // with key events, in ONE call — the year field truncates a bulk
  // native set to "200" but accepts per-char appends; his 08:41
  // order: "type ho sake to type karo, nahi to fill khud hi kare").
  // There is NO setTimeout/setInterval anywhere in this file now.
  // The blur test (v0.32 React desync fix) runs INLINE: a blur
  // makes React re-render from its state, so a desynced field
  // clears itself before the write returns.
  function dispatchKeyEvent(el, type, key) {
    // KeyboardEvent where the host has it, plain Event otherwise
    // (Node's stub DOM has neither KeyboardEvent nor a real
    // dispatch — both fallbacks are try/catch-guarded and the stub
    // dispatchEvent ignores the argument entirely).
    try {
      var ev = null;
      if (typeof KeyboardEvent !== 'undefined') {
        try { ev = new KeyboardEvent(type, { key: key, bubbles: true, cancelable: true }); } catch (e2) { ev = null; }
      }
      if (!ev) ev = new Event(type, { bubbles: true, cancelable: true });
      el.dispatchEvent(ev);
    } catch (e) {}
  }
  function typeTextSync(el, value) {
    // Synchronous per-char write (year only): each character goes
    // through the native prototype setter + key/input events in ONE
    // call. Returns true when the field ends up holding the exact
    // value. No timers, no chain state — it cannot be cut short.
    try {
      if (!el || value === undefined || value === null || value === '') return false;
      value = String(value);
      try { el.focus(); } catch (e) {}
      if (!setNativeValueOnly(el, '')) { try { el.value = ''; } catch (e2) {} }
      for (var i = 0; i < value.length; i++) {
        var ch = value.charAt(i);
        dispatchKeyEvent(el, 'keydown', ch);
        dispatchKeyEvent(el, 'keypress', ch);
        dispatchKeyEvent(el, 'beforeinput', ch);
        var cur = el.value || '';
        if (!setNativeValueOnly(el, cur + ch)) { try { el.value = cur + ch; } catch (e3) {} }
        try { el.dispatchEvent(new Event('input', { bubbles: true })); } catch (e4) {}
      }
      try { el.dispatchEvent(new Event('change', { bubbles: true })); } catch (e5) {}
      return el.value === value;
    } catch (e) { return false; }
  }
  function blurHolds(el, value) {
    // Inline React-state check (v0.32 blur test, made synchronous
    // in v0.34): a blur makes React re-render from its state; a
    // desynced field clears itself. True only if the value survives.
    try {
      if (el.blur) el.blur();
      else el.dispatchEvent(new Event('blur', { bubbles: true }));
    } catch (e) {}
    try { return (el.value || '').trim() === String(value).trim(); } catch (e2) { return false; }
  }
  function isUserTypingIn(el) {
    // The user is typing in this field right now (focused and
    // non-empty): the engine must not clear/rewrite under their
    // keystrokes. The engine releases its own focus with a blur
    // after a failed write, so a focused field here is the user's.
    try {
      if (typeof document === 'undefined' || !document.activeElement) return false;
      return document.activeElement === el && !!(el.value || '');
    } catch (e) { return false; }
  }
  // A visible Microsoft validation error on this step. The TAKEN
  // error is NOT one — a taken username is the driver's retry flow
  // (bare variant), never a rejection. A block error is not one
  // either (a block page has no fillable field at all).
  var STEP_ERROR_RE = /enter your email address|enter a valid|not a valid|invalid email|format:\s*someone@example\.com|enter your password|password is (too short|incorrect|not valid)|enter your (first|last) name|required|is required|try again|something went wrong|that (email|username|password) (is not|isn'?t) (valid|correct)/i;
  function findStepError() {
    // Returns the visible error text (max 120 chars) or ''.
    try {
      var els = document.querySelectorAll('[role="alert"], [aria-live="assertive"], [class*="error" i], [id*="error" i]');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el)) continue;
        var t = (el.textContent || '').trim();
        if (!t || t.length > 200) continue;
        if (TAKEN_RE.test(t)) continue;
        if (BLOCK_RE.test(t)) continue;
        if (STEP_ERROR_RE.test(t)) return t.substring(0, 120);
      }
    } catch (e) {}
    return '';
  }

  // v0.50 (Item 10 — MANUAL DOB): writeYearField + yearAttempts
  // are DELETED with fillDobFields — the engine never writes the
  // DOB year. (The sync typed write + inline blur test live on in
  // writeVerifiedField for email/password/name/recovery.)

  // v0.40 (Items 1-2, SYSTEMIC): a field the page NORMALISED still
  // counts — Microsoft's username-mode field strips "@outlook.com"
  // on blur, so the DOM holds the BARE username while the wanted
  // value is the FULL address. Comparing exact-only called that a
  // failure forever (field visibly filled, Next never clicked).
  // Directional, by the WANTED value (not the field): a FULL want
  // accepts the bare username (the page stripped the domain); a
  // BARE want (taken-retry, v0.12) accepts bare ONLY — a full
  // address on a retry is still rejected (test-email-fill case 5d).
  // Passwords, names and recovery emails compare exact, trimmed.
  function writeMatches(fieldName, actual, want) {
    try {
      var a = String(actual == null ? '' : actual).trim();
      var w = String(want == null ? '' : want).trim();
      if (a === w) return true;
      if (fieldName === 'email' && w.indexOf('@') >= 0 && a === w.split('@')[0]) return true;
      return false;
    } catch (e) { return false; }
  }
  // Verify-before-Next for the main text fields (v0.29, Item 7;
  // REBUILT v0.34 — the typing chain is gone). Returns
  // 'done' | 'failed' | 'rejected' | 'waiting'.
  //  - 'done': the field holds the EXACT value and it survived an
  //    inline blur test (React state is synced).
  //  - 'rejected': Microsoft shows a validation error and the field
  //    holds a (wrong) value — NEVER retype it (the 08:36 loop:
  //    Next on a partial value -> format error -> retype -> loop).
  //    The driver banners the reason and the user fixes it by hand;
  //    a hand-fixed exact value resumes by itself.
  //  - 'waiting': the user is typing in this field right now — the
  //    engine must not clear/rewrite under their keystrokes.
  //  - 'failed': 3 calls of write attempts could not land the value.
  // Retype rule (v0.34): a field is rewritten ONLY when it is EMPTY
  // or holds no Microsoft-rejected value — a rejected value is never
  // touched again by the engine.
  var verifyAttempts = {}; // "field|value" -> {el, count} calls that attempted writes
  function writeVerifiedField(el, value, fieldName) {
    try {
      if (!el || value === undefined || value === null || value === '') return 'failed';
      value = String(value);
      if (writeMatches(fieldName, el.value, value)) {
        // v0.40: the blur test is exact-only — re-check with the
        // normalised matcher AFTER the blur, or a page that strips
        // the domain on blur fails this check forever.
        if (blurHolds(el, value) || writeMatches(fieldName, el.value, value)) { delete verifyAttempts[fieldName + '|' + value]; return 'done'; }
        // Desynced: the blur cleared the field — fall through to rewrite.
      }
      if (isUserTypingIn(el)) return 'waiting';
      if ((el.value || '') !== '' && findStepError()) return 'rejected';
      var key = fieldName + '|' + value;
      var entry = verifyAttempts[key];
      if (entry && entry.el === el && entry.count >= 3) return 'failed';
      verifyAttempts[key] = { el: el, count: (entry && entry.el === el) ? entry.count + 1 : 1 };
      for (var a = 0; a < 3; a++) {
        try { setNativeValue(el, ''); } catch (e) {}
        try { if (el.value) el.value = ''; } catch (e2) {}
        if (!fillField(el, value)) continue;
        if (writeMatches(fieldName, el.value, value) && (blurHolds(el, value) || writeMatches(fieldName, el.value, value))) { delete verifyAttempts[key]; return 'done'; }
        // v0.40: the bulk native-setter write did not survive the
        // blur (React desync on the live page) — a sync per-char
        // typed write syncs React state where a bulk set does not
        // (the year field has used this fallback since v0.34).
        if (typeTextSync(el, value) && writeMatches(fieldName, el.value, value) && (blurHolds(el, value) || writeMatches(fieldName, el.value, value))) { delete verifyAttempts[key]; return 'done'; }
      }
      // v0.40: the page normalised the value (username-mode field
      // stripped "@outlook.com") — the field holds an acceptable
      // value even though the exact blur test failed. Never report
      // 'failed' on a field that holds the wanted value.
      if (writeMatches(fieldName, el.value, value)) { delete verifyAttempts[key]; return 'done'; }
      try { if (el.blur) el.blur(); } catch (e3) {}
      return 'failed';
    } catch (e) { return 'failed'; }
  }
  function writeFailureText(fieldName, el, value) {
    // The reason the drivers log + banner when a field could not be
    // completed in 3 attempts. A password NEVER appears here — not
    // the partial value, not the expected value.
    try {
      if (fieldName === 'password') return 'password: 3 attempts, could not complete the password field';
      var shown = (el && el.value) ? String(el.value) : '';
      if (shown.length > 30) shown = shown.substring(0, 30) + '…';
      return fieldName + ': partial value "' + shown + '" — 3 attempts, could not complete "' + String(value) + '"';
    } catch (e) { return fieldName + ': write failed'; }
  }
  function rejectedText(fieldName, el, value) {
    // The reason the drivers log + banner when Microsoft rejected
    // the value in the field (v0.34 loop guard). A password NEVER
    // appears here — not the partial value, not the expected value.
    try {
      var err = findStepError();
      if (fieldName === 'password') return 'password: Microsoft rejected the password' + (err ? ' (' + err + ')' : '') + ' — fix it on the page yourself; the engine will not retype a rejected value';
      var shown = (el && el.value) ? String(el.value) : '';
      if (shown.length > 30) shown = shown.substring(0, 30) + '…';
      return fieldName + ': Microsoft rejected "' + shown + '"' + (err ? ' (' + err + ')' : '') + ' — fix it on the page yourself; the engine will not retype a rejected value';
    } catch (e) { return fieldName + ': Microsoft rejected the value — fix it on the page yourself'; }
  }


  function setSelect(el, value, monthName) {
    try {
      var opts = el.options;
      for (var i = 0; i < opts.length; i++) {
        if (opts[i].value === String(value) || opts[i].text.trim().toLowerCase() === String(value).toLowerCase()
          || (monthName && opts[i].text.trim().toLowerCase().indexOf(monthName.toLowerCase()) === 0)) {
          el.selectedIndex = i;
          el.dispatchEvent(new Event('change', { bubbles: true }));
          noteWrite();
          return true;
        }
      }
      setNativeValue(el, value);
      return el.value === String(value);
    } catch (e) { return false; }
  }

  function isRecovery(el) {
    try {
      var s = ((el.name || '') + ' ' + (el.id || '') + ' ' + (el.placeholder || '') + ' ' + (el.getAttribute('aria-label') || '')).toLowerCase();
      return s.indexOf('recover') >= 0;
    } catch (e) { return false; }
  }

  // ---------- field selectors (broad — Microsoft renames fields often) ----------

  var EMAIL_SELECTORS = [
    'input[name="loginfmt"]', '#MemberName', 'input[type="email"]', '#i0118',
    'input[name*="mail" i]', 'input[id*="email" i]', 'input[placeholder*="mail" i]',
    'input[placeholder*="email" i]', 'input[placeholder*="username" i]',
    'input[autocomplete="username"]', 'input[autocomplete="email"]'
  ];
  var PASSWORD_SELECTORS = ['input[type="password"]', '#i0118', 'input[name="passwd"]', 'input[autocomplete="new-password"]', 'input[autocomplete="current-password"]'];
  var FIRST_SELECTORS = ['#FirstName', 'input[name="FirstName"]', 'input[name*="first" i]', 'input[id*="first" i]',
    'input[autocomplete="given-name"]', 'input[aria-label*="first name" i]'];
  var LAST_SELECTORS = ['#LastName', 'input[name="LastName"]', 'input[name*="last" i]', 'input[id*="last" i]',
    'input[autocomplete="family-name"]', 'input[aria-label*="last name" i]', 'input[aria-label*="surname" i]'];
  var COUNTRY_SELECTORS = ['#Country', 'select[name="Country"]', 'select[name*="country" i]', 'select[id*="country" i]',
    'input[name*="country" i]', 'input[aria-label*="country" i]', 'input[autocomplete="country-name"]'];
  var MONTH_SELECTORS = ['#BirthMonth', 'select[name="BirthMonth"]', 'select[name*="month" i]', 'input[name*="month" i]',
    'input[autocomplete="bday-month"]', 'select[aria-label*="month" i]',
    // v0.15 (Task 12): Fluent text fields carry only an aria-label /
    // placeholder ("Month") — no name/id to match. Without these the
    // engine never saw the field and the DOB step never filled.
    'input[aria-label*="month" i]', 'input[placeholder*="month" i]'];
  var DAY_SELECTORS = ['#BirthDay', 'select[name="BirthDay"]', 'input[name="BirthDay"]', 'select[name*="day" i]',
    'input[name*="day" i]', 'input[autocomplete="bday-day"]', 'select[aria-label*="day" i]',
    'input[aria-label*="day" i]', 'input[placeholder*="day" i]'];
  var YEAR_SELECTORS = ['#BirthYear', 'select[name="BirthYear"]', 'input[name="BirthYear"]', 'select[name*="year" i]',
    'input[name*="year" i]', 'input[autocomplete="bday-year"]', 'select[aria-label*="year" i]',
    'input[aria-label*="year" i]', 'input[placeholder*="year" i]'];
  var DATE_SELECTORS = ['input[type="date"]', 'input[autocomplete="bday"]'];

  function findEmail() {
    var els = allVisible(EMAIL_SELECTORS);
    for (var i = 0; i < els.length; i++) {
      if (!isRecovery(els[i]) && els[i].type !== 'password') return els[i];
    }
    return null;
  }
  function findPassword() { return firstVisible(PASSWORD_SELECTORS); }
  function findFirst() { return firstVisible(FIRST_SELECTORS); }
  function findLast() { return firstVisible(LAST_SELECTORS); }
  function findCountry() { return firstVisible(COUNTRY_SELECTORS); }
  function findMonth() { return firstVisible(MONTH_SELECTORS); }
  function findDay() { return firstVisible(DAY_SELECTORS); }
  function findYear() { return firstVisible(YEAR_SELECTORS); }
  function findDateInput() { return firstVisible(DATE_SELECTORS); }

  // v0.41 (Item A): is this INPUT a Fluent ComboBox filter input
  // (the DOB/country control on Microsoft's live pages)? Typing into
  // one without picking an option only filters the list — React keeps
  // the selected option (empty), so the typed text reverts on blur and
  // the input path rewrites it on EVERY tick (pace never clears, Next
  // never clicks) while the field looks filled. Signals: readonly,
  // role=combobox, aria-haspopup / aria-expanded / aria-controls, or a
  // role=combobox ancestor. A plain typeable text input (Fluent
  // TextField, v0.15 case 3) has none of these and keeps the old path.
  function isComboBoxInput(el) {
    try {
      if (!el || el.tagName !== 'INPUT') return false;
      if (el.readOnly) return true;
      var role = String((el.getAttribute && el.getAttribute('role')) || '').toLowerCase();
      if (role === 'combobox') return true;
      if (el.getAttribute && el.getAttribute('aria-haspopup')) return true;
      var ex = el.getAttribute ? el.getAttribute('aria-expanded') : null;
      if (ex !== null && ex !== undefined && String(ex) !== '') return true;
      if (el.getAttribute && el.getAttribute('aria-controls')) return true;
      var p = el.parentElement;
      while (p) {
        var pr = '';
        try { pr = String((p.getAttribute && p.getAttribute('role')) || '').toLowerCase(); } catch (e2) {}
        if (pr === 'combobox') return true;
        p = p.parentElement;
      }
    } catch (e) {}
    return false;
  }

  // ---------- custom dropdowns (div/button + listbox, not <select>) ----------

  // A custom dropdown needs two ticks: tick 1 opens it, tick 2 picks the
  // option. State lives here so both hosts (extension poll + WebView2
  // tick) drive the same flow without knowing about each other.
  var pendingDropdown = null; // {kind, value, tries, at}
  // Values already picked via a custom dropdown on THIS page, by kind.
  // (v0.50 Item 10: the DOB auto-fill is REMOVED — these picks now
  // belong to the COUNTRY drive only; the DOB itself is typed by the
  // user on the page, never picked by the engine. pickedDob stays
  // only as the resetDropdownState / log-dedupe key, always ''.)
  var pickedKinds = {};
  var pickedDob = '';
  // v0.36: a pick that does not stick gets ONE re-drive, then the
  // DOB step fails (dobFailure) and the driver pauses — the v0.35
  // live loop re-drove the same kind on EVERY tick forever.
  var dobRetries = {};
  // v0.36: a plain-language log of the DOB step (month selected /
  // day selected / year filled / verify / Next) so a live
  // screenshot/log shows exactly where the step stopped. Surfaced
  // as res.dobLog + E.dobLogText(); the drivers log changed lines.
  var dobLogLines = [];
  var dobLogged = {};
  function noteDobLog(s) { try { dobLogLines.push(s); if (dobLogLines.length > 30) dobLogLines.shift(); } catch (e) {} }
  function dobLogText() { try { return dobLogLines.join(' | '); } catch (e) { return ''; } }
  function noteDobPicked(kind, valueText) {
    try {
      // v0.50 (Item 10): the dedupe key is the kind alone — the old
      // pickedDob prefix died with the DOB auto-fill.
      var k = kind;
      if (dobLogged[k]) return;
      dobLogged[k] = true;
      noteDobLog(kind + ' selected ' + valueText);
    } catch (e) {}
  }

  function controlLabel(el) {
    try {
      var s = (el.getAttribute('aria-label') || '') + ' ' + (el.textContent || '') + ' ' + (el.getAttribute('title') || '');
      // v0.36: Microsoft's Fluent DOB buttons carry NO aria-label —
      // the visible label is a separate <label> referenced by
      // aria-labelledby ("lbl-month" -> the "Month" label). Without
      // resolving it, step 1 of findCustomControl can never identify
      // a control once its own text is the picked VALUE ("November")
      // instead of the placeholder ("Month") — the v0.35 live loop:
      // after a pick, no step could re-find the control except the
      // step-3 fallback, which returned the FIRST button in the row
      // for every kind. Resolve the referenced label(s) by id.
      var by = '';
      try { by = el.getAttribute('aria-labelledby') || ''; } catch (e) {}
      if (by) {
        var ids = by.split(/\s+/);
        var labEls = null;
        try { labEls = document.querySelectorAll('label, span, div'); } catch (e2) {}
        for (var i = 0; i < ids.length; i++) {
          if (!ids[i]) continue;
          var found = false;
          if (labEls) {
            for (var j = 0; j < labEls.length; j++) {
              var cand = labEls[j];
              var cid = '';
              try { cid = cand.id || (cand.getAttribute && cand.getAttribute('id')) || ''; } catch (e3) {}
              if (cid === ids[i]) { s += ' ' + (cand.textContent || ''); found = true; break; }
            }
          }
          if (!found) {
            try {
              var byId = document.getElementById ? document.getElementById(ids[i]) : null;
              if (byId) s += ' ' + (byId.textContent || '');
            } catch (e4) {}
          }
        }
      }
      return s.trim();
    } catch (e) { return ''; }
  }

  function findCustomControl(kind) {
    // kind: 'month' | 'day' | 'year' | 'country'
    try {
      var labels = {
        month: [/birth month/i, /^month$/i, /month/i],
        day: [/birth day/i, /^day$/i, /day of birth/i, /day/i],
        year: [/birth year/i, /^year$/i, /year of birth/i, /year/i],
        country: [/country/i, /region/i, /where are you from/i],
        // v0.10 (Task 6): the signup domain selector (@outlook.com /
        // @hotmail.com) next to the username field.
        domain: [/outlook\.com/i, /hotmail\.com/i, /domain/i]
      };
      var pats = labels[kind] || [];
      // 1) combobox / listbox button with a matching aria-label.
      var cands = allVisible(['[role="combobox"]', 'button[aria-haspopup="listbox"]', 'button[aria-haspopup="true"]', '[aria-haspopup="listbox"]']);
      for (var i = 0; i < cands.length; i++) {
        var lab = controlLabel(cands[i]);
        for (var p = 0; p < pats.length; p++) { if (pats[p].test(lab)) return cands[i]; }
      }
      // 2) a button whose own text is the placeholder ("Month", "Day", "Year", "Country").
      var btns = document.querySelectorAll('button');
      for (var j = 0; j < btns.length; j++) {
        var b = btns[j];
        if (!isVisible(b)) continue;
        var t = (b.textContent || '').trim();
        for (var q = 0; q < pats.length; q++) { if (pats[q].test(t) && t.length < 40) return b; }
      }
      // 3) a labelled container: find the label text, take the button/combobox inside its parent.
      var all = document.querySelectorAll('label, [class*="label" i], span, div');
      for (var k = 0; k < all.length; k++) {
        var el = all[k];
        var txt = (el.textContent || '').trim();
        if (!txt || txt.length > 40) continue;
        var hit = false;
        for (var r = 0; r < pats.length; r++) { if (pats[r].test(txt)) { hit = true; break; } }
        if (!hit) continue;
        var parent = el.parentElement;
        if (!parent) continue;
        var inner = parent.querySelectorAll('button, [role="combobox"], [aria-haspopup="listbox"]');
        // v0.36: the label's parent can hold SEVERAL DOB controls —
        // on Microsoft's page Month/Day/Year share ONE row container,
        // so inner[0] is the MONTH button for every kind (the v0.35
        // live loop: the day drive clicked the month button, the
        // month listbox toggled open, the day listbox never closed).
        // Prefer a button whose own label matches this kind; else
        // the first button AFTER the label in the row (labels precede
        // their control); inner[0] only as a last resort.
        for (var m = 0; m < inner.length; m++) {
          if (!isVisible(inner[m])) continue;
          var lab2 = controlLabel(inner[m]);
          for (var p2 = 0; p2 < pats.length; p2++) { if (pats[p2].test(lab2)) return inner[m]; }
        }
        var sibs = null;
        try { sibs = parent.children || parent._children || null; } catch (e) {}
        var labelIdx = -1;
        if (sibs) { for (var s = 0; s < sibs.length; s++) { if (sibs[s] === el) { labelIdx = s; break; } } }
        if (labelIdx >= 0 && sibs) {
          for (var s2 = labelIdx + 1; s2 < sibs.length; s2++) {
            var sib = sibs[s2];
            if (!sib) continue;
            var sibRole = '';
            try { sibRole = (sib.getAttribute && sib.getAttribute('role')) || ''; } catch (e2) {}
            var sibHas = '';
            try { sibHas = (sib.getAttribute && sib.getAttribute('aria-haspopup')) || ''; } catch (e3) {}
            if (sib.tagName === 'BUTTON' || sibRole === 'combobox' || sibHas) { if (isVisible(sib)) return sib; }
            if (sib.querySelectorAll) {
              var sub = sib.querySelectorAll('button, [role="combobox"], [aria-haspopup="listbox"]');
              for (var m2 = 0; m2 < sub.length; m2++) { if (isVisible(sub[m2])) return sub[m2]; }
            }
          }
        }
        for (var m3 = 0; m3 < inner.length; m3++) { if (isVisible(inner[m3])) return inner[m3]; }
      }
    } catch (e) {}
    return null;
  }

  function findOpenListbox() {
    try {
      var boxes = allVisible(['[role="listbox"]', '[role="menu"]', '[class*="dropdown" i][class*="open" i]', '[class*="menu" i][class*="open" i]']);
      if (boxes.length) return boxes[0];
      // Fallback: options visible anywhere (some pages render them inline).
      return null;
    } catch (e) { return null; }
  }

  // v0.17 (Task 1): the visible option texts in the open listbox
  // (first few) — a DOB failure reason names what WAS there, so the
  // log and the banner say why the wanted option was not picked.
  function listOpenOptionTexts() {
    var out = [];
    try {
      var box = findOpenListbox();
      var scope = box || document;
      var opts = scope.querySelectorAll('[role="option"], li, button, [class*="option" i]');
      for (var i = 0; i < opts.length && out.length < 8; i++) {
        var o = opts[i];
        if (!isVisible(o)) continue;
        var t = (o.textContent || '').trim();
        if (t && out.indexOf(t) === -1) out.push(t);
      }
    } catch (e) {}
    return out;
  }

  // v0.17 (Task 1): WHY the last DOB-page drive failed — never silent.
  // {kind, reason, detail} or null. reason: 'control-not-found' |
  // 'option-not-found' | 'dropdown-timeout' | 'write-failed'.
  // (v0.50 Item 10: the DOB auto-fill is gone — the only producer
  // left is the COUNTRY drive; fillStep surfaces it as dobFailure,
  // the content script logs it and shows it in the banner (and
  // reports it to the app).)
  var lastDobFailure = null;
  function noteDobFailure(kind, reason, detail) {
    try { lastDobFailure = { kind: kind || '', reason: reason || '', detail: detail || '' }; } catch (e) {}
  }
  function dobFailureText() {
    try {
      if (!lastDobFailure) return '';
      var s = (lastDobFailure.kind ? lastDobFailure.kind + ': ' : '') + lastDobFailure.reason;
      if (lastDobFailure.detail) s += ' (' + lastDobFailure.detail + ')';
      return s;
    } catch (e) { return ''; }
  }

  function pickOption(kind, valueText) {
    // Clicks the option matching valueText inside the open listbox.
    // Returns true when an option was clicked.
    // v0.35: search EVERY open listbox, not just the first one.
    // Microsoft's DOB dropdowns do not close when an option is
    // picked (v0.34 screenshot: month AND day lists open at once),
    // so the wanted option can sit in the second open box while
    // findOpenListbox() returns the first — the old code then
    // reported "option-not-found" for an option that WAS there.
    try {
      var boxes = allVisible(['[role="listbox"]', '[role="menu"]', '[class*="dropdown" i][class*="open" i]', '[class*="menu" i][class*="open" i]']);
      var scopes = boxes.length ? boxes : [document];
      var want = String(valueText).trim().toLowerCase();
      // Domain options may carry a leading '@' ("@outlook.com") —
      // compare without it so 'outlook.com' matches either form.
      var wantN = want.replace(/^@/, '');
      var monthNum = parseInt(valueText, 10);
      var monthNames = ['january', 'february', 'march', 'april', 'may', 'june', 'july', 'august', 'september', 'october', 'november', 'december'];
      for (var s = 0; s < scopes.length; s++) {
      var opts = scopes[s].querySelectorAll('[role="option"], li, button, [class*="option" i]');
      for (var i = 0; i < opts.length; i++) {
        var o = opts[i];
        if (!isVisible(o)) continue;
        var t = (o.textContent || '').trim().toLowerCase();
        if (!t) continue;
        var tN = t.replace(/^@/, '');
        if (t === want || tN === wantN) { o.click(); noteWrite(); return true; }
        if (kind === 'month' && monthNum >= 1 && monthNum <= 12 && (t === monthNames[monthNum - 1] || t.indexOf(monthNames[monthNum - 1]) === 0)) { o.click(); noteWrite(); return true; }
        if ((kind === 'day' || kind === 'year') && t === String(parseInt(want, 10))) { o.click(); noteWrite(); return true; }
      }
      // Loose match: option text starts with the wanted text (e.g. "United States (US)").
      for (var j = 0; j < opts.length; j++) {
        var o2 = opts[j];
        if (!isVisible(o2)) continue;
        var t2 = (o2.textContent || '').trim().toLowerCase();
        if (t2 && (t2.indexOf(want) === 0 || t2.replace(/^@/, '').indexOf(wantN) === 0)) { o2.click(); noteWrite(); return true; }
      }
      }
    } catch (e) {}
    return false;
  }

  function controlShownText(ctl) {
    // The text the control ITSELF displays — NOT the text of any
    // listbox/option subtree inside it. ROOT CAUSE of the v0.34
    // live loop (screenshot image-d409974b.png, 2026-11-30 10:06
    // EST): on Microsoft's DOB page the open listbox's options sit
    // inside the combobox element, so the old code's raw
    // textContent read "November March April May … December" and
    // never equalled "November" — the engine concluded the pick
    // "didn't stick", deleted pickedKinds, re-clicked the control
    // and re-picked the option on EVERY tick, and never reached
    // Year. Read only the control's own display text: an input
    // child's .value first (Fluent ComboBox, v0.17), else the text
    // of direct text nodes / non-listbox child elements (the title
    // span), else the first line of textContent as a last resort.
    try {
      if (!ctl) return '';
      // v0.44 (Item 8c): a native SELECT's .value is the selected
      // option's VALUE (often a code like "GB") — not what the user
      // sees. The control shows the option TEXT, so return that.
      if (ctl.tagName === 'SELECT') {
        try {
          var _idx = ctl.selectedIndex;
          if (_idx >= 0 && ctl.options && ctl.options[_idx]) return String(ctl.options[_idx].text || '').trim();
        } catch (e3) {}
      }
      if (ctl.value !== undefined && ctl.value !== null && String(ctl.value).trim() !== '') return String(ctl.value).trim();
      // v0.42 (Edge live): a Fluent ComboBox shows its selected value
      // ONLY in its filter <input>'s .value — the container/button text
      // stays the placeholder. The child-text loop below never reads an
      // input's value (an input's textContent is ''), so a picked DOB
      // verified as '' and the step failed after one re-drive while
      // the inputs showed the values (live v0.41 Edge: DOB bhara hua,
      // Next nahi). The same hole hid a pre-selected country from the
      // country gate. Read a descendant input's value first.
      try {
        var _ins = ctl.querySelectorAll ? ctl.querySelectorAll('input') : [];
        for (var _ii = 0; _ii < _ins.length; _ii++) {
          // v0.44 (Item 8c): read ONLY a visible input's value. A
          // hidden input (type=hidden, or display:none) can hold the
          // selected option's CODE ("UK") while the visible filter
          // input shows the full name ("United Kingdom") — reading the
          // hidden one reports "UK" for a control that shows the full
          // name (live v0.43 verify-failed). The visible filter input
          // (v0.42) still reads exactly as before.
          var _ty = '';
          try { _ty = String(_ins[_ii].type || '').toLowerCase(); } catch (e2a) {}
          if (_ty === 'hidden') continue;
          if (!isVisible(_ins[_ii])) continue;
          var _iv = ((_ins[_ii].value || '') + '').trim();
          if (_iv) return _iv;
        }
      } catch (e2) {}
      var parts = [];
      var nodes = ctl.childNodes || [];
      for (var i = 0; i < nodes.length; i++) {
        var n = nodes[i];
        if (!n) continue;
        if (n.nodeType === 3) { var t = (n.textContent || '').trim(); if (t) parts.push(t); continue; }
        if (n.nodeType !== 1) continue;
        var role = ''; try { role = (n.getAttribute && n.getAttribute('role')) || ''; } catch (e) {}
        var cls = ''; try { cls = n.className || ''; } catch (e2) {}
        if (/listbox|menu|option/i.test(role) || /listbox|menu|option/i.test(cls)) continue;
        var ct = (n.textContent || '').trim();
        if (ct) parts.push(ct);
      }
      if (parts.length) return parts.join(' ').trim();
      var all = (ctl.textContent || '').trim();
      return all.split('\n')[0].trim();
    } catch (e) { return ''; }
  }

  function closeOpenDropdown(ctl) {
    // v0.36: dismiss EVERY open dropdown popup, not just one.
    // Microsoft's DOB dropdowns do NOT close when an option is
    // picked (the v0.34 screenshot shows both the month and the day
    // list open at once) — a list left open pollutes the next
    // control's textContent read AND makes findOpenListbox() return
    // the wrong box. Escape closes a Fluent popup without moving
    // focus — on the REAL page a synthetic Escape is IGNORED by the
    // custom dropdown (proven in the v0.36 repro: Model R), so the
    // toggle-click fallback must close the RIGHT control: each open
    // listbox's OWNING control (recorded as _control when the engine
    // opened it), never a blind click on the handed control — a blind
    // toggle on the WRONG control OPENS that control's listbox
    // instead of closing the open one (the v0.35 live loop: the day
    // close toggled the MONTH button, month opened, day stayed open,
    // and the loop repeated on every tick). Bounded: at most 4
    // rounds, then a click-away on the body as a last resort.
    // Returns true when no listbox is open afterwards.
    try {
      var esc = null;
      try { if (typeof KeyboardEvent !== 'undefined') esc = new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }); } catch (e) {}
      if (!esc) { try { esc = new Event('keydown', { bubbles: true, cancelable: true }); esc.key = 'Escape'; } catch (e2) {} }
      if (esc) {
        try { if (ctl) ctl.dispatchEvent(esc); } catch (e3) {}
        try { document.dispatchEvent(esc); } catch (e4) {}
      }
    } catch (e5) {}
    try {
      for (var round = 0; round < 4; round++) {
        var lb = findOpenListbox();
        if (!lb) break;
        var owner = null;
        try { owner = lb._control || null; } catch (e6) {}
        if (!owner) {
          // The combobox that reports itself expanded owns the open box.
          var cands = allVisible(['[role="combobox"]', 'button[aria-haspopup="listbox"]']);
          for (var ci = 0; ci < cands.length; ci++) {
            var ex = '';
            try { ex = cands[ci].getAttribute('aria-expanded') || ''; } catch (e7) {}
            if (ex === 'true') { owner = cands[ci]; break; }
          }
        }
        if (!owner && ctl) {
          // Last resort: the handed control — ONLY when it is the one
          // that is expanded. Never a blind toggle: a blind toggle on
          // the wrong control opens ITS listbox instead of closing the
          // open one.
          var ex2 = '';
          try { ex2 = ctl.getAttribute('aria-expanded') || ''; } catch (e8) {}
          if (ex2 === 'true') owner = ctl;
        }
        if (owner) { try { owner.click(); } catch (e9) {} }
        else {
          // Click-away on the page body closes most custom popups.
          try { if (document.body) document.body.click(); } catch (e10) {}
          break;
        }
      }
    } catch (e11) {}
    try { if (ctl && ctl.blur) ctl.blur(); } catch (e12) {}
    try { return !findOpenListbox(); } catch (e13) { return true; }
  }

  function controlShowsValue(ctl, kind, valueText) {
    // The control already shows the wanted value (picked on an earlier
    // tick, or filled by the user before the engine took over) — do not
    // re-open it. After a pick, Microsoft's dropdown button shows the
    // selected value (e.g. "May"), not the placeholder ("Month").
    try {
      // v0.35: read the control's OWN shown text (controlShownText),
      // never raw textContent — an open listbox's option texts sit
      // inside the control and pollute the read (see controlShownText).
      var shown = controlShownText(ctl);
      var t = shown.toLowerCase();
      if (!t) return false;
      var want = String(valueText).trim().toLowerCase();
      if (t === want) return true;
      if (kind === 'domain') {
        // The control shows "@outlook.com" (with '@') — compare
        // without it, and accept any outlook.com display.
        var tN = t.replace(/^@/, '');
        return tN === want.replace(/^@/, '') || tN.indexOf('outlook.com') >= 0;
      }
      if (kind === 'month') {
        var monthNames = ['january', 'february', 'march', 'april', 'may', 'june', 'july', 'august', 'september', 'october', 'november', 'december'];
        var n = parseInt(valueText, 10);
        if (n >= 1 && n <= 12 && (t === monthNames[n - 1] || t === String(n))) return true;
      }
      if ((kind === 'day' || kind === 'year') && t === String(parseInt(want, 10))) return true;
      // v0.44 (Item 8, corrected): NO alias acceptance — a shown
      // "UK" is NOT "United Kingdom" (Shoaib: full names only).
      // The exact match above is the only country acceptance here.
      return false;
    } catch (e) { return false; }
  }

  function fillCustomDropdown(kind, valueText) {
    // Returns 'done' | 'waiting' | 'failed'.
    try {
      if (pickedKinds[kind] === valueText) {
        // v0.15 (Task 12): a pick from an earlier tick is only
        // trusted while the control still shows it. A re-rendered
        // page (validation error, back-nav, slow SPA swap) can clear
        // the dropdowns while pickedKinds still says "done" — trusting
        // that reported filled=true with EMPTY fields and clicked Next
        // on an empty DOB. When the control is findable and shows
        // something else, drop the stale pick and drive it again.
        var ctl0 = findCustomControl(kind);
        if (!ctl0 || controlShowsValue(ctl0, kind, valueText)) { noteDobPicked(kind, valueText); return 'done'; }
        // v0.36: ONE re-drive only (dobRetries). A control that keeps
        // showing the wrong value after a re-drive is a real page
        // problem, not a timing glitch — re-driving it on every tick
        // is the v0.35 live loop. The second miss fails the step and
        // the driver pauses (dobFailure) for the user to pick by hand.
        if (dobRetries[kind]) { noteDobFailure(kind, 'verify-failed', 'control still shows "' + controlShownText(ctl0) + '" after re-drive, wanted "' + valueText + '"'); return 'failed'; }
        dobRetries[kind] = 1;
        noteDobLog(kind + ' re-drive — control shows "' + controlShownText(ctl0) + '", wanted "' + valueText + '"');
        delete pickedKinds[kind];
      }
      if (pendingDropdown && pendingDropdown.kind === kind) {
        pendingDropdown.tries++;
        if (pickOption(kind, valueText)) {
          pendingDropdown = null; pickedKinds[kind] = valueText;
          noteDobPicked(kind, valueText);
          // v0.35: dismiss the popup right after the pick —
          // Microsoft's dropdowns do not close themselves, and a
          // list left open pollutes the next verification read and
          // makes the next pick search the wrong listbox.
          // v0.36: closeOpenDropdown now closes EVERY open listbox
          // via its owning control — say so when one stays open.
          var closed = closeOpenDropdown(findCustomControl(kind));
          if (!closed) noteDobLog(kind + ' list still open after pick');
          return 'done';
        }
        // v0.40 (Item 7, TIMING): 6 s was shorter than two CDP-Chrome
        // ticks (3.0-4.2 s each) — a slow listbox render timed the
        // drive out before the pick tick ever ran. 15 s still caps
        // a genuinely stuck dropdown; the tries>=3 cap is unchanged.
        if (pendingDropdown.tries >= 3 || Date.now() - pendingDropdown.at > 15000) {
          pendingDropdown = null;
          // v0.17 (Task 1): say WHY it failed — the option is not in
          // the open listbox (name what was there), or the dropdown
          // never opened at all. The next tick re-drives from scratch.
          var seen = listOpenOptionTexts();
          if (seen.length) noteDobFailure(kind, 'option-not-found', '"' + valueText + '" not in list; saw: ' + seen.join(', '));
          else noteDobFailure(kind, 'dropdown-timeout', 'listbox never opened for "' + valueText + '"');
          return 'failed';
        }
        return 'waiting';
      }
      var ctl = findCustomControl(kind);
      if (!ctl) { noteDobFailure(kind, 'control-not-found', 'no ' + kind + ' dropdown/button on this page'); return 'failed'; }
      if (controlShowsValue(ctl, kind, valueText)) { pickedKinds[kind] = valueText; noteDobPicked(kind, valueText); return 'done'; }
      // v0.35: dismiss any other open popup before opening this
      // one, so at most one listbox is ever open (and pickOption
      // can never search the wrong box).
      closeOpenDropdown(null);
      ctl.click();
      // v0.36: remember which control owns the listbox that just
      // opened, so closeOpenDropdown can close THIS box (and only
      // this box) instead of toggling whatever control it is handed.
      try { var _lb = findOpenListbox(); if (_lb) _lb._control = ctl; } catch (e) {}
      pendingDropdown = { kind: kind, value: valueText, tries: 0, at: Date.now() };
      return 'waiting';
    } catch (e) { noteDobFailure(kind, 'write-failed', ''); return 'failed'; }
  }

  function resetDropdownState() { pendingDropdown = null; pickedKinds = {}; pickedDob = ''; dobRetries = {}; dobLogLines = []; dobLogged = {}; }

  // ---------- domain selector — REMOVED (v0.29, Item 11) ----------
  //
  // v0.10 (Task 6) added ensureDomainOutlook — after filling the full
  // address it confirmed the domain selector said @outlook.com and
  // set it when it did not. That drive CAUSED the type→clear loop
  // Shoaib reported (03:47 EST): opening the domain's custom
  // dropdown re-rendered/blurred Microsoft's React form and CLEARED
  // the typed email; the next tick retyped it, the dropdown cleared
  // it again — type → clear → type, Next never clicked. The full
  // address already carries the domain and Microsoft picks it from
  // the value itself (the v0.10 comment said so too), so the domain
  // selector is NEVER touched now — not on the email step, not
  // anywhere. Dropdown-select is DOB-only (month/day/year). The
  // functions (findDomainSelect, domainShowsOutlook,
  // ensureDomainOutlook) are deleted, not left dead: grep for
  // 'domain' in this file finds no dropdown drive any more.

  // ---------- "Get a new email address" (signup variant) ----------
  // ---------- "Get a new email address" (signup variant) ----------

  var newEmailClicked = false;

  function findNewEmailLink() {
    try {
      var els = document.querySelectorAll('a, button, [role="link"], [role="button"]');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el)) continue;
        var t = (el.textContent || '').trim();
        if (/get a new email/i.test(t)) return el;
      }
    } catch (e) {}
    return null;
  }

  function clickNewEmailLink() {
    try {
      var link = findNewEmailLink();
      if (!link) return false;
      link.click();
      newEmailClicked = true;
      return true;
    } catch (e) { return false; }
  }

  // ---------- recovery-email step ("Help protect your account", v0.09) ----------

  // The page asks for an alternate email so the account can be
  // recovered if locked out. Flow: click "Add email" -> an email field
  // appears -> fill the STORED recovery email -> Next -> the code sent
  // to that address is entered by the USER (OTP pause, never automated).
  // The address is NEVER invented: when the account has no stored
  // recovery email, fillStep reports needRecoveryEmail and the driver
  // pauses so the user can type it on the page.
  function findAddEmailButton() {
    try {
      // v0.37 (Item 3): the "Add email" control can also be a submit
      // input (value="Add email") — buttons/links alone missed it.
      var btns = document.querySelectorAll('button, [role="button"], a, input[type="submit"]');
      for (var i = 0; i < btns.length; i++) {
        var b = btns[i];
        if (!isVisible(b)) continue;
        try { if (b.closest && b.closest('#oam-autofill-banner')) continue; } catch (e) {}
        var t = (b.tagName === 'INPUT' ? (b.value || '') : (b.textContent || '')).trim();
        if (/^add email$/i.test(t)) return b;
      }
    } catch (e) {}
    return null;
  }

  // v0.14 (Task 4) + v0.15 (Task 13): the recovery step's SKIP
  // control. Microsoft's label varies by page/country — match the
  // label OR aria-label OR title against one pattern. v0.15 adds the
  // variants the 0.14 pattern missed ("Remind me later", "I'll add
  // it later", "Continue without adding", "No thanks", "Add later",
  // "Set up later", "Not right now"). A "Skip to main content" /
  // "Skip to content" nav link is NOT a skip control (guarded in
  // findSkipRecoveryControl below) — clicking it would only move
  // focus, never advance the page.
  var SKIP_RECOVERY_RE = /skip|not now|not right now|i'?ll (do|add) (this|it) later|do (this|it) later|maybe later|remind me later|add( it| this| email)? later|continue without|no thanks|set up later/i;
  // Clicks on the skip control on THIS recovery page (max 3 — if the
  // page is still on the recovery step after three clicks, the control
  // did not advance anything and the driver must pause for the user).
  // v0.15: 3, was 2 — a slow redirect after the click no longer
  // false-pauses. Reset whenever fillStep runs on any other step.
  var recoverySkipClicks = 0;

  // v0.25 (Item 6): the wanted-country display string the country
  // drive already FAILED for on this page ('' = no failure remembered).
  // A failed country is NOT re-driven every tick — the single
  // pendingDropdown is shared across kinds, so each country re-drive
  // wipes the DOB drive's pending state and the DOB can never finish
  // (the 0.24 live stall: country failed, DOB sat empty forever while
  // the driver waited). Keyed by the wanted value, so a different
  // country re-drives normally; cleared when the step changes.
  var countryFailedFor = '';
  // v0.43 (Item 14): the structured failure the country drive failed
  // with ({kind, reason, detail}), saved before the DOB block clears
  // lastDobFailure — the guard-hit path below re-notes it every tick,
  // so a specific listbox reason (option-not-found / dropdown-timeout)
  // survives to the driver instead of degrading to the generic
  // hand-pick guidance.
  var countryFailedReason = null;

  // Does the country control already show the wanted country (picked
  // by the user by hand, or on an earlier tick)? Cheap read, no drive
  // — used to notice a hand-picked country while the drive is paused
  // after a failure.
  function countryShowsWant(want) {
    try {
      var cEl = findCountry();
      if (cEl) {
        if (cEl.tagName === 'SELECT') {
          var opts = cEl.options || [];
          var idx = cEl.selectedIndex;
          if (idx >= 0 && opts[idx]) {
            var t = String(opts[idx].text || '').trim().toLowerCase();
            // v0.44 (Item 8, corrected): the control SHOWS the option
            // text — the verify judges what the user sees. A value
            // match alone must NOT pass: an option with value
            // "United Kingdom" but text "UK" displays "UK", which is
            // wrong (full names only, never UK/US).
            if (t === String(want).trim().toLowerCase()) return true;
          }
          // v0.39: a blank native element must NOT veto the visible
          // custom dropdown — fall through and check it below (the
          // live v0.37 stall: the page showed the right country in
          // the custom control while a blank native element sat
          // beside it, and this early `false` hid it — a hand-picked
          // country then never cleared the failure guard).
        } else if (cEl.value && String(cEl.value).trim().toLowerCase() === String(want).trim().toLowerCase()) {
          return true;
        }
      }
      var ctl = findCustomControl('country');
      return !!ctl && controlShowsValue(ctl, 'country', want);
    } catch (e) { return false; }
  }

  // v0.37 (Item 1): the text the country control shows right now
  // (native select's selected option, or a custom dropdown's own
  // display text). Used to accept a country Microsoft already
  // shows — the page's own value is simply accepted (v0.43 Item 14:
  // the dropdown IS opened and picked when it shows nothing; this
  // acceptance only covers a value already showing), so a
  // filled DOB is not held hostage by a country the app did not ask
  // for. A placeholder / empty control still blocks Next (never
  // Next on an empty country) with a clear reason.
  function countryShownText() {
    try {
      var cEl = findCountry();
      if (cEl) {
        var t = '';
        if (cEl.tagName === 'SELECT') {
          var opts = cEl.options || [];
          var idx = cEl.selectedIndex;
          if (idx >= 0 && opts[idx]) t = String(opts[idx].text || opts[idx].value || '').trim();
          if (!t) t = (cEl.value || '').trim();
        } else {
          t = (cEl.value || '').trim();
        }
        // v0.39: a blank native element must NOT hide the visible
        // custom dropdown — only return a non-empty native value;
        // otherwise fall through and read the custom control below
        // (the live v0.37 stall: this early-returned '' while the
        // page showed the correct country, so countryShowsAnyValue
        // said no, the v0.37 rescue never fired, and Next never
        // clicked).
        if (t) return t;
      }
      var ctl = findCustomControl('country');
      if (!ctl) return '';
      return controlShownText(ctl);
    } catch (e) { return ''; }
  }
  function countryShowsAnyValue() {
    try {
      var t = countryShownText();
      if (!t) return false;
      // Placeholders — the control is still unpicked.
      if (/^(select|choose|pick)(\s+a)?\s+(a\s+)?(country|region)/i.test(t)) return false;
      if (/^(country|region)(\/region)?$/i.test(t)) return false;
      return true;
    } catch (e) { return false; }
  }

  // v0.21 (Item 2): the BROWSER's own startup-setup screen. The
  // URL gate is the whole safety rule: ONLY the browsers' own
  // welcome pages (edge://welcome, chrome://welcome, about:welcome)
  // count as setup. A Microsoft signup page that says "Continue" or
  // "Next" is NEVER setup — isSetupPage() is false there, so
  // detectStep() never returns 'setup' for it and the setup button
  // finder never runs. The extension content script never even sees
  // these pages (it only runs on Microsoft hosts); the CDP and
  // built-in drivers run this engine directly, so they use it.
  var SETUP_URL_RE = /^(edge|chrome):\/\/welcome([/?#]|$)|^about:welcome([/?#]|$)/i;
  // Clicks on the setup button on THIS setup page (max 3 — same cap
  // as the recovery skip; if the page is still a setup page after
  // three clicks, the control did not advance anything and the
  // driver reports setupStuck so the user clicks by hand). Reset
  // whenever fillStep runs on any other step.
  var setupClicks = 0;
  // Straight ticks with NO setup button on a setup page (3 = stuck:
  // an unknown setup variant the finder does not recognise).
  var setupNoButtonTicks = 0;

  function isSetupPage() {
    try {
      var href = (window.location && window.location.href) || '';
      return SETUP_URL_RE.test(href);
    } catch (e) { return false; }
  }

  // The setup page's own advance control. Two passes so the page is
  // FINISHED properly, not half-skipped: first the forward action
  // (Continue / Get started / Set up / Start browsing / Done / Next),
  // only then the dismissive one (Skip / Not now / No thanks /
  // Remind me later). Label OR aria-label OR title; long text is
  // never a button label. A "Skip to main content" nav link is NOT
  // a setup control (same guard as the recovery skip).
  var SETUP_CONTINUE_RE = /^(continue|get started|set ?up|start browsing|done|next)$/i;
  var SETUP_SKIP_RE = /^(skip|not now|no thanks|remind me later|i'?ll do this later|maybe later)$/i;

  function findSetupButton() {
    try {
      var els = document.querySelectorAll('button, [role="button"], a, [role="link"]');
      var skipCtl = null;
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el)) continue;
        var label = (el.textContent || el.innerText || '').trim();
        if (label.length > 40) continue;
        var aria = (el.getAttribute && (el.getAttribute('aria-label') || el.getAttribute('title') || '')) || '';
        var text = (label || aria).trim();
        if (!text) continue;
        if (/^skip to (main )?content$/i.test(text)) continue;
        if (SETUP_CONTINUE_RE.test(text)) return el;
        if (skipCtl === null && SETUP_SKIP_RE.test(text)) skipCtl = el;
      }
      return skipCtl;
    } catch (e) { return null; }
  }

  function findSkipRecoveryControl() {
    try {
      var els = document.querySelectorAll('button, [role="button"], a, [role="link"], [data-testid*="skip" i]');
      var closeCtl = null; // last resort: a bare X (Close/Dismiss) control
      for (var i = 0; i < els.length; i++) {
        var b = els[i];
        if (!isVisible(b)) continue;
        try { if (b.closest && b.closest('#oam-autofill-banner')) continue; } catch (e) {}
        var t = ((b.textContent || '') + ' ' + (b.getAttribute('aria-label') || '') + ' ' + (b.getAttribute('title') || '')).trim();
        if (!t) continue;
        if (/skip to (main )?content/i.test(t)) continue; // nav link, not a skip control
        if (SKIP_RECOVERY_RE.test(t)) return b;
        if (!closeCtl) {
          var al = (b.getAttribute('aria-label') || '').trim().toLowerCase();
          var tx = (b.textContent || '').trim();
          if (al === 'close' || al === 'dismiss' || tx === '×' || tx === '✕') closeCtl = b;
        }
      }
      return closeCtl;
    } catch (e) {}
    return null;
  }

  function findRecoveryEmailField() {
    try {
      var els = allVisible(['input[name*="recover" i]', 'input[id*="recover" i]', 'input[type="email"]',
        'input[autocomplete="email"]', 'input[placeholder*="email" i]',
        // v0.40 (Item 3): the Protect page's revealed field is none
        // of the above — a plain text input, an "AlternateEmail"
        // name, or an aria-label-only Fluent field. All of those
        // missed it, so "Add email" was clicked and the field was
        // never filled (bare return, silent stall).
        'input[name*="alternate" i]', 'input[name*="email" i]', 'input[id*="email" i]',
        'input[aria-label*="email" i]', 'input[aria-label*="recovery" i]']);
      if (els.length) return els[0];
      // Last resort, recovery step only: the first visible text /
      // email input that is not a search / phone / code / password
      // field. On a recovery page the only such input IS the
      // recovery field — the caller only calls this on that step.
      var any = allVisible(['input[type="text"]', 'input[type="email"]']);
      for (var i = 0; i < any.length; i++) {
        var el = any[i];
        var s = ((el.name || '') + ' ' + (el.id || '') + ' ' + (el.placeholder || '') + ' ' + (el.getAttribute && el.getAttribute('aria-label') || '')).toLowerCase();
        if (/search|phone|code|password|username|login/.test(s)) continue;
        return el;
      }
    } catch (e) {}
    return null;
  }

  function isRecoveryPage() {
    try {
      var h = pageHeading();
      // v0.15 (Task 13): "Help protect your account" was only ONE of
      // Microsoft's headings for this step. "Add a recovery email"
      // used to fall through to the 'email' step (its heading contains
      // "email"), so the recovery/skip branch never ran and the engine
      // filled the USERNAME into the recovery field; "Help us secure
      // your account" / "Keep your account secure" fell through to
      // 'unknown' and nothing happened at all. All variants below are
      // the same step: ask for a recovery contact (or skip it).
      if (/help protect your account|let.?s protect your account|protect your account|add (a |an )?recovery|help us secure your account|secure your account|keep your account secure|add security info|more information required|add an email address/i.test(h)) return true;
      var bodyText = '';
      try { bodyText = (document.body && (document.body.innerText || document.body.textContent)) || ''; } catch (e) {}
      // v0.37 (Item 3): the second Protect page says "Add an email
      // address" + "We'll send codes and security alerts…" — neither
      // the old heading nor the old body patterns matched it, so it
      // fell through to the 'email' step and the engine would have
      // filled the USERNAME into the recovery field.
      if (/add an email so you can safely sign in|add a recovery email|help us secure your account|let.?s protect your account|add (a|an) (recovery|alternate|alternative) (email|phone)|we.?ll send codes and security alerts/i.test(bodyText)) return true;
    } catch (e) {}
    return false;
  }

  // ---------- step detection ----------

  function pageHeading() {
    try {
      var hs = document.querySelectorAll('h1, h2, [role="heading"]');
      for (var i = 0; i < hs.length; i++) {
        var t = (hs[i].innerText || '').trim();
        if (t) return t;
      }
    } catch (e) {}
    return '';
  }

  // v0.42 (Edge live): a post-creation overlay (notice / passkey /
  // "Stay signed in?") can sit on the account home OR the inbox page.
  // The old code only checked the FIRST heading on account.microsoft.com
  // (a page h1 "Welcome back" hid the modal's later h2) and never
  // checked outlook.live.com at all (its branch returned done first),
  // so the notice OK was never clicked on v0.41 Edge. Scan ALL
  // headings; the body text counts only for the notice's exact title
  // phrase (a bare "passkey" / "stay signed in" in body text is a
  // settings link, not a modal — headings only for those two).
  // v0.52 (Item 1): per-document overlay check — postCreationOverlay()
  // runs it on the top document and every same-origin frame, so a
  // notice rendered inside a frame is seen and OK-clicked instead of
  // sitting there while the driver reports 'unknown' (live 2026-12-03).
  function postCreationOverlayIn(doc) {
    try {
      var heads = '';
      var hs = doc.querySelectorAll('h1, h2, [role="heading"]');
      for (var i = 0; i < hs.length; i++) { var ht = (hs[i].innerText || '').trim(); if (ht) heads += ' ' + ht; }
      if (/a quick note/i.test(heads)) return 'notice';
      if (/stay signed in/i.test(heads)) return 'staysignedin';
      if (/create a passkey|set up a passkey|passkey/i.test(heads)) return 'passkey';
      try {
        var b = docBodyText(doc);
        if (/a quick note about your microsoft account/i.test(String(b))) return 'notice';
      } catch (e2) {}
    } catch (e) {}
    return '';
  }

  // v0.53 (Item 3): the notice wording is a variant the overlay
  // patterns miss. The SOLE visible advance control on the whole
  // page (all docs) is a button whose text is exactly "OK" — that
  // IS the notice's OK. Links never count (a "Learn more" link must
  // not block the fallback); any second button (Cancel / Next / ...)
  // vetoes it, and so does a second OK button. Our own banner's
  // buttons never count. Returns the button or null.
  // v0.54 (Item 3): a modal sits OVER a page that has its own
  // visible buttons — the whole-page scan vetoes the modal's OK on
  // those. Tier 1 scans ONLY inside [role="dialog"] /
  // [aria-modal="true"] containers first; the whole-page scan is
  // the fallback when there is no dialog at all.
  function scanOkButtonsIn(roots) {
    try {
      var okBtn = null;
      var others = 0;
      var seen = [];
      for (var i = 0; i < roots.length; i++) {
        var bs = roots[i].querySelectorAll('button, [role="button"], input[type="submit"], input[type="button"]');
        for (var j = 0; j < bs.length; j++) {
          var b = bs[j];
          if (seen.indexOf(b) !== -1) continue;
          seen.push(b);
          if (!isVisible(b) || b.disabled) continue;
          try { if (b.closest && b.closest('#oam-autofill-banner')) continue; } catch (e2) {}
          var txt = ((b.tagName === 'INPUT' ? (b.value || '') : (b.textContent || '')) + '').trim().replace(/\s+/g, ' ');
          var al = ((b.getAttribute && (b.getAttribute('aria-label') || '')) + '').trim().replace(/\s+/g, ' ');
          if (!txt && !al) continue;
          if (/^ok$/i.test(txt) || /^ok$/i.test(al)) { if (okBtn) return null; okBtn = b; }
          else others++;
        }
      }
      if (okBtn && others === 0) return okBtn;
    } catch (e) {}
    return null;
  }
  function findGenericOkButton() {
    try {
      var docs = collectDocs();
      var dialogs = [];
      for (var i = 0; i < docs.length; i++) {
        try {
          var ds = docs[i].querySelectorAll('[role="dialog"], [aria-modal="true"]');
          for (var k = 0; k < ds.length; k++) dialogs.push(ds[k]);
        } catch (e2) {}
      }
      if (dialogs.length) {
        var inDlg = scanOkButtonsIn(dialogs);
        if (inDlg) return inDlg;
      }
      return scanOkButtonsIn(docs);
    } catch (e) {}
    return null;
  }

  // v0.54 (Item 3): the STRICT overlay — headings + the notice's
  // exact title phrase only. detectStep() calls this at the TOP, so
  // a modal wins over any field step on any host; the generic-OK
  // fallback (below) stays late, where a field step has already
  // been ruled out.
  function postCreationOverlayStrict() {
    var r = forEachDoc(function (d) { return postCreationOverlayIn(d); });
    return r || '';
  }

  function postCreationOverlay() {
    var r = postCreationOverlayStrict();
    if (r) return r;
    // v0.53 (Item 3): unclassified post-creation interstitial — the
    // notice wording is a variant the overlay patterns miss (live
    // 2026-12-04: notice not accepted, nothing in the log). A sole
    // "OK" button IS the notice's OK (fillStep clicks it); anything
    // else stays unclassified so a real wizard page is never
    // mis-clicked. GUARD (v0.50 case 7): a sole OK button on a page
    // the engine already knows is done ("Welcome back", "Account
    // created", "You're all set") is NOT a notice — the same
    // first-heading rule detectStep uses for 'done'.
    var _h = pageHeading();
    if (!/welcome|account created|you.?re all set/i.test(_h) && findGenericOkButton()) return 'notice';
    return '';
  }

  // v0.50 (Item 9): what the engine saw on a notice page whose OK
  // button it could not find — visible headings + visible buttons +
  // whether a Microsoft-host iframe exists (the notice may be framed).
  // Truncated; the notice page carries no secret, so nothing here can
  // leak one.
  function noticeDiagTextIn(doc) {
    try {
      var heads = [];
      var hs = doc.querySelectorAll('h1, h2, [role="heading"]');
      for (var i = 0; i < hs.length && heads.length < 5; i++) {
        var ht = (hs[i].innerText || '').trim();
        if (ht) heads.push(ht);
      }
      var btns = [];
      var bs = doc.querySelectorAll('button, [role="button"], a, input[type="submit"], input[type="button"]');
      for (var j = 0; j < bs.length && btns.length < 8; j++) {
        var b = bs[j];
        if (!isVisible(b)) continue;
        var bt = ((b.tagName === 'INPUT' ? (b.value || '') : (b.textContent || '')) + ' ' + (b.getAttribute && (b.getAttribute('aria-label') || ''))).trim().replace(/\s+/g, ' ');
        if (bt) btns.push(bt);
      }
      var framed = '';
      try {
        var frs = doc.querySelectorAll('iframe');
        for (var k = 0; k < frs.length; k++) {
          var fs = (frs[k].getAttribute && (frs[k].getAttribute('src') || '')) || '';
          if (/live\.com|microsoft\.com|microsoftonline\.com/i.test(fs)) { framed = 'ms-iframe:' + fs.substring(0, 80); break; }
        }
      } catch (e2) {}
      // v0.53 (Item 3): the page's actual words, too — the redacted
      // capture (same capture as the 2FA diag), so an unclassified
      // notice is identified by what it says, not guessed. The
      // notice page carries no secret, but the capture redacts one
      // anyway — the same code path must never leak a secret.
      var cap = capturePageTextIn(doc);
      return 'headings=[' + heads.join(' | ') + '] buttons=[' + btns.join(' | ') + ']' + (framed ? ' ' + framed : '') + (cap.snippet ? ' text="' + cap.snippet + '"' : '') + ' hash=' + cap.hash;
    } catch (e) { return ''; }
  }

  // v0.52 (Item 1): the diag reads the document that actually shows
  // the notice (top or frame) — a top-only diag on a framed notice
  // used to report empty headings and no buttons.
  function noticeDiagText() {
    var d = forEachDoc(function (x) { var t = noticeDiagTextIn(x); return (t && t !== 'headings=[] buttons=[]') ? t : ''; });
    return d || noticeDiagTextIn(document);
  }

  // v0.43 (Item 10): the Microsoft Loading interstitial — a black
  // page (Microsoft logo top, spinner, "Loading..." text) that the
  // DOB Next lands on while Microsoft holds the request. The app
  // NEVER auto-reloads: this page is a distinct 'loading' step and
  // the drivers wait on it patiently until the next real step
  // appears. Detection is deliberately strict: "Loading..." text +
  // Microsoft brand (known MS host, or the word in the body) + NO
  // visible fillable field + NO visible actionable button. The
  // spinner is a supporting signal only — its markup varies, so it
  // is never required; a transient false-positive during a normal
  // transition is harmless (the driver just waits one tick).
  function isLoadingPage() {
    try {
      var host = (window.location.hostname || '').toLowerCase();
      var msHosts = ['login.live.com', 'signup.live.com', 'account.microsoft.com', 'login.microsoftonline.com', 'outlook.live.com', 'account.live.com'];
      var b = '';
      try { b = (document.body ? (document.body.innerText || document.body.textContent || '') : ''); } catch (e2) {}
      if (!/loading\.\.\./i.test(String(b))) return false;
      var branded = msHosts.indexOf(host) >= 0 || /microsoft/i.test(String(b));
      if (!branded) return false;
      var fields = document.querySelectorAll('input, select, textarea');
      for (var i = 0; i < fields.length; i++) {
        var f = fields[i];
        if (!isVisible(f)) continue;
        var tp = (f.getAttribute && f.getAttribute('type')) || f.type || '';
        if (String(tp).toLowerCase() === 'hidden') continue;
        return false;
      }
      var btns = document.querySelectorAll('button, [role="button"], input[type="submit"], input[type="button"]');
      for (var j = 0; j < btns.length; j++) {
        var bb = btns[j];
        if (!isVisible(bb)) continue;
        var bt = ((bb.textContent || '').trim() || (bb.getAttribute && bb.getAttribute('aria-label')) || bb.value || '').trim();
        if (/^(next|continue|sign in|create account|back)$/i.test(bt)) return false;
      }
      return true;
    } catch (e) { return false; }
  }

  // v0.43 (Item 10): the DOB currently shown on the page (month/day/
  // year, native or custom). The Next-retry counter is keyed by this
  // signature, so any DOB edit invalidates the count.
  // v0.50 (Item 10 — MANUAL DOB): the engine NEVER fills a date of
  // birth. These two readers only OBSERVE what the user typed on the
  // page, so the app record can be set to the typed DOB (the DOB the
  // account is created with is the DOB he typed, never a silent
  // random one). dobPageValue returns 'yyyy-MM-dd' or ''; a custom
  // dropdown's shown text is read the same way the country gate
  // reads it (controlShownText). The old DOB Next retry machinery
  // (dobPageSignature / dobNextNoteClick / dobNextStuck /
  // resetDobNext / dobNextAttempts / DOB_NEXT_MAX) is DELETED with
  // the auto-fill — the engine never clicks Next on a DOB page, so
  // there is no retry cap left to trip.
  function dobPageValue() {
    try {
      var dt = findDateInput();
      if (dt && dt.value) {
        var v = String(dt.value).trim();
        if (/^\d{4}-\d{2}-\d{2}$/.test(v)) return v;
        var mp = v.match(/^(\d{1,2})[\/\-](\d{1,2})[\/\-](\d{4})$/);
        if (mp) {
          var mm = parseInt(mp[1], 10), dd = parseInt(mp[2], 10), yy = parseInt(mp[3], 10);
          if (mm >= 1 && mm <= 12 && dd >= 1 && dd <= 31 && yy >= 1900 && yy <= 2100)
            return yy + '-' + (mm < 10 ? '0' : '') + mm + '-' + (dd < 10 ? '0' : '') + dd;
        }
        return '';
      }
      var m = null, d = null, y = null;
      try { m = findMonth(); } catch (e) {}
      try { d = findDay(); } catch (e) {}
      try { y = findYear(); } catch (e) {}
      var mv = '', dv = '', yv = '';
      if (m) mv = String(m.value || '').trim();
      else { var mc = findCustomControl('month'); if (mc) mv = controlShownText(mc); }
      if (d) dv = String(d.value || '').trim();
      else { var dc = findCustomControl('day'); if (dc) dv = controlShownText(dc); }
      if (y) yv = String(y.value || '').trim();
      else { var yc = findCustomControl('year'); if (yc) yv = controlShownText(yc); }
      if (!mv || !dv || !yv) return '';
      var mn = parseInt(mv, 10);
      if (isNaN(mn)) mn = monthNameToNum(mv);
      var dn = parseInt(dv, 10), yn = parseInt(yv, 10);
      if (!mn || mn < 1 || mn > 12 || !dn || dn < 1 || dn > 31 || !yn || yn < 1900 || yn > 2100) return '';
      return yn + '-' + (mn < 10 ? '0' : '') + mn + '-' + (dn < 10 ? '0' : '') + dn;
    } catch (e) { return ''; }
  }
  function dobFilledOnPage() { try { return dobPageValue() !== ''; } catch (e) { return false; } }

  function detectStep() {
    try {
      var host = window.location.hostname;
      var path = window.location.pathname || '';
      // v0.21 (Item 2): the browser's own startup-setup page — checked
      // FIRST, before any field/heading test, so a setup page's own
      // Continue button is never mistaken for a signup step.
      if (isSetupPage()) return 'setup';
      // v0.54 (Item 3): the notice / passkey / stay-signed-in modal
      // wins over EVERY field step on EVERY host. The old code
      // checked the overlay only after the field branches, so a
      // modal sitting over a page with a visible password/email
      // field was read as that field step and the OK was never
      // clicked (live 2026-12-06: no notice line at all). Strict
      // patterns only here (headings + exact title phrase); the
      // generic-OK fallback stays at the late position below, where
      // a field step has already been ruled out.
      var _ovTop = postCreationOverlayStrict();
      if (_ovTop) return _ovTop;
      // v0.42 (Edge live): the overlay wins over 'done' on the inbox
      // page too — a notice modal can sit on /mail|/owa, and the old
      // unconditional return reported done without ever looking.
      if (host === 'outlook.live.com' && (path.indexOf('/mail') === 0 || path.indexOf('/owa') === 0 || path === '/')) { var _ov0 = postCreationOverlay(); if (_ov0) return _ov0; return 'done'; }
      // v0.25 (Item 10): post-creation landing — after the notice /
      // passkey / stay-signed-in steps the browser lands on the
      // Microsoft account home page, NOT the inbox. That IS done:
      // the account exists. Without this the app never fired
      // FillFinished (no auto-save, no 2FA queue) and the window
      // just sat there. Only the home page itself — /security and
      // /proofs/* are wizard pages, never done.
      if (host === 'account.microsoft.com' && (path === '/' || path === '')) {
        // v0.40 (Item 4): a post-creation notice / passkey prompt /
        // "Stay signed in?" can be a MODAL on the account home page —
        // the old code returned 'done' here first, so the notice
        // branch (auto-OK) was dead code on that page shape and the
        // flow sat on the notice forever. The overlay wins over
        // 'done'; a plain home page (no overlay) still returns done.
        // v0.42: first-heading-only hid the modal behind a page h1 —
        // scan all headings (postCreationOverlay), same rule as above.
        var _ovH = postCreationOverlay();
        if (_ovH) return _ovH;
        return 'done';
      }
      // v0.43 (Item 10): the Microsoft Loading interstitial — checked
      // AFTER the done-branches above (a loading inbox/home still
      // reports done, as today) and BEFORE any field check, so the
      // drivers wait on it instead of reading it as 'unknown'.
      if (isLoadingPage()) return 'loading';
      if (findPassword()) return 'password';
      if (findFirst() || findLast()) return 'name';
      if (findCountry() || findCustomControl('country')) return 'country';
      if (findMonth() || findDay() || findYear() || findDateInput()
        || findCustomControl('month') || findCustomControl('day') || findCustomControl('year')) return 'dob';
      // Recovery-email page (v0.09): checked BEFORE 'email' — the page
      // has an email input after "Add email", and the generic email step
      // would fill it with the USERNAME (wrong field, wrong value).
      if (isRecoveryPage()) return 'recovery';
      if (findEmail()) return 'email';
      // Heading fallback: fields renamed, but the page title still says
      // which step this is. Never leave the flow stuck on "unknown"
      // when the heading is clear.
      var h = pageHeading();
      if (/password/i.test(h)) return 'password';
      if (/your name|what.?s your name/i.test(h)) return 'name';
      if (/country|region|where are you from/i.test(h)) return 'country';
      // v0.17 (Task 1): "Add some details" is Microsoft's heading for
      // the country + DOB page (Shoaib's 0.16 screenshot) — it names
      // no field, so the old patterns missed it and the DOB step was
      // only found via the dropdowns.
      if (/date of birth|birthday|when were you born|add some details/i.test(h)) return 'dob';
      // v0.25 (Items 7-9): post-creation pages — checked BEFORE the
      // generic email fallback (it would match "Stay signed in?"
      // via "sign in" and call it 'email', stalling the flow: there
      // is no email field on that page). These pages have no fillable
      // fields, so the field checks above already passed them by.
      // v0.50 (Item 9): the notice / passkey / stay-signed-in pages
      // are checked with postCreationOverlay() (ALL headings + the
      // notice's exact title phrase in body text) on EVERY host —
      // the old first-heading-only read missed a modal whose heading
      // is not the page's first h1/h2 (his 12:22 live report: the
      // notice sat unclicked after recovery mail + OTP). The overlay
      // check already ran on outlook.live.com + account.microsoft.com
      // '/' above; this extends the same rule to the signup hosts.
      var _ov = postCreationOverlay();
      if (_ov) return _ov;
      if (/help protect your account|let.?s protect your account|protect your account|add (a |an )?recovery|secure your account|add security info|more information required/i.test(h)) return 'recovery';
      if (/email|sign.?in|create your/i.test(h)) return 'email';
      if (/welcome|account created|you.?re all set/i.test(h)) return 'done';
      if (host === 'outlook.live.com') return 'done';
      return 'unknown';
    } catch (e) { return 'unknown'; }
  }

  // ---------- challenge detection ----------

  // Microsoft "Let's prove you're human" — press-and-hold button.
  // DETECTION ONLY: the hold itself is NEVER automated (the user does
  // it — automating a human check would bypass Microsoft's security).
  // This exists so the drivers can pause with the RIGHT guidance and
  // auto-resume once the user finishes. Returns true when the page is
  // the press-and-hold challenge.
  function findPressHold() {
    try {
      var h = pageHeading();
      if (/let.?s prove you.?re human/i.test(h)) return true;
      var btns = document.querySelectorAll('button, [role="button"]');
      for (var i = 0; i < btns.length; i++) {
        var b = btns[i];
        if (!isVisible(b)) continue;
        // Never match our own banner's Resume button (it says "Resume").
        try { if (b.closest && b.closest('#oam-autofill-banner')) continue; } catch (e) {}
        var t = ((b.textContent || '') + ' ' + (b.getAttribute('aria-label') || '')).trim();
        if (/press and hold/i.test(t)) return true;
      }
    } catch (e) {}
    return false;
  }

  // Steps that FILL fields — a page on one of these is a fill page,
  // never an OTP page. A bare input[inputmode="numeric"] on such a
  // page is the DOB Day/Year field, not a code input.
  var FILL_STEPS = ['email', 'password', 'name', 'country', 'dob', 'recovery', 'setup', 'notice', 'passkey', 'staysignedin'];
  // Page text that corroborates a code was actually sent.
  var OTP_CODE_TEXT_RE = /enter the code|code sent|we sent a code|verification code|enter your code|six-?digit code/i;

  function challengePresent() {
    try {
      // Press-and-hold human check (v0.09) — most specific first.
      if (findPressHold()) return 'presshold';
      if (document.querySelector('iframe[src*="captcha" i], .g-recaptcha, [id*="captcha" i], [data-testid*="captcha" i], [class*="hcaptcha" i], [id*="hcaptcha" i]')) return 'captcha';
      var tel = firstVisible(['input[type="tel"]']);
      if (tel) return 'phone';
      // OTP, corroborated only (v0.27, Item 2): an input whose own
      // name/id/placeholder/autocomplete says otp/code/verification
      // IS a code input. A bare input[inputmode="numeric"] is NOT —
      // the DOB page's Day/Year Fluent text inputs carry
      // inputmode="numeric", and the old bare check paused the whole
      // flow on the DOB page as if an OTP had been asked.
      var otp = firstVisible(['input[name*="otp" i]', 'input[name*="code" i]', 'input[name*="verification" i]', 'input[autocomplete="one-time-code"]']);
      if (otp) return 'otp';
      // Bare numeric: only when this is NOT a fill step at all, AND
      // the page itself says a code was sent. A real OTP page
      // detects as no fill step; a DOB page detects as 'dob' and
      // skips this check entirely.
      var stepNow = '';
      try { stepNow = detectStep(); } catch (e) {}
      if (FILL_STEPS.indexOf(stepNow) === -1) {
        var bare = firstVisible(['input[inputmode="numeric"]']);
        if (bare) {
          var bodyText = '';
          try { bodyText = document.body ? ((document.body.innerText || '') + ' ' + (document.body.textContent || '')) : ''; } catch (e) {}
          if (OTP_CODE_TEXT_RE.test(bodyText)) return 'otp';
        }
      }
      var alerts = document.querySelectorAll('[role="alert"], [aria-live="assertive"]');
      for (var i = 0; i < alerts.length; i++) {
        if (isVisible(alerts[i]) && /verif|code sent|enter the code|captcha/i.test(alerts[i].textContent || '')) return 'captcha';
      }
    } catch (e) {}
    return '';
  }

  // ---------- taken-username detection ----------

  var TAKEN_RE = /already|taken|not available|isn'?t available|try another|in use|already exists/i;

  function findTakenError(emailEl) {
    try {
      var els = document.querySelectorAll('[role="alert"], [aria-live="assertive"], [class*="error" i], [id*="error" i]');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (isVisible(el) && TAKEN_RE.test(el.textContent || '')) return (el.textContent || '').trim();
      }
      var node = emailEl;
      for (var level = 0; level < 2 && node; level++) {
        node = node.parentElement;
        if (!node) break;
        var errKids = node.querySelectorAll('[class*="error" i], [id*="error" i], [role="alert"]');
        for (var j = 0; j < errKids.length; j++) {
          if (TAKEN_RE.test(errKids[j].textContent || '')) return (errKids[j].textContent || '').trim();
        }
      }
    } catch (e) {}
    return null;
  }

  // ---------- creation-block detection (v0.08) ----------
  // Microsoft sometimes refuses the signup outright ("can't create your
  // account", "try again later", "unusual activity"). This only REPORTS
  // the outcome — it never bypasses anything. Guarded against false
  // positives two ways: the text must be short (an alert/heading, not a
  // whole page container) and NO fillable field may be visible — a block
  // page shows an error INSTEAD of a form, so a step that still has a
  // field can never report a block.
  var BLOCK_RE = /can.?t create your account|try again later|unusual activity|too many (attempts|sign.?ups)|account.{0,20}blocked|sign.?up is (temporarily )?unavailable|we.?ve blocked|creation failed/i;
  function findBlockError() {
    try {
      var hasField = findEmail() || findPassword() || findFirst() || findLast()
        || findCountry() || findMonth() || findDay() || findYear() || findDateInput();
      if (hasField) return '';
      var els = document.querySelectorAll('h1, h2, [role="alert"], [aria-live="assertive"], [class*="error" i], [id*="error" i]');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el)) continue;
        var t = (el.textContent || '').trim();
        if (t.length > 0 && t.length <= 200 && BLOCK_RE.test(t)) return t.substring(0, 120);
      }
      var h = pageHeading();
      if (h && h.length <= 200 && BLOCK_RE.test(h)) return h.trim().substring(0, 120);
    } catch (e) {}
    return '';
  }

  // ---------- Next button ----------

  function clickNext() {
    try {
      // Throttle: at most one Next click per step per 4s, so a slow page
      // never gets double-clicked (the built-in driver relied on this;
      // the content script's poll re-clicks while the step is unchanged).
      var now = Date.now();
      var stepNow = '';
      try { stepNow = detectStep(); } catch (e) {}
      if (window.__oamNextAt && window.__oamNextStep === stepNow && (now - window.__oamNextAt) < 4000) return false;
      // Human-like pacing (v0.08): never click Next in the same instant a
      // field was written — wait out the short random pause first. The
      // driver calls clickNext() again on the next tick.
      if (!paceReady()) return false;
      // v0.50 (Item 10 — MANUAL DOB): the DOB Next retry cap is DELETED
      // with the auto-fill — the engine never clicks Next on a DOB
      // page, so there is no retry cap left to trip.
      var btn = firstVisible(['button[type="submit"]', '#idSIButton9', 'input[type="submit"]']);
      if (btn && !btn.disabled) { btn.click(); window.__oamNextAt = now; window.__oamNextStep = stepNow; return true; }
      var buttons = document.querySelectorAll('button');
      for (var i = 0; i < buttons.length; i++) {
        var b = buttons[i];
        if (isVisible(b) && !b.disabled && /^(next|continue|sign in)$/i.test((b.textContent || '').trim())) { b.click(); window.__oamNextAt = now; window.__oamNextStep = stepNow; return true; }
      }
    } catch (e) {}
    return false;
  }

  // ---------- per-step fill ----------

  function emailValueForStep(data) {
    try {
      // v0.10 (Task 6, CORRECTED per Shoaib 04:42 EST): FULL email
      // EVERYWHERE — including signup's "Get a new email address"
      // field. His experience: typing the full address lets Microsoft
      // pick the domain itself, while a bare username errors ("enter
      // the full email"). The username wins over a stale stored email:
      // after a taken-retry the variant IS the address to fill.
      if (data.username) return data.username.split('@')[0] + '@outlook.com';
      if (data.email && data.email.indexOf('@') >= 0) return data.email;
      if (data.email) return data.email.split('@')[0] + '@outlook.com';
      return '';
    } catch (e) { return ''; }
  }

  function usernameValueForRetry(data) {
    // v0.12 (Shoaib 05:53 EST): a taken-username RETRY fills the BARE
    // username only (base + new digits) — NO @outlook.com, NO .com.
    // The domain was already set by the first (FULL) fill; refilling
    // the full address confuses the field/domain. First fill stays
    // FULL (emailValueForStep above) — this is ONLY for retries.
    try {
      if (data.username) return data.username.split('@')[0];
      if (data.email) return data.email.split('@')[0];
      return '';
    } catch (e) { return ''; }
  }

  // v0.43 (Item 14): pick the country from the custom ComboBox
  // listbox, DOB-style — his YES (2026-12-01) overrides the v0.29
  // rule that left the country dropdown alone. The engine opens the
  // listbox and CLICKS the wanted option (same fillCustomDropdown /
  // pickOption machinery as month/day/year). HARD BOUNDARY (v0.41
  // silent-stall lesson, unchanged): NEVER type into the ComboBox
  // filter input — writing there reverts on blur and Next never
  // clicks. Only the listbox click is allowed.
  function pickCountryFromListbox(want) {
    // Returns 'done' | 'waiting' | 'failed'.
    var r = fillCustomDropdown('country', want);
    if (r === 'done') {
      // (b) VERIFY the shown value matches the wanted country before
      // proceeding — the pick click lands a tick before React shows
      // it, so a not-yet-shown value waits (the next tick re-verifies
      // via the pickedKinds stale-check, which re-drives once and
      // then fails loud). Never Next on a wrong / not-shown value.
      if (!countryShowsWant(want)) return 'waiting';
      return 'done';
    }
    return r;
  }

  function fillCountryField(data) {
    // Returns 'done' | 'waiting' | 'failed'.
    // v0.43 (Item 14): a custom country dropdown IS opened now (his
    // YES) — via pickCountryFromListbox above. A native <select> is
    // still set directly, a plain text input is still typed into.
    // No control at all => 'failed' with the reason noted; the caller
    // still attempts the DOB below, the driver reports the reason
    // after 3 ticks, and the user picks the country by hand —
    // watch mode resumes by itself once the country holds a value
    // (the country step's countryFailedFor guard checks that).
    try {
      var want = countryDisplay(data.country);
      var cEl = findCountry();
      if (cEl) {
        if (cEl.tagName === 'SELECT') return setSelect(cEl, want) ? 'done' : 'failed';
        // v0.41 (Item A): a ComboBox filter input holds typed text
        // only until blur — writing the country into it reports
        // 'done' on the write tick, then the gate reads the reverted
        // '' and Next never clicks, with NO failure ever surfaced
        // (silent stall). Never write into it: open the LISTBOX and
        // click the option instead (v0.43 Item 14). A shown country
        // is still accepted by the caller's countryShowsAnyValue
        // rescue.
        if (isComboBoxInput(cEl)) return pickCountryFromListbox(want);
        if (!cEl.value) return fillField(cEl, want) ? 'done' : 'failed';
        return 'done';
      }
      // No native control — a custom ComboBox may still be there.
      if (findCustomControl('country')) return pickCountryFromListbox(want);
      noteDobFailure('country', 'control-not-found', 'country is a custom dropdown — left alone, pick "' + want + '" by hand');
      return 'failed';
    } catch (e) { return 'failed'; }
  }

  // v0.25 (Items 7-9): the visible button/link whose trimmed text
  // matches exactly (a submit input's value counts too). Used by the
  // post-creation steps — each branch only runs on its own
  // heading-gated step, so a bare "OK" / "No" / "Cancel" can never
  // fire on the wrong page.
  // v0.52 (Item 1): per-document button finder — findButtonByText()
  // runs it on the top document and every same-origin frame, so a
  // notice OK inside a frame is clicked, not missed.
  function findButtonByTextIn(doc, re) {
    try {
      var els = doc.querySelectorAll('button, [role="button"], a, input[type="submit"], input[type="button"]');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el) || el.disabled) continue;
        var t = (el.tagName === 'INPUT' ? (el.value || '') : (el.textContent || '')).trim().replace(/\s+/g, ' ');
        if (t && re.test(t)) return el;
        // v0.50 (Item 9): a button with no visible text (icon-only)
        // can still carry its label in aria-label / title — the
        // notice OK on Microsoft's page did.
        var al = ((el.getAttribute && (el.getAttribute('aria-label') || el.getAttribute('title'))) || '').trim().replace(/\s+/g, ' ');
        if (al && re.test(al)) return el;
      }
    } catch (e) {}
    return null;
  }

  function findButtonByText(re) {
    var b = forEachDoc(function (d) { return findButtonByTextIn(d, re); });
    return b || null;
  }

  function fillStep(step, data) {
    // Fills the current step's fields. Returns:
    // {filled, newEmailClicked, waiting, fields[]}
    // filled=false means "not ready yet — poll again, do NOT click Next".
    var res = { filled: false, newEmailClicked: false, waiting: false, fields: [] };
    // v0.14 (Task 4): leaving the recovery step forgets its skip-click
    // count, so a later recovery page (or a fresh signup) gets a full
    // two clicks again.
    if (step !== 'recovery') recoverySkipClicks = 0;
    if (step !== 'setup') { setupClicks = 0; setupNoButtonTicks = 0; }
    // v0.25 (Item 6): leaving the country step forgets a remembered
    // country failure — a later country page drives fresh.
    // v0.43 (Item 14): the saved reason goes with it (the two are a
    // pair — a stale reason would otherwise be re-noted for the next
    // account's country page).
    if (step !== 'country') { countryFailedFor = ''; countryFailedReason = null; }
    try {
      // v0.21 (Item 2): browser startup-setup screen — click the
      // browser's own Continue/Skip (max 3 clicks, then setupStuck).
      // No signup data is touched here; the drivers keep polling, so
      // the signup page fills as soon as it appears. No button for 3
      // straight ticks is also stuck (unknown setup variant) — the
      // user clicks by hand.
      if (step === 'setup') {
        if (setupClicks >= 3) { res.waiting = false; res.setupStuck = true; return res; }
        var setupBtn = findSetupButton();
        if (setupBtn) {
          setupNoButtonTicks = 0;
          setupClicks++;
          try { setupBtn.click(); } catch (e) {}
          res.waiting = true; res.setupClicked = true;
        } else if (++setupNoButtonTicks >= 3) {
          res.waiting = false; res.setupStuck = true;
        } else {
          res.waiting = true;
        }
        return res;
      }
      if (step === 'email') {
        // Signup variant: the first screen wants a FULL email and shows
        // "Get a new email address". Click it once; the form switches
        // to username mode and the next poll fills the username.
        if (window.location.hostname === 'signup.live.com' && !newEmailClicked) {
          if (findNewEmailLink()) {
            if (clickNewEmailLink()) { res.newEmailClicked = true; return res; }
          }
        }
        var emailEl = findEmail();
        if (!emailEl) return res;
        // v0.12: on a taken-retry fill (data.retryFill) use the BARE
        // username only — the domain was already set by the first FULL
        // fill. First fill stays FULL (emailValueForStep).
        var val = data.retryFill ? usernameValueForRetry(data) : emailValueForStep(data);
        // v0.34 (REBUILD): verify-before-Next — writeVerifiedField
        // returns 'done' (exact value + survives the inline blur
        // test), 'failed' (3 calls could not land it), 'rejected'
        // (Microsoft shows a validation error and the field holds a
        // value — NEVER retype it; the driver banners the reason
        // and the user fixes it by hand) or 'waiting' (the user is
        // typing in the field right now). A partial value is never
        // trusted and Next is never clicked on it.
        if (val) {
          var ew = writeVerifiedField(emailEl, val, 'email');
          if (ew === 'waiting') { res.waiting = true; return res; }
          if (ew === 'rejected') { res.writeFailure = rejectedText('email', emailEl, val); return res; }
          if (ew === 'failed') { res.writeFailure = writeFailureText('email', emailEl, val); return res; }
        }
        if (!emailEl.value) return res;
        // v0.40: normalised acceptance (writeMatches) — a page that
        // stripped "@outlook.com" on blur still counts as filled.
        if (val && !writeMatches('email', emailEl.value, val)) return res;
        // v0.29 (Item 11): the domain selector is NEVER touched on
        // the email step — no setSelect, no fillCustomDropdown
        // ('domain'). The old ensureDomainOutlook call stood here
        // and opened the domain dropdown, which re-rendered the
        // form and CLEARED the typed email (type → clear → retype
        // loop, Next never clicked). The full address already
        // carries the domain; Microsoft picks it from the value.
        // Dropdown-select is DOB-only (month/day/year).
        res.filled = true;
        res.fields = ['email'];
        return res;
      }
      if (step === 'password') {
        var pwEl = findPassword();
        if (!pwEl) return res;
        // v0.29 (Item 7): verify-before-Next, same as email — a
        // partial password is retried, never trusted.
        if (data.password) {
          var pw = writeVerifiedField(pwEl, data.password, 'password');
          if (pw === 'waiting') { res.waiting = true; return res; }
          if (pw === 'rejected') { res.writeFailure = rejectedText('password', pwEl, data.password); return res; }
          if (pw === 'failed') { res.writeFailure = writeFailureText('password', pwEl, data.password); return res; }
        }
        if (!pwEl.value) return res;
        if (data.password && pwEl.value !== data.password) return res;
        res.filled = true;
        res.fields = ['password'];
        return res;
      }
      if (step === 'name') {
        var f = findFirst(), l = findLast();
        // v0.29 (Item 7): verify-before-Next, same as email — a
        // partial first/last name is retried, never trusted.
        if (f && data.firstName) {
          var fw = writeVerifiedField(f, data.firstName, 'first name');
          if (fw === 'waiting') { res.waiting = true; return res; }
          if (fw === 'rejected') { res.writeFailure = rejectedText('first name', f, data.firstName); return res; }
          if (fw === 'failed') { res.writeFailure = writeFailureText('first name', f, data.firstName); return res; }
        }
        if (l && data.lastName) {
          var lw = writeVerifiedField(l, data.lastName, 'last name');
          if (lw === 'waiting') { res.waiting = true; return res; }
          if (lw === 'rejected') { res.writeFailure = rejectedText('last name', l, data.lastName); return res; }
          if (lw === 'failed') { res.writeFailure = writeFailureText('last name', l, data.lastName); return res; }
        }
        if (f && !f.value) return res;
        if (l && !l.value) return res;
        if (f && data.firstName && f.value !== data.firstName) return res;
        if (l && data.lastName && l.value !== data.lastName) return res;
        if (!f && !l) return res;
        res.filled = true;
        res.fields = ['first name', 'last name'];
        return res;
      }
      if (step === 'country') {
        var wantCountry = countryDisplay(data.country);
        var rc;
        if (countryFailedFor === wantCountry) {
          // Already failed for this wanted country — do NOT re-drive
          // it. The single pendingDropdown is shared across kinds, so
          // each country re-drive wipes the DOB drive's pending state
          // and the DOB can never finish (the 0.24 live stall). A
          // country the USER picked by hand meanwhile still counts
          // (checked cheaply, no drive) and clears the failure.
          if (countryShowsWant(wantCountry)) { countryFailedFor = ''; rc = 'done'; }
          else {
            rc = 'failed';
            // v0.37 (Item 1): re-record the reason every tick — the
            // DOB drive clears lastDobFailure when it fills, so
            // without this the banner/log degrades to the bare
            // 'country: control-not-found' fallback after tick 1.
            // v0.43 (Item 14): re-note the SAVED specific reason
            // (option-not-found / dropdown-timeout from the listbox
            // pick) when one exists; the generic hand-pick guidance
            // only when nothing was recorded.
            if (countryFailedReason && countryFailedReason.reason) noteDobFailure(countryFailedReason.kind || 'country', countryFailedReason.reason, countryFailedReason.detail || '');
            else noteDobFailure('country', 'control-not-found', 'country is a custom dropdown — left alone, pick "' + wantCountry + '" by hand');
          }
        } else {
          rc = fillCountryField(data);
          if (rc === 'failed') { countryFailedFor = wantCountry; countryFailedReason = lastDobFailure ? { kind: lastDobFailure.kind, reason: lastDobFailure.reason, detail: lastDobFailure.detail } : null; }
          else if (rc === 'done') { countryFailedFor = ''; countryFailedReason = null; }
        }
        // v0.37 (Item 1): the page already shows a country (not the
        // wanted one, but a real one — e.g. Microsoft pre-selected
        // the IP country) — accept it. The DOB below still fills and
        // Next clicks; the shown value is logged so the driver can
        // say which country the account got.
        if (rc === 'failed' && countryShowsAnyValue()) {
          countryFailedFor = '';
          countryFailedReason = null;
          rc = 'done';
          res.countryShown = countryShownText();
          noteDobLog('country shows "' + res.countryShown + '" — accepted, not "' + wantCountry + '"');
        }
        if (rc === 'waiting') { res.waiting = true; return res; }
        if (rc === 'failed') {
          // v0.25 (Item 6): a country that will not fill used to stall
          // SILENTLY — bare return, no reason, DOB never attempted,
          // the driver saw filled=false and waited forever while the
          // DOB dropdowns sat empty (his 0.24 screenshot). Surface
          // the recorded reason (the custom-dropdown drive notes it)
          // AND still attempt the DOB below, like the 'dob' branch
          // does — a country failure must never block the DOB fill.
          // The driver reports the reason after 3 ticks and the user
          // picks the country by hand; watch mode resumes by itself.
          res.dobFailure = dobFailureText() || 'country: control-not-found';
          res.dobFailures = lastDobFailure ? [lastDobFailure] : [];
          // Fall through to the DOB block — do NOT return yet.
        } else {
          res.fields = ['country'];
        }
        // v0.50 (Item 10 — MANUAL DOB): country and DOB sometimes
        // share one page — the country still fills, but the DOB is
        // NEVER filled by the engine. If the page shows DOB fields,
        // the user types the DOB (the form's DOB, named in the pause
        // guidance) and clicks Next himself; the engine only reports
        // what he typed (dobTyped) so the app record matches the
        // page. NOTE: res.filled IS set true below once the country
        // fills — the "no Next while the DOB is empty" guard lives in
        // the DRIVERS, not here: FillDriverScript returns early on
        // needDob and content.js pauses on needDob, both BEFORE the
        // clickNext line, so Next is never clicked on an empty DOB.
        if (findMonth() || findDay() || findYear() || findDateInput()
          || findCustomControl('month') || findCustomControl('day') || findCustomControl('year')) {
          if (dobFilledOnPage()) {
            res.dobManualFilled = true;
            res.dobTyped = dobPageValue();
          } else {
            res.needDob = true;
          }
        }
        // A failed country never clicks Next — even with a filled
        // DOB (the driver's allStepFieldsFilled('country') gates it
        // too). The surfaced reason above is what un-sticks it.
        if (rc === 'failed') return res;
        if (res.countryShown) res.dobLog = dobLogText();
        res.filled = true;
        return res;
      }
      // v0.25 (Items 7-9): post-creation pages. Each clicks its ONE
      // button and reports waiting=true — the page advances itself
      // and the next tick sees the new step. No Next is ever clicked
      // here (there is none on these pages) and no verification is
      // ever touched.
      if (step === 'notice') {
        // Item 7: "A quick note about your Microsoft account" + OK.
        // Informational only — auto-OK is allowed, same line as the
        // other non-verification steps.
        // v0.50 (Item 9): when the OK button cannot be found, say so
        // LOUDLY (noticeNoButton + noticeDiag) instead of ticking
        // silently — the drivers pause with guidance and log what the
        // engine saw (headings, buttons, iframe hint), so the next
        // live report names the exact page shape.
        var okBtn = findButtonByText(/^(ok|okay|got it)$/i);
        // v0.54 (Item 3): the detector may have found this notice
        // through the generic-OK fallback (a sole OK button the
        // text finder reads differently) — try that button too
        // before reporting no-button.
        if (!okBtn) okBtn = findGenericOkButton();
        if (okBtn) {
          okBtn.click();
          // v0.53 (Item 3): the click is logged with what the page
          // actually said (capture) — a clicked notice must leave
          // the same evidence as an unclickable one.
          res.noticeDiag = noticeDiagText();
          res.waiting = true;
          return res;
        }
        res.noticeNoButton = true;
        res.noticeDiag = noticeDiagText();
        return res;
      }
      if (step === 'passkey') {
        // Item 8: Microsoft asks for a passkey after creation.
        // Page-level Cancel/Skip/Not now ONLY — a native Windows
        // Hello / OS-level dialog lives outside the page and can
        // never be clicked from here; the user cancels that one by
        // hand (accepted fallback) and the flow resumes.
        var cancelBtn = findButtonByText(/^(cancel|skip|not now|no thanks|i.?ll do this later|maybe later)$/i);
        if (cancelBtn) { cancelBtn.click(); res.waiting = true; return res; }
        return res; // no page-level cancel — OS dialog or wait
      }
      if (step === 'staysignedin') {
        // v0.42 (Edge live): YES, not NO. v0.25 ordered NO ("never stay
        // signed in on a creation browser") — but NO issues a SESSION-only
        // cookie: the login dies the moment the browser closes, so a
        // Dashboard Open after any close/update asks to sign in again
        // (live v0.41 Edge). The per-account profile IS this login's
        // persistent home — the session must survive browser restarts,
        // so YES persists it. Reversal of the v0.25 order, flagged in
        // the v0.42 delivery report: say the word and it goes back to NO.
        var yesBtn = findButtonByText(/^yes$/i);
        if (yesBtn) { yesBtn.click(); res.waiting = true; return res; }
        return res; // no Yes button yet — wait
      }
      if (step === 'dob') {
        // v0.17 (Task 1): country + DOB share one page ("Add some
        // details") — fill the country too when it is here, so the
        // flow never clicks Next with an empty country. A country
        // failure does NOT block the DOB fill below — the next tick
        // re-detects 'country' and drives it then.
        // v0.43 (Item 14): a custom country dropdown IS opened now
        // (his YES — listbox pick, DOB-style; NEVER type into the
        // filter input, v0.41). fillCountryField drives it; an unfilled
        // country NEVER clicks Next — same rule as the country
        // branch ("a failed country never clicks Next, even with a
        // filled DOB"): the DOB still fills, the reason is
        // surfaced, and the driver reports it after 3 ticks; watch
        // mode resumes by itself once the user picks the country
        // by hand (countryShowsWant below).
        var countryOk = true;
        var countryReason = '';
        if (findCountry() || findCustomControl('country')) {
          var crc = fillCountryField(data);
          if (crc === 'waiting') { res.waiting = true; return res; }
          if (crc === 'failed') {
            // Capture the reason NOW: a clean DOB fill below clears
            // the remembered failure, and the reason would be lost.
            countryReason = dobFailureText() || 'country: control-not-found';
            // v0.37 (Item 1): same acceptance as the 'country'
            // branch — a real shown country counts, whatever it is.
            if (countryShowsAnyValue()) {
              res.countryShown = countryShownText();
              noteDobLog('country shows "' + res.countryShown + '" — accepted, not "' + countryDisplay(data.country) + '"');
            } else if (!countryShowsWant(countryDisplay(data.country))) countryOk = false;
          }
        }
        // v0.50 (Item 10 — MANUAL DOB): the DOB is never filled by
        // the engine. Empty fields -> needDob (the driver pauses with
        // guidance: type the form's DOB and click Next yourself).
        // Filled by hand -> report what he typed (dobTyped) so the
        // app record matches the page. res.filled stays false on a
        // DOB page in both cases — the engine NEVER clicks Next here.
        if (dobFilledOnPage()) {
          res.dobManualFilled = true;
          res.dobTyped = dobPageValue();
        } else {
          res.needDob = true;
        }
        if (!countryOk) {
          res.dobFailure = countryReason;
          res.dobLog = dobLogText();
          return res; // filled stays false — no Next on an empty country
        }
        res.dobLog = dobLogText();
        return res;
      }
      if (step === 'recovery') {
        // v0.25 (Item 6 update): a PROVIDED recovery email is ALWAYS
        // filled — the skip setting only decides what happens when NO
        // address was given at all. The old code checked skip FIRST
        // and never filled, even when data.recoveryEmail was set —
        // and skip defaults ON everywhere (Models.cs, BulkEntry), so
        // in the default config the stored address sat in the form
        // data while the engine skipped past the step or paused for
        // a manual skip. That is why his recovery email never filled
        // itself. Order now: address given -> fill it; no address ->
        // skip setting decides (skip control, else pause).
        var rec = (data.recoveryEmail || '').trim();
        if (rec) {
          // v0.09 behaviour: click "Add email", fill the STORED
          // recovery email, Next.
          var addBtn = findAddEmailButton();
          var recEl = findRecoveryEmailField();
          if (!recEl && addBtn) {
            addBtn.click();
            res.recoveryClicked = true;
            res.waiting = true; // wait a tick for the field to appear
            return res;
          }
          if (!recEl) return res; // nothing to fill yet — wait
          // v0.29 (Item 7): verify-before-Next, same as email — a
          // partial recovery address is retried, never trusted.
          var rw = writeVerifiedField(recEl, rec, 'recovery email');
          if (rw === 'waiting') { res.waiting = true; return res; }
          if (rw === 'rejected') { res.writeFailure = rejectedText('recovery email', recEl, rec); return res; }
          if (rw === 'failed') { res.writeFailure = writeFailureText('recovery email', recEl, rec); return res; }
          if (!recEl.value || recEl.value !== rec) return res;
          res.filled = true;
          res.fields = ['recovery email'];
          return res;
        }
        // No recovery email given at all — the skip setting decides.
        // v0.14 (Task 4): SKIP — before "Add email" is ever touched.
        // With skip ON the engine must NEVER click "Add email" and
        // NEVER fill a recovery address: it either clicks the page's
        // own skip control, or pauses for the user.
        if (data.skipRecovery) {
          // The user already typed an address on the page (e.g. while
          // paused for a missing skip control): respect it and move on
          // instead of skipping past their input.
          var typedEl = findRecoveryEmailField();
          if (typedEl && typedEl.value) {
            res.filled = true;
            res.fields = ['recovery email'];
            return res;
          }
          var skipCtl = findSkipRecoveryControl();
          if (skipCtl) {
            if (recoverySkipClicks >= 3) {
              // Clicked three times, still on this step: the control did not
              // advance the page — pause, do not click forever.
              res.needRecoverySkipManual = true;
              return res;
            }
            skipCtl.click();
            recoverySkipClicks++;
            res.recoverySkipped = true;
            res.waiting = true; // page advances itself; next tick sees the new step
            return res;
          }
          // No skip control on this page — Microsoft sometimes does not
          // offer one. Do NOT click "Add email", do NOT fill anything:
          // pause with guidance so the user types the address or finds
          // the page's own skip link themselves.
          res.needRecoverySkipManual = true;
          return res;
        }
        // Skip OFF and no address stored: reveal the field first
        // (the v0.09 behaviour — the field only appears after "Add
        // email"), then pause so the user types it on the page.
        // NEVER invent an address: pause (needRecoveryEmail) once the
        // field is there and still empty. Resume continues once the
        // field holds a value.
        var addBtn2 = findAddEmailButton();
        var recEl2 = findRecoveryEmailField();
        if (!recEl2 && addBtn2) {
          addBtn2.click();
          res.recoveryClicked = true;
          res.waiting = true; // wait a tick for the field to appear
          return res;
        }
        res.needRecoveryEmail = true;
        return res;
      }
    } catch (e) {}
    return res;
  }

  function allStepFieldsFilled(step, data) {
    // Re-check after fillStep: every field this step needs holds
    // the WANTED value, not just any value (v0.29, Item 7 — the
    // old gate asked only "is there ANY value", so a half-typed
    // email passed it and Next clicked on it; the DOB branch
    // already verified exact values since v0.17, the text fields
    // now do the same). A step with no expected value in the data
    // falls back to "any value" (the user's own hand-typed input
    // still counts).
    try {
      if (step === 'email') {
        var e = findEmail();
        if (!e || !e.value) return false;
        if (data && (data.username || data.email)) {
          var want = data.retryFill ? usernameValueForRetry(data) : emailValueForStep(data);
          // v0.40: normalised acceptance — a first-fill page that
          // stripped "@outlook.com" on blur still counts; a retry
          // want is bare, so a full address is still rejected (5d).
          if (want && !writeMatches('email', e.value, want)) return false;
        }
        return true;
      }
      if (step === 'password') {
        var p = findPassword();
        if (!p || !p.value) return false;
        if (data && data.password && p.value !== data.password) return false;
        return true;
      }
      if (step === 'name') {
        var f = findFirst(), l = findLast();
        if (f && !f.value) return false;
        if (l && !l.value) return false;
        if (f && data && data.firstName && f.value !== data.firstName) return false;
        if (l && data && data.lastName && l.value !== data.lastName) return false;
        return !!(f || l);
      }
      if (step === 'country') {
        // v0.39: SAME acceptance as fillStep (v0.37) — any real
        // country shown, native or custom. The old native-only check
        // (`findCountry()` + `!c.value`) vetoed Next whenever the
        // page carried a blank native element beside a visible custom
        // dropdown showing the correct country (the live v0.37
        // stall: DOB + year filled, country correct on screen, Next
        // never clicked — fillStep accepted the shown country but
        // this gate said no). Never Next on an empty/placeholder
        // country.
        return countryShowsAnyValue();
      }
      if (step === 'dob') {
        // v0.50 (Item 10 — MANUAL DOB): the gate is "any valid DOB
        // the user typed", never the wanted value from the data —
        // the engine does not know which DOB he chose on the page,
        // and the record is updated to the typed DOB instead. The
        // old exact-match-to-data.dob check (plus the pickedDob /
        // pickedKinds state) is DELETED with the auto-fill.
        return dobFilledOnPage();
      }
      if (step === 'recovery') {
        var r = findRecoveryEmailField();
        if (!r || !r.value) return false;
        if (data && data.recoveryEmail && r.value !== String(data.recoveryEmail).trim()) return false;
        return true;
      }
    } catch (e) {}
    return false;
  }

  // ---------- two-step verification setup (v0.16, Task 5) ----------
  // Drives Microsoft's two-step-verification wizard on
  // account.microsoft.com/security — page-detected at every step,
  // never a fixed order (Microsoft reorders/renames these screens).
  //
  // THE PATH: "An app" -> "Other" / "I want to use a different
  // authenticator app" — the generic-TOTP branch that shows a QR +
  // a manual secret key. The Microsoft Authenticator branch
  // (Windows Phone / Android / iPhone / "Get it now") is NEVER
  // clicked: no function below looks for those labels at all, and
  // when the "Other" option is missing the driver reports
  // needOtherMissing and stops instead of guessing.
  //
  // KEY, NOT CODE: the manual key is read ONCE from the page (it is
  // shown only during setup, never again) and handed to C#, which
  // saves it in Windows Credential Manager. The 6-digit code is
  // generated in C# (TotpService, pure C# RFC 6238) and entered here
  // by twoFactorEnterCode — this file never generates or stores a
  // code. Identity-verify steps (code to recovery email/phone) are
  // THE USER'S: the driver reports needIdentity and waits.
  var TWOFACTOR_OTHER_RE = /i want to use a different authenticator app|set up a different authenticator app|different authenticator app/i;
  var TWOFACTOR_OTHER_EXACT = /^other$/i;
  var TWOFACTOR_CANTSCAN_RE = /can.?t scan (the )?(qr )?code|can.?t scan the bar code|i can.?t scan|enter (the )?code manually|enter the (secret )?key manually|i do not see a key/i;
  // v0.41 (Item D): the live key is LOWERCASE (4 groups of 4) — the
  // old [A-Z2-7] pattern had no `i` flag and never matched it. The
  // separator between groups is REQUIRED (not optional): with an
  // optional separator, ordinary prose false-positives ("with your
  // authenticator app" contains "with your auth enti" — four 4-letter
  // runs). A contiguous 16+ run is the second alternative (a key
  // shown without separators). Returns are uppercased (TOTP secrets
  // are case-insensitive base32; TotpService takes either case).
  var TWOFACTOR_KEY_RE = /\b[A-Z0-9]{4}(?:[ \-][A-Z0-9]{4}){3,}\b|\b[A-Z0-9]{16,}\b/i;
  var TWOFACTOR_RECOVERY_RE = /[A-Z0-9]{4,6}(?:-[A-Z0-9]{4,6}){2,}/;
  // v0.41 (Item E): tolerant recovery-code pattern — groups separated
  // by a space OR a dash (the strict pattern above is tried first).
  var TWOFACTOR_RECOVERY_TOLERANT_RE = /[A-Z0-9]{4,6}(?:[ \-][A-Z0-9]{4,6}){2,}/;

  function twoFactorOptionText(el) {
    try {
      var t = ((el.textContent || '') + ' ' + (el.getAttribute && el.getAttribute('aria-label') || '')).trim();
      return t.replace(/\s+/g, ' ');
    } catch (e) { return ''; }
  }

  // v0.25 (Item 10, Update 4): the "Set it up" button after the
  // "different authenticator app" link. Exact label first (his voice
  // note: "Set it up"); fallback: the page's own Next button, ONLY
  // when the heading says this is the authenticator-app setup page
  // — never a blind Next elsewhere.
  var TWOFACTOR_SETUP_RE = /^set it up$/i;
  function findTwoFactorSetupButton() {
    try {
      var els = document.querySelectorAll('button, [role="button"], a, input[type="submit"]');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el)) continue;
        if (TWOFACTOR_SETUP_RE.test(twoFactorOptionText(el))) return el;
      }
      var h = pageHeading();
      if (/set up (your )?authenticator/i.test(h)) {
        for (var j = 0; j < els.length; j++) {
          var el2 = els[j];
          if (!isVisible(el2)) continue;
          if (/^next$/i.test(twoFactorOptionText(el2))) return el2;
        }
      }
    } catch (e) {}
    return null;
  }

  // v0.25 (Item 10, Update 6 step 4): the "Generate a new code"
  // button in the Recovery code section of the Additional security
  // manage page — the fallback when the wizard itself never showed
  // a recovery code. Only counts on that page (the caller gates on
  // the /proofs/manage/additional path) and only while the page
  // mentions a recovery code at all.
  var TWOFACTOR_GENERATE_RECOVERY_RE = /generate a new code/i;
  function findTwoFactorGenerateRecovery() {
    try {
      if (!/recovery code/i.test(document.body ? (document.body.innerText || '') : '')) return null;
      var els = document.querySelectorAll('button, [role="button"], a');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el)) continue;
        var t = twoFactorOptionText(el);
        if (!t || t.length > 120) continue;
        if (TWOFACTOR_GENERATE_RECOVERY_RE.test(t)) return el;
      }
    } catch (e) {}
    return null;
  }

  // v0.25 (Item 10, Update 6 step 3): the wizard's advance button
  // after the recovery code (Next) and on the final screen (Finish /
  // Done). Exact labels only — never a guessed button.
  // v0.52 (Item 3): per-document finder — findWizardAdvanceButton()
  // runs it on the top document and every same-origin frame. Widened:
  // input[type="button"] joins the selector (the live recovery page's
  // Next is one — the v0.51 selector only knew submit), and a second
  // CONTAINS pass catches a Next whose label carries an extra word
  // or arrow ("Next →", "Next step") — the exact match failed it and
  // the wizard sat on the recovery page forever (live 2026-12-03).
  function findWizardAdvanceButtonIn(doc) {
    try {
      var els = doc.querySelectorAll('button, [role="button"], a, input[type="submit"], input[type="button"]');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el) || el.disabled) continue;
        var t = (el.tagName === 'INPUT' ? (el.value || '') : (el.textContent || '')).trim().replace(/\s+/g, ' ');
        if (/^(next|continue|finish|done)$/i.test(t)) return el;
      }
      for (var j = 0; j < els.length; j++) {
        var el2 = els[j];
        if (!isVisible(el2) || el2.disabled) continue;
        var t2 = (el2.tagName === 'INPUT' ? (el2.value || '') : (el2.textContent || '')).trim().replace(/\s+/g, ' ');
        if (/\b(next|continue|finish|done)\b/i.test(t2)) return el2;
      }
    } catch (e) {}
    return null;
  }

  function findWizardAdvanceButton() {
    var b = forEachDoc(function (d) { return findWizardAdvanceButtonIn(d); });
    return b || null;
  }

  // The "Other" / "different authenticator app" choice on the
  // "how can Microsoft verify your identity" step. A bare "Other"
  // only counts on that step (heading names the verify method) —
  // anywhere else it could be any list's "Other".
  function findTwoFactorOtherOption() {
    try {
      var h = pageHeading();
      var onChoiceStep = /how (can|should|do you want)|verify your identity|choose (a|how)|ways to (verify|sign in)/i.test(h)
        || /how can microsoft verify your identity/i.test(document.body ? (document.body.innerText || '') : '');
      var els = document.querySelectorAll('button, [role="button"], [role="radio"], [role="option"], label, a');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el)) continue;
        var t = twoFactorOptionText(el);
        if (!t || t.length > 120) continue;
        if (TWOFACTOR_OTHER_RE.test(t)) return el;
        if (onChoiceStep && TWOFACTOR_OTHER_EXACT.test(t)) return el;
      }
    } catch (e) {}
    return null;
  }

  // The link under the QR that reveals the manual secret key.
  // All wording variants Microsoft has used (see two-factor-plan.md
  // §J) — the option is clicked, the KEY text is read after.
  // v0.52 (Item 2): per-document finder — findTwoFactorCantScan()
  // runs it on the top document and every same-origin frame.
  function findTwoFactorCantScanIn(doc) {
    try {
      var els = doc.querySelectorAll('a, button, [role="button"], [role="link"]');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el)) continue;
        var t = twoFactorOptionText(el);
        if (!t || t.length > 120) continue;
        if (TWOFACTOR_CANTSCAN_RE.test(t)) return el;
      }
    } catch (e) {}
    return null;
  }

  function findTwoFactorCantScan() {
    var c = forEachDoc(function (d) { return findTwoFactorCantScanIn(d); });
    return c || null;
  }

  // The 6-digit authenticator-code input on the verify step.
  // v0.52 (Item 2): per-document finder — findTwoFactorCodeInput()
  // runs it on the top document and every same-origin frame, so a
  // code input inside a frame is found and the TOTP lands in it.
  function findTwoFactorCodeInputIn(doc) {
    try {
      var sels = [
        'input[name*="verification" i]', 'input[name*="otp" i]',
        'input[name*="code" i]', 'input[inputmode="numeric"]',
        'input[autocomplete="one-time-code"]', 'input[maxlength="6"]',
        'input[aria-label*="code generated" i]',
        'input[aria-label*="authenticator code" i]',
        'input[aria-label*="verification code" i]'
      ];
      for (var s = 0; s < sels.length; s++) {
        var selsEls = doc.querySelectorAll(sels[s]);
        for (var sj = 0; sj < selsEls.length; sj++) {
          if (isVisible(selsEls[sj])) return selsEls[sj];
        }
      }
      // v0.42 (2FA combined page): the input can be a bare <input>
      // with NO identifying attributes — only its LABEL names it
      // ('Code generated by app'). The label is the stable marker;
      // the real page's input attributes are unknown.
      // (a) <label for="...">Code generated by app</label>
      var labels = doc.querySelectorAll('label');
      for (var i = 0; i < labels.length; i++) {
        var lb = labels[i];
        if (!isVisible(lb)) continue;
        if (!/code generated by/i.test(twoFactorOptionText(lb))) continue;
        var f = lb.getAttribute ? lb.getAttribute('for') : '';
        if (f) {
          var byId = doc.querySelector('#' + f);
          if (byId && byId.tagName === 'INPUT' && isVisible(byId)) return byId;
        }
        // (b) the input wrapped inside the label itself
        try {
          var wrapped = lb.querySelectorAll ? lb.querySelectorAll('input') : [];
          for (var w = 0; w < wrapped.length; w++) {
            if (isVisible(wrapped[w])) return wrapped[w];
          }
        } catch (e2) {}
      }
      // (c) a text input inside a container that says
      // 'Code generated by app' (label text, input nested below it).
      // v0.44 (Item 9a): the OLD ancestor guard also required the
      // container NOT to say 'secret key' — on the live combined
      // page the whole form is one container, so EVERY ancestor
      // within 4 levels mentions the secret key and the code input
      // was never found (codeInputMissing, driver paused, the user
      // typed the code himself). The guard is now input-level: an
      // input whose OWN label/name/id mentions the secret key is
      // skipped (the key is displayed as text, never in an editable
      // input); a readonly key input is skipped outright, as before.
      var ins = doc.querySelectorAll('input');
      for (var j = 0; j < ins.length; j++) {
        var inp = ins[j];
        if (!isVisible(inp)) continue;
        var ro = false;
        try { ro = !!inp.readOnly; } catch (e3) {}
        if (!ro) {
          try { var ra = inp.getAttribute ? inp.getAttribute('readonly') : null; ro = (ra !== null && ra !== undefined && ra !== ''); } catch (e4) {}
        }
        if (ro) continue;
        var ty = (inp.type || '').toLowerCase();
        if (ty && ty !== 'text' && ty !== 'tel' && ty !== 'number' && ty !== 'password') continue;
        var ownLabel = '';
        try { ownLabel = ((inp.getAttribute ? (inp.getAttribute('aria-label') || '') : '') + ' ' + (inp.name || '') + ' ' + (inp.id || '')); } catch (e6) {}
        if (/secret key/i.test(ownLabel)) continue;
        var node = inp.parentElement, depth = 0;
        while (node && depth < 4) {
          var nt = '';
          try { nt = (node.textContent || ''); } catch (e5) {}
          if (/code generated by/i.test(nt)) return inp;
          node = node.parentElement; depth++;
        }
      }
    } catch (e) { return null; }
    return null;
  }

  function findTwoFactorCodeInput() {
    var f = forEachDoc(function (d) { return findTwoFactorCodeInputIn(d); });
    return f || null;
  }

  // v0.41 (Item D): is this regex hit the secret key, or ordinary
  // prose? Four 4-letter words ("code with your auth" in "Scan the QR
  // code with your authenticator app") match the group pattern, so a
  // bare pattern match is NOT enough. Accept a hit only when (a) the
  // words "secret"/"key" appear within 60 chars before it (its label),
  // (b) the text IS (almost) just the key, or (c) the hit carries a
  // digit (prose words almost never do; real keys usually do).
  // v0.42 (2FA combined page): rule (c) applies ONLY to GROUPED
  // matches (with a space/dash separator). A CONTIGUOUS 16+ run must
  // satisfy (a) or (b) — a digit alone is NOT enough there, or the
  // account name on the same page (a long username with digits,
  // e.g. the local part of Microsoft:<user>@outlook.com) reads as
  // the key, the real key is never saved, and the TOTP is garbage.
  function keyMatchValid(text, m) {
    try {
      var t = String(text);
      var before = t.slice(Math.max(0, m.index - 60), m.index);
      if (/secret|key/i.test(before)) return true;
      var rest = (t.slice(0, m.index) + t.slice(m.index + m[0].length));
      if (!rest.replace(/[\s\-:]/g, '')) return true;
      if (/[ \-]/.test(m[0]) && /\d/.test(m[0])) return true;
      return false;
    } catch (e) { return false; }
  }

  // v0.42 (2FA combined page): the FIRST regex hit in a text is not
  // necessarily the key — it can be prose ('code with your auth
  // apps') or the account username, with the real key later in the
  // same text. Iterate EVERY match and return the first VALID one.
  // labeledOnly: only matches preceded by 'secret'/'key' count (pass
  // 1 of the element scan — a labelled key beats any earlier
  // unlabeled token, whatever the DOM order).
  function firstValidKeyIn(text, labeledOnly) {
    try {
      var t = String(text);
      var re = new RegExp(TWOFACTOR_KEY_RE.source, 'gi');
      var m;
      while ((m = re.exec(t)) !== null) {
        // v0.50 (Item 11): never read the USERNAME as the key. On the
        // combined page the account name ('Account name:
        // Microsoft:<user>@outlook.com') sits right under the "Enter
        // the following key" instruction, so the 60-char label window
        // validates the username as if it were the secret. A real
        // secret key is never the local part of an email address
        // (followed by '@') and never follows 'Microsoft:'.
        var afterMatch = t.slice(m.index + m[0].length, m.index + m[0].length + 1);
        if (afterMatch === '@') continue;
        var beforeShort = t.slice(Math.max(0, m.index - 10), m.index);
        if (/microsoft:$/i.test(beforeShort)) continue;
        if (labeledOnly) {
          var before = t.slice(Math.max(0, m.index - 60), m.index);
          if (!/secret|key/i.test(before)) continue;
        }
        if (keyMatchValid(t, m)) return m[0].replace(/[\- ]/g, '').toUpperCase();
        if (m[0].length === 0) re.lastIndex++;
      }
    } catch (e) {}
    return '';
  }

  // Reads the manual secret key from the page (after the "Can't scan"
  // option was clicked). Elements up to 400 chars are scanned (v0.50
  // Item 11 — was 80, which skipped Microsoft's long key containers);
  // the page must also mention the key ("secret"/"manual"/"key") so a
  // random Base32-looking token on an unrelated page is never taken
  // for the secret, and the account USERNAME is never taken for the
  // key (firstValidKeyIn skips email local parts / 'Microsoft:'-led
  // tokens). Returns '' when the key is not visible (yet).
  // v0.50 (Item 11): WHY a key was not read, for the loud diagnostic
  // (keyDiagText) — the old code returned '' silently and the wizard
  // stalled on 'verify-code' with generic help.
  // v0.52 (Items 1-2): the live pages the reader could not SEE.
  // Microsoft renders wizard / notice content inside an <iframe>
  // on some flows — a top-frame-only scan then sees nothing, and
  // the v0.51 logs proved it: key visible on screen, reader empty,
  // no diagnostic. collectDocs returns the top document plus every
  // SAME-ORIGIN iframe document (cross-origin frames throw on
  // access and are skipped — the diag names them instead).
  // forEachDoc runs a reader on each document and returns the first
  // truthy result. Readers below take a doc and are wrapped by it.
  function collectDocs() {
    var docs = [];
    try { docs.push(document); } catch (e) { return docs; }
    try {
      var frs = document.querySelectorAll('iframe');
      for (var i = 0; i < frs.length && docs.length < 6; i++) {
        try {
          var fd = frs[i].contentDocument;
          if (fd && docs.indexOf(fd) === -1) docs.push(fd);
        } catch (e2) {}
      }
    } catch (e3) {}
    return docs;
  }
  function forEachDoc(fn) {
    var docs = collectDocs();
    for (var i = 0; i < docs.length; i++) {
      try { var r = fn(docs[i]); if (r) return r; } catch (e) {}
    }
    return '';
  }
  function docBodyText(doc) {
    try { return (doc.body ? (doc.body.innerText || doc.body.textContent || '') : ''); } catch (e) { return ''; }
  }
  function anyDocBodyMatches(re) {
    var docs = collectDocs();
    for (var i = 0; i < docs.length; i++) { try { if (re.test(docBodyText(docs[i]))) return true; } catch (e) {} }
    return false;
  }
  function anyDocHeadingMatches(re) {
    var docs = collectDocs();
    for (var i = 0; i < docs.length; i++) {
      try {
        var hs = docs[i].querySelectorAll('h1, h2, [role="heading"]');
        for (var j = 0; j < hs.length; j++) { if (re.test((hs[j].innerText || '') + ' ' + (hs[j].textContent || ''))) return true; }
      } catch (e) {}
    }
    return false;
  }
  // v0.52 (Item 4): what frames the page carries — the one-line
  // answer to "is the content framed?" on the next live report.
  // Counts all iframes; names a Microsoft-host one (src, truncated).
  function msFrameInfo() {
    try {
      var frs = document.querySelectorAll('iframe');
      if (!frs || frs.length === 0) return 'frames=0';
      var ms = '';
      for (var k = 0; k < frs.length; k++) {
        var fs = (frs[k].getAttribute && (frs[k].getAttribute('src') || '')) || '';
        if (/live\.com|microsoft\.com|microsoftonline\.com/i.test(fs)) { ms = ' ms-iframe:' + fs.substring(0, 80); break; }
      }
      return 'frames=' + frs.length + ms;
    } catch (e) { return 'frames=?'; }
  }

  // v0.53 (Item 1): live-page capture — the page's ACTUAL words, so
  // the next fix is exact instead of guessed. Heading + first ~300
  // chars of visible body text, REDACTED before anything leaves the
  // page: a label-validated Base32 key becomes "[key]", a
  // dash-grouped code carrying a digit becomes "[code]". Prose that
  // merely looks key-shaped ("code with your auth") is NOT redacted
  // — keyMatchValid is the same guard the reader uses, so the
  // evidence survives. Emails are left alone: the Logs already
  // carry the account email by design.
  // v0.54 (Item 5): diag-once — the same stuck page must log ONE
  // diag line, however many ticks / drivers / handlers see it (live
  // 2026-12-06: 13:54:31 + 13:54:33 identical lines, same hash —
  // the v0.53 _twoFactorLastDiag did not survive a reset /
  // double-emit). The engine is the single source: a diag identical
  // to the last one SENT is replaced by '' + diagRepeat=true, so
  // the C# drivers (which log only non-empty diags) stay silent on
  // repeats. The 90 s still-waiting cadence re-logs from the C#
  // side's stored copy, so it survives this suppression.
  // twoFactorSessionStart() clears it — a restarted wizard logs its
  // pages again even if the words are the same.
  var _lastDiagSent = '';
  function setDiagOnce(out, text) {
    try {
      var t = String(text || '');
      if (!t) { out.diag = ''; out.diagRepeat = false; return; }
      if (t === _lastDiagSent) { out.diag = ''; out.diagRepeat = true; return; }
      _lastDiagSent = t;
      out.diag = t;
      out.diagRepeat = false;
    } catch (e) { out.diag = String(text || ''); out.diagRepeat = false; }
  }
  function redactSecretsInText(text) {
    try {
      var t = String(text || '');
      // Recovery codes first (dash-grouped, must carry a digit).
      var recRe = new RegExp(TWOFACTOR_RECOVERY_RE.source, 'g');
      t = t.replace(recRe, function (m) { return /\d/.test(m) ? '[code]' : m; });
      // Base32 keys: only label-validated matches count.
      var keyRe = new RegExp(TWOFACTOR_KEY_RE.source, 'gi');
      var out = '';
      var last = 0;
      var m;
      while ((m = keyRe.exec(t)) !== null) {
        var afterMatch = t.slice(m.index + m[0].length, m.index + m[0].length + 1);
        if (afterMatch === '@') continue;
        var beforeShort = t.slice(Math.max(0, m.index - 10), m.index);
        if (/microsoft:$/i.test(beforeShort)) continue;
        if (keyMatchValid(t, m)) {
          out += t.slice(last, m.index) + '[key]';
          last = m.index + m[0].length;
        }
        if (m[0].length === 0) keyRe.lastIndex++;
      }
      out += t.slice(last);
      return out;
    } catch (e) { return ''; }
  }
  // Short content hash (FNV-1a, 8 hex chars) — a change marker, not
  // a secret. A content change makes the diag value distinct, so
  // the drivers log it even when the URL + step + keyDiag are the same.
  function shortHash(s) {
    try {
      var h = 0x811c9dc5;
      var t = String(s || '');
      for (var i = 0; i < t.length; i++) { h ^= t.charCodeAt(i); h = (h * 0x01000193) >>> 0; }
      return ('0000000' + h.toString(16)).slice(-8);
    } catch (e) { return '--------'; }
  }
  function capturePageTextIn(doc) {
    try {
      var heads = [];
      var hs = doc.querySelectorAll('h1, h2, [role="heading"]');
      for (var i = 0; i < hs.length && heads.length < 3; i++) {
        var ht = (hs[i].innerText || '').trim().replace(/\s+/g, ' ');
        if (ht) heads.push(ht);
      }
      var collapsed = String(docBodyText(doc) || '').replace(/\s+/g, ' ').trim();
      // v0.54 (Item 5): a half-loaded page's body IS its script bundle
      // (live 2026-12-06: hash 4a04e00, JS noise in the Logs) — the
      // page's words are not there yet, so say "[loading]" instead of
      // logging minified script. A 300-char run with no space at all
      // is the same signature (minified code, never prose).
      if (/^\(function|^function\(|!function\(/.test(collapsed) || /function\(e,r\)\{/.test(collapsed)
        || (collapsed.length > 100 && collapsed.indexOf(' ') === -1)) {
        return { heading: heads.join(' | '), snippet: '[loading]', hash: shortHash('[loading]') };
      }
      var redacted = redactSecretsInText(collapsed);
      return { heading: heads.join(' | '), snippet: redacted.substring(0, 300), hash: shortHash(redacted) };
    } catch (e) { return { heading: '', snippet: '', hash: '' }; }
  }
  // Longest snippet across docs wins (top doc preferred on ties);
  // the notice / key content can sit in a frame.
  function capturePageText() {
    var best = { heading: '', snippet: '', hash: '' };
    var docs = collectDocs();
    for (var i = 0; i < docs.length; i++) {
      var c = capturePageTextIn(docs[i]);
      if (c.snippet.length > best.snippet.length) best = c;
    }
    return best;
  }
  // The diag's URL carries no query string: EnableTfa URLs embed a
  // uaid (a session token) and the hard rule is never to log one.
  // The path alone names the page; the capture names its words.
  function diagUrl() {
    try {
      var u = window.location;
      return (u.protocol || 'https:') + '//' + (u.host || u.hostname || '') + (u.pathname || '');
    } catch (e) { return ''; }
  }
  function captureDiagSuffix() {
    try {
      var cap = capturePageText();
      return 'hash=' + cap.hash + ' text="' + (cap.heading ? cap.heading + ' | ' : '') + cap.snippet + '"';
    } catch (e) { return 'hash=-------- text=""'; }
  }

  // v0.53 (Item 2): the 2FA settling window. The wizard-host page is
  // still loading for the first minute after setup starts — a pause
  // fired at 18 s (live 2026-12-04) can be a mid-redirect page, not
  // a real challenge. The clock starts when the driver notifies the
  // session start (C# first 2FA tick / content.js first 2FA tick /
  // tests call it directly). Unset (0) means no settling — the
  // v0.52 behaviour — so a path that never notifies changes nothing.
  var _twoFactorSessionStartAt = 0;
  function twoFactorSessionStart(ts) {
    try {
      // v0.54 (Item 5): a restarted wizard logs its pages again —
      // the diag-once memory belongs to the previous run.
      _lastDiagSent = '';
      // ts === 0 clears the clock (tests; production never calls it
      // with 0 — the engine module resets on navigation anyway).
      if (ts === 0) { _twoFactorSessionStartAt = 0; return; }
      _twoFactorSessionStartAt = (typeof ts === 'number' && ts > 0) ? ts : Date.now();
    } catch (e) {}
  }
  function twoFactorSettling() {
    try {
      if (!_twoFactorSessionStartAt) return false;
      return (Date.now() - _twoFactorSessionStartAt) < 60000;
    } catch (e) { return false; }
  }

  // v0.52 (Item 2): "Secret key:"-anchored read. The live key page
  // shows the key as "Secret key: XXXX XXXX XXXX XXXX" — find the
  // element carrying the label and take the Base32 token that
  // follows it in the same element, or in a following sibling
  // element (label and key can sit in adjacent divs). Runs before
  // the generic element scan — the label is the strongest signal
  // on the page, and it beats any earlier prose match.
  function twoFactorReadKeyLabeled(doc) {
    try {
      var els = doc.querySelectorAll('div, span, p, td, li, strong, b, label');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el)) continue;
        var t = (el.textContent || '');
        var li = t.search(/secret key:/i);
        if (li < 0) continue;
        var after = t.slice(li + 11);
        var k = firstValidKeyIn(after, false);
        if (k) return k;
        // Key in a following sibling (same parent): join the next
        // few visible siblings' text and read from the join (up to
        // 5 — a 4-group key split across 4 sibling elements plus a
        // trailing note must all fit).
        try {
          var sib = el.nextElementSibling, joined = '', n = 0;
          while (sib && n < 5) {
            if (isVisible(sib)) joined += ' ' + (sib.textContent || '');
            sib = sib.nextElementSibling; n++;
          }
          var k2 = firstValidKeyIn(joined, false);
          if (k2) return k2;
        } catch (e2) {}
      }
    } catch (e) {}
    return '';
  }

  var lastKeyDiag = '';
  function keyDiagText() { try { return lastKeyDiag || ''; } catch (e) { return ''; } }

  // Reads the manual secret key from the page (after the "Can't scan"
  // option was clicked). Elements up to 400 chars are scanned (v0.50
  // Item 11 — was 80, which skipped Microsoft's long key containers);
  // the page must also mention the key ("secret"/"manual"/"key") so a
  // random Base32-looking token on an unrelated page is never taken
  // for the secret, and the account USERNAME is never taken for the
  // key (firstValidKeyIn skips email local parts / 'Microsoft:'-led
  // tokens). Returns '' when the key is not visible (yet).
  // v0.52 (Item 2): per-document reader — twoFactorReadKey() runs it
  // on the top document and every same-origin frame (forEachDoc).
  // The "Secret key:"-anchored read runs FIRST: it is the strongest
  // signal on the live key page and beats any earlier prose match.
  function twoFactorReadKeyIn(doc) {
    try {
      var lk = twoFactorReadKeyLabeled(doc);
      if (lk) return lk;
      var bodyText = docBodyText(doc);
      // v0.40 (Item 5, link 1): the old gate demanded "secret" /
      // "manual setup" / "enter the code" — the live page says
      // "Enter the following key into your authenticator app",
      // which matches NONE of those, so the key was never read at
      // all and no code was ever generated.
      if (!/secret|manual setup|enter (the )?code|enter (the )?key|setup key|manual key|authenticator app/i.test(bodyText)) { if (!lastKeyDiag) lastKeyDiag = 'no-key-phrasing'; return ''; }
      // v0.42 (2FA combined page): TWO PASSES over the elements.
      // Pass 1 takes only a match labelled 'secret'/'key' in its own
      // element — the real key beats the account username (which sits
      // in an EARLIER element on the combined page) whatever the DOM
      // order. Pass 2 takes any other valid match. Each element is
      // scanned for EVERY match, not just the first.
      // v0.50 (Item 11): the cap is 400, not 80 — the key's groups
      // can sit in a container that also holds the label and the
      // instructions ("Enter the following key into your
      // authenticator app" + the key is ~60 chars by itself).
      // keyMatchValid still guards every match (label / only-key /
      // space+digit).
      var els = doc.querySelectorAll('div, span, p, td, code, strong, b, li, label');
      for (var pass = 0; pass < 2; pass++) {
        for (var i = 0; i < els.length; i++) {
          var el = els[i];
          if (!isVisible(el)) continue;
          var t = (el.textContent || '').trim();
          if (!t || t.length > 400) continue;
          var k = firstValidKeyIn(t, pass === 0);
          if (k) return k;
        }
      }
      // v0.40: the key can sit in a readonly INPUT (a value, not
      // text) — the element scan above never sees it.
      var ins = doc.querySelectorAll('input, textarea');
      for (var j = 0; j < ins.length; j++) {
        var inv = ins[j];
        if (!isVisible(inv)) continue;
        var v = (inv.value || '').trim();
        var k2 = firstValidKeyIn(v, false);
        if (k2) return k2;
      }
      // v0.50 (Item 11): the key can be split across per-group spans
      // inside a LONG container (the 400-char scan above skips it) —
      // join adjacent single-group children of the same parent and
      // validate the joined key.
      var gk = twoFactorReadKeyGroupsIn(doc);
      if (gk) return gk;
      // v0.40: the key can be split across per-group spans (no
      // single element holds the full key) — fall back to the body
      // text itself. Narrow gate for this fallback only (the QR
      // page also says "authenticator app" but never "secret key" /
      // "enter the key", so it can never false-positive there).
      // v0.42: iterate EVERY match in the body — the first one can
      // be prose and the real key later in the same text.
      // v0.50 (Item 11): the gate MUST match Microsoft's actual
      // wording "Enter the following key into your authenticator
      // app" — the old gate demanded "enter the key" with nothing
      // between "enter" and "key", so "following" broke it and the
      // fallback never ran (his 12:31 live report).
      if (/secret key|enter the following key|enter (the )?key|manual key|setup key/i.test(bodyText)) {
        var bk = firstValidKeyIn(bodyText, false);
        if (bk) return bk;
        lastKeyDiag = 'body-fallback-no-match ' + msFrameInfo();
      } else {
        lastKeyDiag = 'fallback-gate-no-match ' + msFrameInfo();
      }
    } catch (e) { lastKeyDiag = 'read-error'; }
    return '';
  }

  // v0.52 (Item 2): the key read runs on the top document AND every
  // same-origin frame — the v0.51 live key page was readable on
  // screen and empty to a top-frame-only scan. The diagnostic is
  // reset per read so a stale reason never survives into the next
  // tick; the most specific reason across documents wins (a frame's
  // fallback diag beats the top document's gate diag).
  function twoFactorReadKey() {
    lastKeyDiag = '';
    var k = forEachDoc(function (d) { return twoFactorReadKeyIn(d); });
    return k || '';
  }

  // v0.50 (Item 11): per-group span assembly — join adjacent visible
  // children of one parent that each hold exactly one 4-char Base32
  // group, and validate the joined key. A separator child ('-' or
  // blank) does not break the run. The joined key counts when its
  // parent mentions secret/key or the key holds a digit (the same two
  // guards as keyMatchValid's label / space+digit rules).
  function twoFactorReadKeyGroupsIn(doc) {
    try {
      var parents = doc.querySelectorAll('div, span, p, td, li');
      for (var i = 0; i < parents.length; i++) {
        var p = parents[i];
        if (!isVisible(p)) continue;
        var kids = p.children || [];
        var groups = [];
        for (var j = 0; j < kids.length; j++) {
          var c = kids[j];
          if (!isVisible(c)) continue;
          var ct = (c.textContent || '').trim();
          if (/^[A-Z0-9]{4}$/i.test(ct)) groups.push(ct.toUpperCase());
          else if (ct === '' || ct === '-') continue;
          else if (groups.length > 0) break;
        }
        if (groups.length >= 4) {
          var joined = groups.join(' ');
          var k = firstValidKeyIn(joined, false);
          if (k) {
            var pt = (p.textContent || '');
            if (/secret|key/i.test(pt) || /\d/.test(joined)) return k;
          }
        }
      }
    } catch (e) {}
    return '';
  }

  // Reads the wizard's recovery code from the final screen (a
  // dash-grouped code, e.g. XXXXX-XXXXX-XXXXX). '' when not shown.
  // v0.52 (Item 3): per-document reader — twoFactorReadRecoveryCode()
  // runs it on the top document and every same-origin frame.
  function twoFactorReadRecoveryCodeIn(doc) {
    try {
      var bodyText = docBodyText(doc);
      // v0.37 (Item 4): the wizard's "Two-step verification is turned
      // on" page shows the code as "Your new code is XXXXX-XXXXX-XXXXX"
      // and never says the words "recovery code" — accept that page
      // shape too, or the code is never saved and Next clicks past it.
      if (!/recovery code/i.test(bodyText) && !(/your new code is/i.test(bodyText) || /print code/i.test(bodyText))) return '';
      var els = doc.querySelectorAll('div, span, p, td, code, strong, b');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (!isVisible(el)) continue;
        var t = (el.textContent || '').trim();
        if (!t || t.length > 120) continue;
        var m = t.match(TWOFACTOR_RECOVERY_RE);
        if (m) return m[0];
        // v0.41 (Item E): the code can be space-separated ("ABCD3
        // FGH1J ...") or wrap across lines ("ABCDE-\nFGHIJ ...") in
        // the element's text — retry with spaces allowed as
        // separators, and on whitespace-stripped text. A digit is
        // required on both tolerant paths: without it, ordinary
        // prose ("code with your auth") false-positives. The return
        // is dash-normalised (the form Microsoft displays).
        var mt = t.match(TWOFACTOR_RECOVERY_TOLERANT_RE);
        if (mt && /\d/.test(mt[0])) return mt[0].replace(/ /g, '-');
        var ts = t.replace(/\s+/g, '');
        var m2 = ts.match(TWOFACTOR_RECOVERY_RE);
        if (m2 && /\d/.test(m2[0])) return m2[0];
      }
      // v0.41 (Item E): the code can be split across elements (one
      // group per element) or wrapped in the body's innerText — fall
      // back to the body text itself, both tolerant forms, digit
      // required.
      var mtb = bodyText.match(TWOFACTOR_RECOVERY_TOLERANT_RE);
      if (mtb && /\d/.test(mtb[0])) return mtb[0].replace(/ /g, '-');
      var bs = bodyText.replace(/\s+/g, '');
      var bm = bs.match(TWOFACTOR_RECOVERY_RE);
      if (bm && /\d/.test(bm[0])) return bm[0];
    } catch (e) {}
    return '';
  }

  function twoFactorReadRecoveryCode() {
    return forEachDoc(function (d) { return twoFactorReadRecoveryCodeIn(d); });
  }

  // Enters the C#-generated 6-digit code and clicks Next / Verify.
  // The code arrives as an argument — this file never makes one.
  function twoFactorEnterCode(code) {
    try {
      if (!code || !/^\d{6}$/.test(String(code))) return false;
      var input = findTwoFactorCodeInput();
      if (!input) return false;
      // v0.40 (Item 5, link 4): the old code only filled when the
      // input was EMPTY — a stale code from an earlier attempt was
      // never replaced with the FRESH code, so Next was clicked on
      // an expired code again and again. Always clear first, then
      // refill with the fresh code and verify it stuck (blur test +
      // typed fallback, same as writeVerifiedField) — never click
      // Next on a code that did not land. Clearing first also keeps
      // a previous wrong-code error from tripping the loop guard
      // (a rejected check only fires on a non-empty field).
      try { setNativeValue(input, ''); } catch (e) {}
      try { if (input.value) input.value = ''; } catch (e2) {}
      var ok = writeVerifiedField(input, String(code), 'two-factor code');
      if (ok !== 'done') return false;
      var btn = firstVisible(['button[type="submit"]', '#idSIButton9', 'input[type="submit"]']);
      if (btn && !btn.disabled) { btn.click(); return true; }
      var buttons = document.querySelectorAll('button');
      for (var i = 0; i < buttons.length; i++) {
        var b = buttons[i];
        if (isVisible(b) && !b.disabled && /^(next|verify|continue)$/i.test((b.textContent || '').trim())) { b.click(); return true; }
      }
      return true; // filled; no Next button visible (yet) — next tick retries the click
    } catch (e) { return false; }
  }

  // Is this the "how can Microsoft verify your identity" screen
  // (pick an app / pick a method)? Used by detectTwoFactorStep so a
  // choice screen without the "Other" option still reports
  // 'choose-app' ( -> needOther) instead of 'identity'. The identity-
  // verify screen ALSO says "verify your identity" — it is told apart
  // by its code input / "code sent" text, which a choice screen
  // never has.
  function isTwoFactorChoiceStep() {
    try {
      var h = pageHeading();
      var bodyText = (document.body ? (document.body.innerText || '') : '');
      var choiceHeading = /how (can|should|do you want)|choose (a|how)|ways to (verify|sign in)/i.test(h)
        || /how can microsoft verify your identity/i.test(bodyText);
      if (!choiceHeading) return false;
      if (findTwoFactorCodeInput()) return false;
      if (/code (was )?sent|we sent a code|enter the code/i.test(h + ' ' + bodyText)) return false;
      return true;
    } catch (e) { return false; }
  }

  // v0.54 (Item 1): 2FA re-auth — the wizard lands on login.live.com
  // / login.srf (Microsoft wants a fresh sign-in before EnableTfa)
  // and the old engine only ever paused there (live 2026-12-06:
  // "twofactor-help" forever, key/code never reached). The
  // account's OWN password — created minutes ago by the tool —
  // signs it back in: valid credentials, not a bypass. A challenge
  // page (press-hold / captcha) is NEVER filled — it reports
  // challenge and the driver pauses with guidance, as before.
  // Returns {action} on a click ('signedInEmail' /
  // 'signedInPassword'), {waiting} when the page is still loading
  // or the click is throttled, {challenge} / {noField} / {failed}
  // when the driver must pause. The driver (C# / content.js) calls
  // this when twoFactorStep reports needSignIn; twoFactorStep
  // itself stays a pure detector.
  function twoFactorSignIn(email, password) {
    var out = { action: '', challenge: false, noField: false, failed: false, waiting: false };
    try {
      if (challengePresent()) { out.challenge = true; return out; }
      var pwEl = findPassword();
      if (pwEl) {
        if (!password) { out.noField = true; return out; }
        if (pwEl.value && pwEl.value === password) {
          if (clickNext()) out.action = 'signedInPassword'; else out.waiting = true;
          return out;
        }
        var pw = writeVerifiedField(pwEl, password, 'password');
        if (pw === 'waiting') { out.waiting = true; return out; }
        if (pw === 'failed' || pw === 'rejected') { out.failed = true; return out; }
        if (!pwEl.value || pwEl.value !== password) { out.failed = true; return out; }
        if (clickNext()) out.action = 'signedInPassword'; else out.waiting = true;
        return out;
      }
      var emEl = findEmail();
      if (emEl) {
        if (!email) { out.noField = true; return out; }
        if (emEl.value && emEl.value === email) {
          if (clickNext()) out.action = 'signedInEmail'; else out.waiting = true;
          return out;
        }
        var ew = writeVerifiedField(emEl, email, 'email');
        if (ew === 'waiting') { out.waiting = true; return out; }
        if (ew === 'failed' || ew === 'rejected') { out.failed = true; return out; }
        if (!emEl.value) { out.failed = true; return out; }
        if (clickNext()) out.action = 'signedInEmail'; else out.waiting = true;
        return out;
      }
      // No field yet — a half-loaded login.srf shows script text, no
      // fields (live 2026-12-06: frames=0, JS-bundle body). While the
      // 60 s settling window runs, wait; after it, the driver pauses.
      if (twoFactorSettling()) { out.waiting = true; return out; }
      out.noField = true;
      return out;
    } catch (e) { out.failed = true; return out; }
  }

  // Which 2FA wizard screen is showing — detected from the PAGE.
  // Steps: signin | identity | intro | choose-app | setup-app | qr |
  // key | verify-code | recovery | recovery-generate | finishing |
  // done | unknown. 'done' is conservative: only a page that actually
  // says two-step verification is ON counts (and shows no Finish/Done
  // button — a button means the wizard still needs one click).
  function detectTwoFactorStep() {
    try {
      var host = window.location.hostname || '';
      var path = window.location.pathname || '';
      var h = pageHeading();
      var bodyText = (document.body ? (document.body.innerText || '') : '');
      // v0.41 (Item C): the wizard INTRO page ("Set up two-step
      // verification" + the 4 steps + Next/Cancel) — it MUST be
      // checked FIRST. Its step-3 text ("Print or write down your
      // recovery code.") matched the recovery check below (body has
      // "recovery code" + "Print"/"write down"), so the intro was
      // mis-detected as 'recovery' — a page with no code to read —
      // and the wizard stalled forever with Next never clicked.
      if (/^set up two-step verification/i.test(h) && findWizardAdvanceButton()) return 'intro';
      // page says two-step verification is ON, so the 'done' check
      // below would swallow it — check the recovery-code fallback
      // FIRST. Only on that page, only while the Generate button is
      // still there AND no code is readable yet — after the click
      // the code shows and the 'recovery' check below takes over
      // (clicking Generate twice would invalidate the first code).
      if (/\/proofs\/manage\/additional/.test(path) && findTwoFactorGenerateRecovery() && !twoFactorReadRecoveryCode()) return 'recovery-generate';
      if (/recovery code/i.test(h) || (/recovery code/i.test(bodyText) && /save|write (it |this )down|print/i.test(bodyText))) return 'recovery';
      // v0.52 (Item 2): the recovery code can sit in a frame while
      // the top document shows no recovery heading at all — a
      // readable code in ANY document IS the recovery step (the
      // code must be saved before Next clicks past it).
      if (twoFactorReadRecoveryCode() && (anyDocHeadingMatches(/recovery code|two-step verification is turned on/i) || anyDocBodyMatches(/recovery code|your new code is|print code/i))) return 'recovery';
      // v0.37 (Item 4): the "turned on" page shows the recovery code
      // as "Your new code is …" — it IS the recovery step (save the
      // code first), not 'finishing' (which would click Next and lose
      // the once-shown code forever).
      if (/two-step verification is turned on/i.test(h) && twoFactorReadRecoveryCode()) return 'recovery';
      // v0.25 (Item 10, Update 6 step 3): the wizard's last screen
      // says verification is on AND shows Finish/Done — one click
      // still owed; only a button-less "is on" page counts as done.
      var doneHeading = /two-step verification (is on|turned on|is turned on|enabled)|your account is more secure/i.test(h)
        || /two-step verification (is on|turned on|is turned on|enabled)/i.test(bodyText)
        // v0.52 (Item 2): the "is on" heading can sit in a frame.
        || anyDocHeadingMatches(/two-step verification (is on|turned on|is turned on|enabled)|your account is more secure/i)
        || anyDocBodyMatches(/two-step verification (is on|turned on|is turned on|enabled)/i);
      if (doneHeading && findWizardAdvanceButton()) return 'finishing';
      if (doneHeading) return 'done';
      // v0.37 (Item 4): the wizard tail — the app-password page and
      // the final Finish page have no other marker; without these the
      // step is 'unknown' and the wizard stalls on its last screens.
      if ((/set up your (smart )?phone with an app password/i.test(h) || anyDocHeadingMatches(/set up your (smart )?phone with an app password/i)) && findWizardAdvanceButton()) return 'app-password';
      if ((/some other apps and devices need an app password/i.test(h) || anyDocHeadingMatches(/some other apps and devices need an app password/i)) && findWizardAdvanceButton()) return 'finishing';
      if (twoFactorReadKey()) return 'key';
      // v0.25 (Item 10, Update 5): the QR page ALSO shows the
      // "Code generated by app" input — the 'qr' (Can't scan) check
      // MUST run before 'verify-code', or the QR page is
      // mis-detected as verify-code and the driver tries to enter a
      // code with no key yet (the old order did exactly that).
      if (findTwoFactorCantScan()) return 'qr';
      var codeInput = findTwoFactorCodeInput();
      if (codeInput && (/authenticator|verification code|enter (the )?code|six-digit/i.test(h + ' ' + bodyText) || anyDocBodyMatches(/authenticator|verification code|enter (the )?code|six-digit/i))) return 'verify-code';
      // v0.25 (Item 10, Update 4): the "Set it up" button after the
      // "different authenticator app" link.
      if (findTwoFactorSetupButton()) return 'setup-app';
      // The app-choice step itself — even when the "Other" option is
      // MISSING. twoFactorStep() then reports needOther (stop, do not
      // guess the Authenticator path) instead of falling through to
      // 'identity', which would show the wrong guidance (no identity
      // code is involved on this screen at all).
      if (findTwoFactorOtherOption() || isTwoFactorChoiceStep()) return 'choose-app';
      if (/verify your identity/i.test(h) || (/verify your identity/i.test(bodyText) && codeInput)) return 'identity';
      if (/enter the code|code (was )?sent|we sent a code|check your (email|phone)/i.test(h + ' ' + bodyText) && codeInput) return 'identity';
      if (host === 'login.live.com' || host === 'login.microsoftonline.com' || findPassword()) return 'signin';
      return 'unknown';
    } catch (e) { return 'unknown'; }
  }

  // v0.42 (2FA combined page): the page can ASK for a code ('Code
  // generated by app' / 'entering a code below') while the input
  // itself is not findable (unknown markup). Clicking Next then
  // would submit an EMPTY code box and loop forever — the 'key'
  // branch reports codeInputMissing instead, so the driver pauses
  // for the user. The old key-only page ('Enter the following key
  // into your authenticator app') does NOT match: it asks for a key,
  // never a code.
  function pageWantsCode() {
    try {
      var bodyText = (document.body ? (document.body.innerText || '') : '');
      return /code generated by|enter(ing)? (a|the) (verification |authenticator )?code|six-digit/i.test(bodyText);
    } catch (e) { return false; }
  }

  // One driver step for the 2FA wizard. Returns an object the C#
  // driver acts on:
  //   {step, needIdentity} — wizard wants an identity code first
  //     (recovery email/phone): THE USER'S step, wait for him.
  //   {step, needSignIn} — not signed in yet: user signs in, watch.
  //   {step, action:'clickedOther'|'clickedCantScan'|'clickedSetupApp'|
  //     'clickedRecoveryNext'|'clickedFinish'|'clickedGenerateRecovery',
  //     waiting:true} — clicked, next tick sees the new screen.
  //   {step, needOther:true} — no "Other"/different-authenticator
  //     option on this page: STOP, do not guess the Authenticator path.
  //   {step, key[, needCode:true]} — the manual secret key (save it
  //     NOW: Microsoft shows it only once). needCode is set when the
  //     code input is already on the key page — the driver enters the
  //     TOTP there instead of waiting for a verify step that never
  //     comes. The code is the 30-second AUTHENTICATOR (TOTP) code,
  //     never an SMS/email OTP.
  //   {step, needCode:true} — C# generates the TOTP code from the
  //     saved key and calls twoFactorEnterCode.
  //   {step, key, codeInputMissing:true} — the page wants a code
  //     ('Code generated by app') but no input can be found: the
  //     driver must pause for the user, never click Next on the
  //     empty code box (v0.42 combined page).
  //   {step, recoveryCode[, action:'clickedRecoveryNext']} — the
  //     wizard's recovery code (save it). When a Next button is
  //     present the engine clicks it so the wizard finishes
  //     (Next, Next, Finish) instead of sitting on the code page.
  //     noAdvanceButton: the code is saved but NO Next/Finish button
  //     could be found — the drivers log it loudly (v0.52 Item 3).
  //   {step, done:true} — two-step verification is ON.
  //   {step:'unknown'} — mid-transition or unfamiliar layout: wait.
  //     diag: one-line diagnosis (step + URL + keyDiag + frames) on
  //     unknown / qr / verify-code steps with no key (v0.52 Item 4).
  // v0.25 (Item 10): the full sequence is EnableTfa -> identity
  // (if asked) -> "An app" -> "set up a different Authenticator
  // app" link -> "Set it up" button (if shown) -> QR page ->
  // "I can't scan the bar code" -> manual key -> TOTP code ->
  // Next -> recovery code -> Next, Next, Finish -> done. If the
  // wizard ends with no recovery code, the /additional manage
  // page's "Generate a new code" is the fallback (step
  // 'recovery-generate'). No step is skipped; identity re-verify
  // or a backup email/phone confirm mid-wizard pauses (needIdentity).
  // v0.53 (Item 1): the stuck-step diag builder — step + URL (no
  // query: uaid is a session token) + key reason + frame census +
  // live-page capture + content hash. Shared by the early-return
  // branches (identity / signin) and the end of twoFactorStep, so a
  // paused step always leaves its evidence in the Logs.
  function setTwoFactorDiag(out) {
    try { setDiagOnce(out, 'step=' + out.step + ' url=' + diagUrl() + ' keyDiag=' + (keyDiagText() || '-') + ' ' + msFrameInfo() + ' ' + captureDiagSuffix()); } catch (e2) {}
  }

  var lastCantScanClickAt = 0; // re-click guard: the link can linger
  // one tick after the click while the key loads — do not click it
  // twice within 10 s.
  var lastKeyNextClickAt = 0; // v0.40: same guard for the key-page
  // Next (below) — the key stays visible one tick after the click
  // while the code page loads; a second Next would click on the
  // code page with an empty input.
  function twoFactorStep() {
    var out = { step: 'unknown' };
    try {
      out.step = detectTwoFactorStep();
      if (out.step === 'identity') { out.needIdentity = true; setTwoFactorDiag(out); return out; }
      if (out.step === 'signin') { out.needSignIn = true; setTwoFactorDiag(out); return out; }
      if (out.step === 'done') { out.done = true; return out; }
      // v0.53 (Item 2): the wizard-host page is still settling in
      // the first 60 s after setup starts — a pause fired at 18 s
      // (live 2026-12-04) can be a mid-redirect page, not a real
      // challenge. While settling, a stuck page with no key reports
      // a waiting diag and NO pause flag — the drivers keep ticking.
      // Progress is never suppressed: a visible key, finishing /
      // intro, the setup-app / Other / CantScan clicks below, and
      // 'identity' / 'signin' (the user must act) all run as normal.
      var settlingStuck = out.step === 'unknown'
        || (out.step === 'choose-app' && !findTwoFactorOtherOption())
        || (out.step === 'qr' && !findTwoFactorCantScan());
      if (twoFactorSettling() && settlingStuck && !twoFactorReadKey()) {
        out.settling = true;
        try { setDiagOnce(out, 'waiting for wizard to load | step=' + out.step + ' url=' + diagUrl() + ' keyDiag=' + (keyDiagText() || '-') + ' ' + msFrameInfo() + ' ' + captureDiagSuffix()); } catch (e2) {}
        return out;
      }
      if (out.step === 'intro') {
        // v0.41 (Item C): the wizard intro page — one Next owed to
        // reach the app-choice step. Never Cancel (that abandons the
        // wizard the user asked the app to set up).
        var introBtn = findWizardAdvanceButton();
        if (!introBtn) { out.waiting = true; return out; }
        introBtn.click();
        out.action = 'clickedIntroNext'; out.waiting = true; return out;
      }
      if (out.step === 'finishing') {
        var finBtn = findWizardAdvanceButton();
        // v0.41 (Item F): a missing Finish button is a mid-transition
        // page, NOT a finished wizard — reporting done here closed
        // the browser before Finish was ever clicked (the old code
        // assumed "button gone = wizard is done"). Wait for the next
        // tick: the button renders, or the page lands on a real done
        // page and detect returns 'done' there.
        // v0.52 (Item 3): waiting silently forever is the same stall
        // with a nicer comment — name the missing button so the
        // drivers log it loudly instead.
        if (!finBtn) { out.noAdvanceButton = true; out.waiting = true; return out; }
        finBtn.click();
        out.action = 'clickedFinish'; out.waiting = true; return out;
      }
      if (out.step === 'recovery-generate') {
        // Defense in depth (the detect step already requires no
        // readable code): never regenerate while a code is showing.
        var existingCode = twoFactorReadRecoveryCode();
        if (existingCode) { out.recoveryCode = existingCode; return out; }
        var genBtn = findTwoFactorGenerateRecovery();
        if (!genBtn) { out.needOther = true; return out; }
        genBtn.click();
        out.action = 'clickedGenerateRecovery'; out.waiting = true; return out;
      }
      if (out.step === 'recovery') {
        var rc = twoFactorReadRecoveryCode();
        if (rc) {
          out.recoveryCode = rc;
          // v0.25 (Item 10, Update 6 step 3): the wizard is NOT done
          // when the code shows — report it AND click Next so the
          // wizard finishes (Next, Next, Finish). On the /additional
          // manage page there is no wizard to finish — never click
          // there (the driver completes on the reported code).
          if (!/\/proofs\/manage\/additional/.test(window.location.pathname || '')) {
            var nextBtn = findWizardAdvanceButton();
            if (nextBtn) { nextBtn.click(); out.action = 'clickedRecoveryNext'; out.waiting = true; }
            // v0.52 (Item 3): the code is saved but there is no Next
            // to click — the old code returned silently and the
            // wizard sat on the code page forever (live 2026-12-03:
            // code visible, Next unclicked, no log). Name it so the
            // drivers log it loudly.
            else { out.noAdvanceButton = true; }
          }
          return out;
        }
        // v0.41 (Item E): the old code returned with NO signal here
        // — the drivers saw a 'recovery' step with no code and did
        // nothing, forever, silently. Name it so the drivers log it
        // loudly instead of stalling quiet.
        out.recoveryCodeUnreadable = true;
        return out; // recovery heading, code not readable yet — wait
      }
      if (out.step === 'app-password') {
        // v0.37 (Item 4): "Set up your smart phone with an app
        // password" — informational tail page, one Next owed.
        var appBtn = findWizardAdvanceButton();
        if (!appBtn) return out;
        appBtn.click();
        out.action = 'clickedAppPasswordNext'; out.waiting = true; return out;
      }
      if (out.step === 'key') {
        var key = twoFactorReadKey();
        if (key) {
          out.key = key;
          // v0.25 (Item 10, Update 5): the manual-key page ALSO
          // shows the "Code generated by app" input — the driver
          // must enter the TOTP on THIS page. The old code stalled
          // on 'key' forever: the key stays visible, so the step
          // never changed to 'verify-code' and no code was entered.
          if (findTwoFactorCodeInput()) { out.needCode = true; return out; }
          // v0.42 (2FA combined page): the page wants a code but
          // no input can be found — NEVER click Next on the empty
          // code box (it loops forever on a validation error).
          // Report it so the driver pauses for the user instead.
          if (pageWantsCode()) { out.codeInputMissing = true; return out; }
          // v0.40 (Item 5, link 2 — DEADLOCK): the live key page
          // shows NO code input — the code input only appears after
          // this page's Next/Continue. Nothing ever clicked it: the
          // key was reported once, then both drivers did nothing
          // and the wizard sat on the key page forever. Advance
          // past it (guarded: one click per 10 s, so a lingering
          // key page never double-clicks onto the code page).
          if (Date.now() - lastKeyNextClickAt < 10000) { out.waiting = true; return out; }
          var keyNext = findWizardAdvanceButton();
          if (!keyNext) return out; // no Next to click — wait, do not guess
          lastKeyNextClickAt = Date.now();
          keyNext.click();
          out.action = 'clickedKeyNext'; out.waiting = true;
          return out;
        }
        // v0.50 (Item 11): the key page is showing but the key is not
        // readable — say so loudly instead of returning an empty
        // 'key' step the drivers do nothing with.
        out.keyUnreadable = true;
        out.keyDiag = keyDiagText();
        return out;
      }
      if (out.step === 'verify-code') {
        // v0.42: the key can sit on this page too (combined page
        // that detected as verify-code) — report it so the driver
        // saves it before asking for a code, never the reverse.
        var vk = twoFactorReadKey();
        if (vk) out.key = vk;
        // v0.50 (Item 11): no key on a page that mentions one — the
        // read failed, not the wizard. Loud diagnostic so the driver
        // pauses with the reason instead of generic help.
        else if (keyDiagText() !== '' && keyDiagText() !== 'no-key-phrasing') { out.keyUnreadable = true; out.keyDiag = keyDiagText(); }
        out.needCode = true; return out;
      }
      if (out.step === 'setup-app') {
        var setupBtn = findTwoFactorSetupButton();
        if (!setupBtn) { out.needOther = true; setTwoFactorDiag(out); return out; }
        setupBtn.click();
        out.action = 'clickedSetupApp'; out.waiting = true; return out;
      }
      if (out.step === 'choose-app') {
        var other = findTwoFactorOtherOption();
        if (!other) { out.needOther = true; setTwoFactorDiag(out); return out; }
        other.click();
        out.action = 'clickedOther'; out.waiting = true; return out;
      }
      if (out.step === 'qr') {
        // v0.52 (Item 2): NEVER click "Can't scan" while the key is
        // already visible — the click HIDES the key (shows the QR)
        // and the wizard then has no key to read at all (live
        // 2026-12-03: key on screen, engine paused for help).
        // Report the unreadable key loudly instead, with its reason.
        if (anyDocBodyMatches(/secret key/i)) {
          out.keyUnreadable = true;
          out.keyDiag = keyDiagText() || 'key-visible-no-read';
          setTwoFactorDiag(out);
          return out;
        }
        var cant = findTwoFactorCantScan();
        if (!cant) {
          // v0.52: a 'qr' step with no CantScan link used to stall
          // silently on needOther — the key read already failed by
          // now, so say that loudly instead of pausing generically.
          out.keyUnreadable = true;
          out.keyDiag = keyDiagText() || 'qr-no-cantscan';
          out.needOther = true;
          setTwoFactorDiag(out);
          return out;
        }
        if (Date.now() - lastCantScanClickAt < 10000) { out.waiting = true; return out; }
        lastCantScanClickAt = Date.now();
        cant.click();
        out.action = 'clickedCantScan'; out.waiting = true; return out;
      }
    } catch (e) {}
    // v0.50 (Item 11): no wizard step detected, but the page mentions
    // a key the read could not find — loud diagnostic, not a silent
    // 'unknown' tick. (keyDiagText is fresh here: detectTwoFactorStep
    // ran the key check on every path that reaches 'unknown'.)
    if (out.step === 'unknown' && keyDiagText() !== '' && keyDiagText() !== 'no-key-phrasing') { out.keyUnreadable = true; out.keyDiag = keyDiagText(); }
    // v0.52 (Item 4): one-line diagnosis for the Logs when the wizard
    // is stuck on a page the engine cannot drive — step + URL + key
    // reason + frame census. The drivers log each NEW diag once, so
    // the next live report names the page instead of guessing.
    // v0.53 (Items 1 + 4): the diag covers EVERY stuck step — the
    // pause branches above set it before returning (choose-app /
    // setup-app / qr all return early, so the end of this function
    // only ever sees 'unknown'). The diag carries the live-page
    // capture + a content hash, so a page change counts as a new
    // diag even when the URL + step + keyDiag are the same. The URL
    // carries no query string (uaid is a session token).
    if (out.step === 'unknown' && !out.key) {
      setTwoFactorDiag(out);
    }
    return out;
  }

  var api = {
    HOSTS: HOSTS,
    MAX_USERNAME_ATTEMPTS: MAX_USERNAME_ATTEMPTS,
    sanitizeUsername: sanitizeUsername,
    dottedUsernameBase: dottedUsernameBase,
    makeVariant: makeVariant,
    countryDisplay: countryDisplay,
    isVisible: isVisible,
    findEmail: findEmail,
    findPassword: findPassword,
    findFirst: findFirst,
    findLast: findLast,
    findCountry: findCountry,
    findMonth: findMonth,
    findDay: findDay,
    findYear: findYear,
    findDateInput: findDateInput,
    findNewEmailLink: findNewEmailLink,
    clickNewEmailLink: clickNewEmailLink,
    detectStep: detectStep,
    challengePresent: challengePresent,
    findPressHold: findPressHold,
    findRecoveryEmailField: findRecoveryEmailField,
    findAddEmailButton: findAddEmailButton,
    findSkipRecoveryControl: findSkipRecoveryControl,
    isRecoveryPage: isRecoveryPage,
    isSetupPage: isSetupPage,
    findSetupButton: findSetupButton,
    findTakenError: findTakenError,
    findBlockError: findBlockError,
    noteWrite: noteWrite,
    paceReady: paceReady,
    // v0.34 (REBUILD): the typing chain is deleted — writes are
    // synchronous (native setter; the year also has a sync per-char
    // write, typeTextSync). writeVerifiedField returns
    // 'done' | 'failed' | 'rejected' | 'waiting'.
    typeTextSync: typeTextSync,
    findStepError: findStepError,
    // v0.29 (Item 7): verify-before-Next for the main text fields.
    writeVerifiedField: writeVerifiedField,
    // v0.40: normalised value matcher (first-fill bare username).
    writeMatches: writeMatches,
    writeFailureText: writeFailureText,
    rejectedText: rejectedText,
    clickNext: clickNext,
    // v0.43 (Item 10): Loading detection. (v0.50 Item 10: the DOB Next
    // retry cap — dobNextStuck / dobNextAttempts / dobNextMax /
    // resetDobNext — is DELETED with the DOB auto-fill.)
    isLoadingPage: isLoadingPage,
    // v0.50 (Item 10 — MANUAL DOB): the page-DOB readers, exported so
    // the drivers and the Node tests can see what the user typed.
    dobPageValue: dobPageValue,
    dobFilledOnPage: dobFilledOnPage,
    fillField: fillField,
    setNativeValue: setNativeValue,
    fillStep: fillStep,
    allStepFieldsFilled: allStepFieldsFilled,
    resetDropdownState: resetDropdownState,
    emailValueForStep: emailValueForStep,
    usernameValueForRetry: usernameValueForRetry,
    // v0.17 (Task 1): DOB diagnostics + custom-dropdown driving,
    // exported so the content script can report WHY a DOB did not
    // fill and the Node tests can drive the pieces directly.
    // (v0.50 Item 10: fillDobFields is DELETED with the DOB auto-fill.)
    monthNameToNum: monthNameToNum,
    findCustomControl: findCustomControl,
    fillCustomDropdown: fillCustomDropdown,
    controlShowsValue: controlShowsValue,
    controlShownText: controlShownText,
    closeOpenDropdown: closeOpenDropdown,
    findOpenListbox: findOpenListbox,
    listOpenOptionTexts: listOpenOptionTexts,
    lastDobFailure: function () { try { return lastDobFailure; } catch (e) { return null; } },
    dobFailureText: dobFailureText,
    // v0.36: the DOB step's plain-language log (month/day/year picked,
    // verify, Next) — surfaced as res.dobLog; the drivers log the
    // changed lines so a live log shows where the step stopped.
    dobLogText: dobLogText,
    // v0.37 (Item 1): country acceptance helpers — a real shown
    // country counts even when it is not the wanted one.
    countryShowsAnyValue: countryShowsAnyValue,
    countryShowsWant: countryShowsWant,
    countryShownText: countryShownText,
    // v0.16 (Task 5): two-step-verification wizard driver.
    detectTwoFactorStep: detectTwoFactorStep,
    twoFactorStep: twoFactorStep,
    // v0.54 (Item 1): 2FA re-auth — the drivers and the extension
    // call this when twoFactorStep reports needSignIn.
    twoFactorSignIn: twoFactorSignIn,
    findTwoFactorOtherOption: findTwoFactorOtherOption,
    findTwoFactorCantScan: findTwoFactorCantScan,
    // v0.25 (Item 10): the rest of the wizard sequence.
    findTwoFactorSetupButton: findTwoFactorSetupButton,
    findTwoFactorGenerateRecovery: findTwoFactorGenerateRecovery,
    findWizardAdvanceButton: findWizardAdvanceButton,
    findButtonByText: findButtonByText,
    twoFactorReadKey: twoFactorReadKey,
    // v0.50 (Item 11): the key-read diagnostic — why the key was not
    // readable on this page ('', 'no-key-phrasing',
    // 'fallback-gate-no-match', 'body-fallback-no-match', 'read-error').
    keyDiagText: keyDiagText,
    // v0.53 (Items 1-3): live-page capture + settling clock + notice
    // diag + generic-OK finder, exported for the drivers and the
    // node tests.
    capturePageText: capturePageText,
    redactSecretsInText: redactSecretsInText,
    noticeDiagText: noticeDiagText,
    twoFactorSessionStart: twoFactorSessionStart,
    twoFactorSettling: twoFactorSettling,
    findGenericOkButton: findGenericOkButton,
    twoFactorReadRecoveryCode: twoFactorReadRecoveryCode,
    twoFactorEnterCode: twoFactorEnterCode,
    // v0.42 (2FA combined page): the code-input finder, exported so
    // the node tests can drive it directly (label-only inputs).
    findTwoFactorCodeInput: findTwoFactorCodeInput,
    // v0.25 (Item 6 update (c)): the AUTO-vs-PAUSE step table.
    STEP_RULES: STEP_RULES
  };

  try {
    if (typeof window !== 'undefined') window.OAMFillEngine = api;
    if (typeof globalThis !== 'undefined') globalThis.OAMFillEngine = api;
  } catch (e) {}
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})();
