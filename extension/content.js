// Outlook Account Manager — Auto-fill content script (MV3)
// Fills Microsoft signup/login pages step by step, from fill data supplied
// by the desktop app (via the background service worker + native host).
// NEVER crashes the page: every step is wrapped in try/catch. If anything
// is missing, the fields are left for the user.
// CAPTCHA / phone / OTP are ALWAYS done by the user — the script pauses
// and shows a banner with a Resume button.
//
// v0.09: WATCH MODE — a challenge pause no longer stops polling.
// The poll keeps running while paused; when the user finishes the
// challenge (or types the missing recovery email), filling resumes by
// itself. Resume is only a manual fallback. The banner always shows
// the CURRENT pause kind (press-and-hold gets its own guidance);
// the old stale-banner bug (CAPTCHA message stuck on the DOB page)
// cannot happen again.
//
// All step logic lives in the SHARED engine (fill-engine.js, loaded
// before this file by the manifest) — step detection, selectors,
// custom-dropdown DOB/country handling, the "Get a new email address"
// signup variant, and the taken-username retry. This file only owns the
// session (poll loop, banner, status reporting, taken-retry state).
// The built-in browser injects the same engine, so both hosts run the
// EXACT same flow.
//
// v0.17 (Task 1): a DOB that will not fill pauses with its reason
// (banner + popup status + dobFailed marker to the app) after three
// failed ticks, and resumes by itself once the user fills it by
// hand; when no fill is stored at load, the worker is asked to claim
// the next queued fill (per-entry FIFO queue in the native host).
(function () {
  'use strict';

  // Human-like pacing (v0.13, Task 4): the poll ran on a fixed 2000 ms
  // cadence — perfectly regular ticks are a machine tell. Each tick now
  // reschedules itself after a jittered 1.7–2.6 s (the WPF driver
  // jitters the same way). The engine's own 0.9–2.5 s pause before Next
  // is unchanged.
  var POLL_MIN_MS = 1700;
  var POLL_JITTER_MS = 900;

  var fillData = null;      // {email, username, password, firstName, lastName, dob, country, recoveryEmail, skipRecovery, originalEmail, lang?}
  var lang = 'en';

  // User-visible strings only. The app passes lang ("en"/"ur"/"bn"/"es")
  // in the pending-fill JSON; "ur" is Roman Urdu (Latin script), so its
  // strings are the same as the English ones here. Default "en" if missing/unknown.
  var STRINGS = {
    en: {
      bannerTitle: 'CAPTCHA / verification complete karo, phir Resume dabao',
      pressHoldTitle: 'Human check aaya hai — button ko press karke hold karo, phir tool khud aage chalega',
      recoveryEmailTitle: 'Recovery email chahiye — page par apni recovery email type karo, phir Resume dabao.',
      recoverySkipTitle: "Microsoft ne is page par skip ka option nahi diya — recovery email type karo ya page par 'Skip' / 'I'll do this later' dhoondh kar click karo, phir Resume dabao.",
      resumeBtn: 'Resume',
      takenTitle: 'Username taken hai — 8 variants try kar liye (3 plain + 5 dot wale). Khud naya username likh kar Resume dabao — spelling badal kar ya beech mein koi aur lafz jod kar.',
      blockedTitle: 'Microsoft blocked this account creation — check the error shown on the page',
      dobFailureTitle: 'Date of birth nahi bhara — khud bhar kar Resume dabao',
      dobNextTitle: 'Date of birth khud type karo — Create form wali DOB hi page par type karo, phir Next dabao. Engine DOB nahi bharta.',
      noticeNoButtonTitle: 'Notice aaya hai ("A quick note") — OK button nahi mila. Page par OK khud dabao.',
      writeFailureTitle: 'Field nahi bhara — khud bhar kar Resume dabao',
      pausedStatus: 'Auto-fill paused',
      twoFactorIdentityTitle: 'Identity check — enter the code Microsoft sent you on the page; the wizard continues itself',
      twoFactorSigninTitle: 'Sign in on the page — the wizard continues itself',
      twoFactorHelpTitle: 'Two-step setup needs you — pick "set up a different Authenticator app" on the page (NOT Microsoft Authenticator); the wizard continues itself'
    },
    ur: {
      bannerTitle: 'CAPTCHA / verification complete karo, phir Resume dabao',
      pressHoldTitle: 'Human check aaya hai — button ko press karke hold karo, phir tool khud aage chalega',
      recoveryEmailTitle: 'Recovery email chahiye — page par apni recovery email type karo, phir Resume dabao.',
      recoverySkipTitle: "Microsoft ne is page par skip ka option nahi diya — recovery email type karo ya page par 'Skip' / 'I'll do this later' dhoondh kar click karo, phir Resume dabao.",
      resumeBtn: 'Resume',
      takenTitle: 'Username taken hai — 8 variants try kar liye (3 plain + 5 dot wale). Khud naya username likh kar Resume dabao — spelling badal kar ya beech mein koi aur lafz jod kar.',
      blockedTitle: 'Microsoft ne account creation rok diya — page par likha error dekho',
      dobFailureTitle: 'Date of birth nahi bhara — khud bhar kar Resume dabao',
      noticeNoButtonTitle: 'Notice aaya hai ("A quick note") — OK button nahi mila. Page par OK khud dabao.',
      dobNextTitle: 'Date of birth khud type karo — Create form wali DOB hi page par type karo, phir Next dabao. Engine DOB nahi bharta.',
      writeFailureTitle: 'Field nahi bhara — khud bhar kar Resume dabao',
      pausedStatus: 'Auto-fill paused',
      twoFactorIdentityTitle: 'Identity check — Microsoft ne jo code bheja hai woh page par daal do, wizard khud aage chalega',
      twoFactorSigninTitle: 'Page par sign in karo — wizard khud aage chalega',
      twoFactorHelpTitle: 'Two-step setup mein aap ki zaroorat hai — page par "set up a different Authenticator app" chunein (Microsoft Authenticator NAHI); wizard khud aage chalega'
    },
    bn: {
      bannerTitle: 'CAPTCHA / যাচাইকরণ সম্পূর্ণ করুন, তারপর Resume চাপুন',
      pressHoldTitle: 'মানব যাচাই এসেছে — বোতাম টিপে ধরে রাখুন, তারপর টুল নিজে এগিয়ে যাবে',
      recoveryEmailTitle: 'পুনরুদ্ধারের ইমেল দরকার — পাতায় আপনার পুনরুদ্ধারের ইমেল লিখুন, তারপর Resume চাপুন।',
      recoverySkipTitle: "Microsoft এই পাতায় স্কিপের সুযোগ দেয়নি — পুনরুদ্ধারের ইমেল লিখুন বা পাতায় 'Skip' / 'I'll do this later' খুঁজে ক্লিক করুন, তারপর Resume চাপুন।",
      resumeBtn: 'Resume',
      takenTitle: 'ব্যবহারকারীর নামটি নেওয়া হয়েছে — ৮টি ভিন্ন নাম চেষ্টা করা হয়েছে (৩টি সাধারণ + ৫টি ডটসহ)। নিজে নতুন নাম লিখে Resume চাপুন — বানান বদলে বা মাঝে অন্য শব্দ যোগ করে।',
      blockedTitle: 'Microsoft অ্যাকাউন্ট তৈরি আটকে দিয়েছে — পাতায় লেখা ত্রুটি দেখুন',
      noticeNoButtonTitle: 'নোটিশ এসেছে ("A quick note") — OK বোতাম পাওয়া যায়নি। পাতায় OK নিজে চাপুন।',
      dobFailureTitle: 'জন্ম তারিখ পূরণ হয়নি — নিজে পূরণ করে Resume চাপুন',
      dobNextTitle: 'জন্ম তারিখ নিজে লিখুন — ফর্মের জন্ম তারিখই পাতায় লিখুন, তারপর Next চাপুন। ইঞ্জিন জন্ম তারিখ পূরণ করে না।',
      writeFailureTitle: 'ফিল্ড পূরণ হয়নি — নিজে পূরণ করে Resume চাপুন',
      pausedStatus: 'অটো-ফিল থেমে আছে',
      twoFactorIdentityTitle: 'পরিচয় যাচাই — Microsoft যে কোড পাঠিয়েছে তা পাতায় লিখুন, উইজার্ড নিজে এগিয়ে যাবে',
      twoFactorSigninTitle: 'পাতায় সাইন ইন করুন — উইজার্ড নিজে এগিয়ে যাবে',
      twoFactorHelpTitle: 'Two-step সেটআপে আপনার সাহায্য দরকার — পাতায় "set up a different Authenticator app" বেছে নিন (Microsoft Authenticator নয়); উইজার্ড নিজে এগিয়ে যাবে'
    },
    es: {
      bannerTitle: 'Completa el CAPTCHA / verificación y pulsa Reanudar',
      pressHoldTitle: 'Verificación humana — mantén pulsado el botón y la herramienta seguirá sola',
      recoveryEmailTitle: 'Falta el correo de recuperación — escríbelo en la página y pulsa Reanudar.',
      recoverySkipTitle: "Microsoft no ofrece omitir este paso en esta página: escribe el correo de recuperación o busca 'Skip' / 'I'll do this later' en la página y pulsa Reanudar.",
      resumeBtn: 'Reanudar',
      takenTitle: 'Ese nombre de usuario está en uso; se probaron 8 variantes (3 simples + 5 con punto). Escribe un nombre nuevo y pulsa Reanudar — prueba otra ortografía o añade una palabra.',
      noticeNoButtonTitle: 'Apareció el aviso ("A quick note") y no se encontró el botón OK. Pulsa OK en la página.',
      blockedTitle: 'Microsoft bloqueó la creación de la cuenta: revisa el error de la página',
      dobFailureTitle: 'La fecha de nacimiento no se rellenó — complétala y pulsa Reanudar',
      dobNextTitle: 'Escribe la fecha de nacimiento tú mismo: usa la misma fecha del formulario y pulsa Siguiente. El motor no rellena la fecha.',
      writeFailureTitle: 'El campo no se rellenó — complétalo y pulsa Reanudar',
      pausedStatus: 'Autocompletado en pausa',
      twoFactorIdentityTitle: 'Verificación de identidad — introduce en la página el código que te envió Microsoft; el asistente seguirá solo',
      twoFactorSigninTitle: 'Inicia sesión en la página — el asistente seguirá solo',
      twoFactorHelpTitle: 'La configuración en dos pasos necesita tu ayuda — elige «set up a different Authenticator app» en la página (NO Microsoft Authenticator); el asistente seguirá solo'
    }
  };

  function t(key) {
    try {
      var pack = STRINGS[lang] || STRINGS.en;
      return pack[key] || STRINGS.en[key] || key;
    } catch (e) { return key; }
  }
  var polling = false;
  var pollTimer = null;
  var lastStep = '';
  // v0.51 (Item 1): done-confirmation — the first 'done' poll only
  // arms the finish; the flow ends on the SECOND consecutive 'done'
  // poll, so a notice that renders a poll late is still seen.
  var doneStreak = 0;
  var usernameAttempts = 0;
  var usernameBase = '';
  var waitingForTakenCheck = false; // just clicked Next on the email step; next poll checks for "taken"
  // Watch mode (v0.09): when a challenge / missing recovery email pauses
  // filling, polling KEEPS RUNNING. Each tick checks whether the user
  // has finished (challenge gone / recovery email typed) and resumes by
  // itself — Resume is only a manual fallback, never required.
  var pausedForChallenge = false;
  var pausedKind = '';
  var pausedForRecovery = false;
  // v0.14 (Task 4): paused because skip is ON but the page offers no
  // skip control — the user types the recovery email or clicks the
  // page's own skip link; watch mode resumes by itself either way.
  var pausedForRecoverySkip = false;
  // v0.17 (Task 1): paused because the DOB would not fill (engine
  // reported a reason after re-driving it) — the user fills it by
  // hand; watch mode resumes by itself once the DOB holds a value.
  // dobFailStreak counts straight failed fillStep ticks before the
  // pause (3 ≈ 5–8 s of re-driving, so a slow dropdown opening does
  // not false-pause).
  var pausedForDob = false;
  var dobFailStreak = 0;
  var dobFailReason = '';
  // v0.43 (Item 10): paused because the DOB Next was clicked 3 times
  // without the page advancing — the user checks the DOB + country
  // on the page; watch mode resumes by itself when the page advances
  // or the stuck state clears (DOB edited).
  // v0.50 (Item 9): paused while the notice OK cannot be found.
  var pausedForNotice = false;
  // v0.50 (Item 10 — MANUAL DOB): the typed DOB was already reported once.
  var dobTypedReported = false;
  // v0.36: the DOB step's plain-language log (month/day/year picked,
  // verify, Next) — logged only when it changes, so the extension
  // log shows exactly where the step stopped.
  var lastDobLog = '';
  // v0.29 (Item 7): paused because a main text field (email,
  // password, first/last name, recovery email) would not fill in
  // 3 verify+retry attempts — the user types it by hand; watch
  // mode resumes by itself once the step's fields hold their
  // values. Same 3-streak discipline as the DOB pause above.
  var pausedForWrite = false;
  var writeFailStreak = 0;
  var writeFailReason = '';
  // v0.25 (Item 10, extension path): the 2FA wizard in this tab.
  // twoFactorEmail is set by the background worker's 'twoFactor'
  // message (email + wizard URL from the app); the poll below
  // drives the wizard with the SAME engine the built-in browser
  // uses. Markers (key / recovery code / done) are reported to the
  // app only once a session is known — without an email they cannot
  // be keyed. The signup fill NEVER runs on a 2FA page (see the
  // guard in tick() and startSession()).
  var twoFactorEmail = '';
  var twoFactorActive = false;
  var twoFactorLastRequestAt = 0;
  var twoFactorLastCodeRequestAt = 0;
  // v0.54 (Item 1): throttle for the 2FA re-auth sign-in attempt.
  var twoFactorLastSignInAt = 0;
  var twoFactorLastCodeEntered = '';
  var twoFactorReportedKey = '';
  var twoFactorReportedRecovery = '';
  var twoFactorDoneReported = false;
  var twoFactorBannerStep = '';
  // v0.53 (Item 2): the 60 s settling clock — started once on the
  // first 2FA tick of this page (the content script re-runs per
  // navigation, so the clock is per-page by construction).
  var twoFactorSessionStarted = false;
  // v0.53 (Item 1): the last diag logged to the extension console
  // (deduped — a steady page logs once, a changed page logs again).
  var twoFactorLastDiag = '';
  // v0.41 (Item H): post-Finish completion — the Finish click was
  // seen, and the page after it shows no wizard step at all.
  var twoFactorFinishClicked = false;
  var twoFactorUnknownTicks = 0;

  function t(key) {
    try {
      var pack = STRINGS[lang] || STRINGS.en;
      return pack[key] || STRINGS.en[key] || key;
    } catch (e) { return key; }
  }

  // Banner title for the CURRENT pause kind — the banner always shows
  // what is happening NOW, never a stale CAPTCHA message (v0.09).
  function titleForKind(kind) {
    if (kind === 'presshold') return t('pressHoldTitle');
    return t('bannerTitle');
  }
  var bannerEl = null;

  function engine() {
    try { return window.OAMFillEngine || null; } catch (e) { return null; }
  }

  function log() {
    try { console.log.apply(console, ['[OAM autofill]'].concat(Array.prototype.slice.call(arguments))); } catch (e) {}
  }

  // v0.25 (Item 10, extension path): the 2FA wizard lives on the
  // account hosts, NOT the signup hosts.
  var TWOFACTOR_HOSTS = ['account.microsoft.com', 'account.live.com'];
  function isTwoFactorHost() {
    try { return TWOFACTOR_HOSTS.indexOf(window.location.hostname) !== -1; } catch (e) { return false; }
  }
  function isTwoFactorPage() {
    // A wizard page: an account host where the engine sees a 2FA
    // step (not 'unknown'). The account HOME page is not a wizard
    // page — detectTwoFactorStep returns 'unknown' there, so the
    // home page never starts a wizard session by itself.
    try {
      if (!isTwoFactorHost()) return false;
      var E = engine();
      if (!E || !E.detectTwoFactorStep) return false;
      return E.detectTwoFactorStep() !== 'unknown';
    } catch (e) { return false; }
  }
  function askTwoFactorRequest() {
    // Ask the background worker for the queued 2FA request (the app
    // writes it when a creation finishes). Throttled to once per
    // 10 s — the request may be written AFTER this page loaded.
    try {
      var now = Date.now();
      if (now - twoFactorLastRequestAt < 10000) return;
      twoFactorLastRequestAt = now;
      chrome.runtime.sendMessage({ type: 'requestTwoFactor' });
    } catch (e) {}
  }

  // ---------- banner ----------

  function showBanner(text, showResume) {
    try {
      hideBanner();
      var bar = document.createElement('div');
      bar.id = 'oam-autofill-banner';
      bar.style.cssText = 'position:fixed;top:0;left:0;right:0;z-index:2147483647;background:#f59e0b;color:#1f2937;font:600 15px/1.4 system-ui,sans-serif;padding:12px 16px;text-align:center;box-shadow:0 2px 8px rgba(0,0,0,.25);';
      var span = document.createElement('span');
      span.textContent = text;
      bar.appendChild(span);
      if (showResume) {
        var btn = document.createElement('button');
        btn.textContent = t('resumeBtn');
        btn.style.cssText = 'margin-left:16px;background:#1f2937;color:#fff;border:0;border-radius:6px;padding:6px 16px;font:600 14px system-ui,sans-serif;cursor:pointer;';
        btn.addEventListener('click', function () {
          // Resume is a manual fallback: clear every pause flag and
          // restart. With watch mode (v0.09) this is rarely needed —
          // the engine resumes by itself once the user finishes.
          hideBanner();
          pausedForChallenge = false;
          pausedKind = '';
          pausedForRecovery = false;
          pausedForRecoverySkip = false;
          pausedForDob = false;
          dobFailStreak = 0;
          dobFailReason = '';
          pausedForNotice = false;
          dobTypedReported = false;
          pausedForWrite = false;
          writeFailStreak = 0;
          writeFailReason = '';
          usernameAttempts = 0; // Resume adopts whatever is in the field now.
          if (fillData) fillData.retryFill = false;
          waitingForTakenCheck = false;
          startPolling();
        });
        bar.appendChild(btn);
      }
      document.documentElement.appendChild(bar);
      bannerEl = bar;
    } catch (e) {}
  }

  function hideBanner() {
    try {
      if (bannerEl && bannerEl.parentNode) bannerEl.parentNode.removeChild(bannerEl);
      bannerEl = null;
    } catch (e) {}
  }

  function setStatus(text) {
    // Surface page errors as status text only (banner is reserved for
    // challenges / taken-username pauses). Logged, never thrown.
    try { log('status:', text); } catch (e) {}
  }

  // ---------- username "already taken" auto-retry ----------

  function tryUsernameVariant(emailEl) {
    // Returns true if a variant was filled + Next clicked.
    // Sequence (v0.15, Task 10 — same in the app + built-in + CDP):
    // retries 1-3 PLAIN (firstname+lastname + digits, no dot),
    // retries 4-8 DOTTED (firstname.lastname + fresh 2-4 digits),
    // max 8 attempts, then the poll pauses for the user.
    // v0.12 (Shoaib 05:53 EST): the retry fills the BARE username
    // only (base + new digits) — NO @outlook.com, NO .com. The
    // domain was already set by the first FULL fill; refilling the
    // full address confuses the field/domain. First fill stays FULL.
    try {
      var E = engine();
      if (!E) return false;
      if (usernameAttempts >= E.MAX_USERNAME_ATTEMPTS) return false;
      usernameAttempts++;
      var variant = E.makeVariant(usernameBase, usernameAttempts,
        fillData ? fillData.firstName : '', fillData ? fillData.lastName : '');
      log('username taken — trying variant', usernameAttempts, variant);
      E.setNativeValue(emailEl, '');
      fillData.retryFill = true; // engine: bare value + leave the domain alone
      E.fillField(emailEl, E.usernameValueForRetry({ username: variant }));
      fillData.username = variant;
      // v0.37 (Item 2): persist the retry state — a tab navigation /
      // reload mid-retry re-reads the stored fill, and startSession
      // used to reset retryFill=false + usernameAttempts=0 there, so
      // the retry filled the ORIGINAL username FULL again.
      try {
        var stored = {};
        for (var k in fillData) { if (Object.prototype.hasOwnProperty.call(fillData, k)) stored[k] = fillData[k]; }
        stored.username = variant; stored.retryFill = true; stored.usernameAttempts = usernameAttempts;
        chrome.storage.local.set({ pendingFill: stored });
      } catch (e) {}
      E.clickNext();
      waitingForTakenCheck = true;
      return true;
    } catch (e) { return false; }
  }

  // ---------- status reporting (popup/badge) ----------

  // The popup shows the last fill step / error, so the user is never in
  // the dark about why a fill did not happen. Only sent when something
  // changes (step change, pause, done, error) — never every tick.
  var lastReported = '';
  function reportStatus(step, error) {
    try {
      var key = step + '|' + (error || '');
      if (key === lastReported) return;
      lastReported = key;
      // v0.40 (routing watchdog): the email travels with the status —
      // background.js forwards it to the native host, which writes
      // fill-status.json, the app's ONLY proof the extension is
      // alive in the browser for THIS account.
      var statusEmail = (fillData && (fillData.originalEmail || fillData.email)) || '';
      chrome.runtime.sendMessage({ type: 'fillStatus', step: step, error: error || '', url: window.location.hostname, originalEmail: statusEmail });
    } catch (e) {}
  }

  // v0.16 (Task 3, F5): a pause is also a CHALLENGE for the main app —
  // the app has no FillChallenge event on the Extension fill method, so
  // without this the header pill never leaves Ready while the user is
  // stuck on a CAPTCHA/phone/OTP/recovery/taken step in the browser.
  // Same dedup idea as reportStatus (once per kind + email), forwarded
  // by background.js to the native host, which writes challenge.json;
  // the app polls it on its 2-second timer. The popup status above is
  // unchanged — reportChallenge always reports 'paused' there too.
  var lastChallenge = '';
  function reportChallenge(kind) {
    reportStatus('paused', kind);
    try {
      var email = (fillData && (fillData.originalEmail || fillData.email)) || '';
      var key = kind + '|' + email;
      if (key === lastChallenge) return;
      lastChallenge = key;
      chrome.runtime.sendMessage({ type: 'fillChallenge', originalEmail: email, kind: kind });
    } catch (e) {}
  }

  // ---------- two-factor wizard poll (v0.25, Item 10) ----------

  // One driver step for the 2FA wizard (extension path). Same engine
  // call the built-in driver makes; the outcomes are reported to the
  // app as markers (key / recovery code / done) or answered with a
  // TOTP code from the app (verify-code step). Identity / sign-in /
  // missing-"Other" are THE USER'S steps — banner + keep polling
  // (watch mode), never auto-filled, never guessed.
  function twoFactorTick() {
    var E = engine();
    if (!E) return;
    // v0.53 (Item 2): start the engine's 60 s settling clock once on
    // the first 2FA tick of this page.
    if (!twoFactorSessionStarted && E.twoFactorSessionStart) {
      twoFactorSessionStarted = true;
      try { E.twoFactorSessionStart(); } catch (e) {}
    }
    // v0.51 (Item 1): the post-creation notice / passkey /
    // stay-signed-in interstitial can sit between creation-finish
    // and the wizard — click it here (the creation fill is already
    // finished), else the wizard stalls on 'unknown' with no log
    // (v0.50 live: the 3-minute silent gap). Only the three
    // post-creation steps are intercepted; a wizard page reports
    // 'unknown' from detectStep and falls through untouched.
    var _ps = E.detectStep();
    if (_ps === 'notice' || _ps === 'passkey' || _ps === 'staysignedin') {
      try { E.fillStep(_ps, {}); } catch (e) {}
      // v0.53 (Item 3): log what the page actually said (capture)
      // with the click, so the extension console carries the same
      // evidence as the app Logs.
      var _nd = '';
      try { _nd = (E.noticeDiagText ? E.noticeDiagText() : '') || ''; } catch (e2) {}
      log('post-creation step in 2FA wizard: ' + _ps + ' — button clicked' + (_nd ? ' — ' + _nd : ''));
      return;
    }
    try {
      var res = E.twoFactorStep();
      if (!res) return;
      // v0.53 (Item 1): the diag (step + URL + capture + hash) in the
      // extension console too, deduped — a steady page logs once, a
      // changed page logs again. The C# drivers log the same diag in
      // the app Logs; the extension path has no C# tick.
      if (res.diag && !res.diagRepeat && res.diag !== twoFactorLastDiag) { twoFactorLastDiag = res.diag; log('2FA diag: ' + res.diag); }
      // v0.37 (Item 4): the wizard can start without the app's 2FA
      // request (creation finished but FillFinished never fired) —
      // fall back to the stored signup fill's email so the key /
      // recovery code / done are still reported and a TOTP code is
      // still requested. Without an email nothing is reported at all.
      var email = twoFactorEmail || (fillData && (fillData.originalEmail || fillData.email)) || '';
      // v0.41 (Item H): post-Finish completion — after the Finish
      // click the wizard lands on the account home page, where the
      // engine sees 'unknown' (no wizard markers). Two consecutive
      // 'unknown' ticks after a Finish click mean the wizard is over.
      if (res.action === 'clickedFinish') { twoFactorFinishClicked = true; twoFactorUnknownTicks = 0; }
      else if (twoFactorFinishClicked) {
        if (res.step === 'unknown') { twoFactorUnknownTicks++; }
        else { twoFactorUnknownTicks = 0; }
      }
      if ((res.step === 'done' && res.done) || twoFactorUnknownTicks >= 2) {
        if (email && !twoFactorDoneReported) {
          twoFactorDoneReported = true;
          try { chrome.runtime.sendMessage({ type: 'twoFactorDone', originalEmail: email }); } catch (e) {}
        }
        // v0.41 (Items F + H): the wizard is done — open Outlook in
        // this same tab (signed-in) so the user can verify everything
        // before the close-confirm dialog. The 500 ms delay lets the
        // done message reach the app before the navigation. The tab
        // is NEVER closed here (silent auto-close is banned).
        try { setTimeout(function () { try { location.href = 'https://outlook.live.com/mail/0/inbox'; } catch (e) {} }, 500); } catch (e) {}
        stopPolling();
        return;
      }
      if (res.key && email && res.key !== twoFactorReportedKey) {
        twoFactorReportedKey = res.key;
        try { chrome.runtime.sendMessage({ type: 'twoFactorKey', originalEmail: email, key: res.key }); } catch (e) {}
      }
      if (res.recoveryCode && email && res.recoveryCode !== twoFactorReportedRecovery) {
        twoFactorReportedRecovery = res.recoveryCode;
        try { chrome.runtime.sendMessage({ type: 'twoFactorRecoveryCode', originalEmail: email, code: res.recoveryCode }); } catch (e) {}
      }
      // v0.41 (Item E): the recovery page shows but its code cannot be
      // read — log it (loud in the extension console) instead of
      // stalling silently; the wizard still advances by hand.
      if (res.recoveryCodeUnreadable) log('two-factor recovery code unreadable on this page');
      // v0.50 (Item 11): the key page shows but the key cannot be
      // read — log the exact reason (loud in the extension console)
      // instead of stalling silently; the wizard still advances by
      // hand, and the app's 2FA tick pauses with the same reason.
      if (res.keyUnreadable) log('two-factor key unreadable: ' + (res.keyDiag || ''));
      if (res.needIdentity) {
        // The user's step — banner once per step (not every tick),
        // keep polling so the wizard resumes by itself.
        if (twoFactorBannerStep !== 'identity') {
          twoFactorBannerStep = 'identity';
          reportStatus('twofactor-identity', '');
          showBanner(t('twoFactorIdentityTitle'), true);
        }
        return;
      }
      if (res.needSignIn) {
        // v0.54 (Item 1): the wizard landed on Microsoft's sign-in
        // page (re-auth) — sign back in with the account's OWN
        // password (the fill data saved at creation) instead of
        // pausing forever (live 2026-12-06). A challenge page is
        // never filled (the engine reports it and we pause); the
        // attempt is throttled to once per 5 s. No password on file
        // = the old banner behaviour (the user signs in by hand).
        var _pw = (fillData && fillData.password) || '';
        if (_pw && Date.now() - twoFactorLastSignInAt >= 5000) {
          twoFactorLastSignInAt = Date.now();
          try {
            var _sr = E.twoFactorSignIn(email, _pw);
            if (_sr && (_sr.action || _sr.waiting)) {
              twoFactorBannerStep = '';
              hideBanner();
              log('2FA re-auth: signing in again to continue 2FA setup');
              return;
            }
          } catch (e2) {}
        }
        if (twoFactorBannerStep !== 'signin') {
          twoFactorBannerStep = 'signin';
          reportStatus('twofactor-signin', '');
          showBanner(t('twoFactorSigninTitle'), true);
        }
        return;
      }
      if (res.needOther) {
        if (twoFactorBannerStep !== 'help') {
          twoFactorBannerStep = 'help';
          reportStatus('twofactor-help', '');
          showBanner(t('twoFactorHelpTitle'), true);
        }
        return;
      }
      // v0.42 (2FA combined page): the page wants a code but the code
      // input cannot be found — loud help banner, never a silent stall
      // and never a Next click on an empty code box (the engine
      // returns codeInputMissing for this; see fill-engine.js).
      if (res.codeInputMissing) {
        if (twoFactorBannerStep !== 'help') {
          twoFactorBannerStep = 'help';
          reportStatus('twofactor-help', '');
          showBanner(t('twoFactorHelpTitle'), true);
        }
        return;
      }
      // v0.52 (Item 3): the recovery / finishing page shows but its
      // Next/Finish button cannot be found — same loud help banner
      // as a missing code input, never a silent stall.
      if (res.noAdvanceButton) {
        if (twoFactorBannerStep !== 'help') {
          twoFactorBannerStep = 'help';
          reportStatus('twofactor-help', '');
          showBanner(t('twoFactorHelpTitle'), true);
        }
        log('two-factor no Next/Finish button on step ' + (res.step || ''));
        return;
      }
      // Past the pauses — drop any pause banner.
      if (twoFactorBannerStep) { twoFactorBannerStep = ''; hideBanner(); }
      if (res.needCode) {
        // Verify-code step (or the key page with its own code input):
        // ask the app for a fresh TOTP code — throttled to once per
        // 10 s so a slow answer does not spam the host. The code
        // arrives as a 'twoFactorCode' runtime message (see the
        // listener in init()) and is entered there, once per code.
        var now = Date.now();
        if (email && now - twoFactorLastCodeRequestAt >= 10000) {
          twoFactorLastCodeRequestAt = now;
          try { chrome.runtime.sendMessage({ type: 'requestTwoFactorCode', originalEmail: email }); } catch (e) {}
        }
        return;
      }
      // Clicked steps (clickedOther / clickedCantScan / clickedSetupApp
      // / clickedRecoveryNext / clickedFinish / clickedGenerateRecovery)
      // and 'unknown' (mid-transition) just wait for the next tick.
    } catch (e) { log('two-factor tick error', e && e.message); }
  }

  // ---------- main poll ----------

  function tick() {
    if (!fillData && !twoFactorActive) { stopPolling(); return; }
    var E = engine();
    if (!E) { stopPolling(); return; }
    // v0.25 (Item 10, extension path): a 2FA wizard page NEVER runs
    // the signup fill — the wizard is driven by twoFactorTick()
    // above. This also covers a tab that loaded on a wizard page
    // with a stored signup fill (browser restart mid-wizard).
    if (isTwoFactorHost()) {
      if (isTwoFactorPage() || twoFactorActive) {
        twoFactorActive = true;
        twoFactorTick();
        return;
      }
      // v0.41 (Item B): the post-creation notice / passkey /
      // stay-signed-in pages live on these SAME account hosts — the
      // old code never ran the signup fill here, so the notice OK
      // was never clicked and the page sat forever. When the signup
      // engine sees one of those steps (and a fill is queued), fall
      // through to the signup fill below instead of returning here.
      // The 2FA wizard itself is untouched: a wizard page still
      // takes the twoFactorTick branch above.
      if (fillData) {
        var postStep = E.detectStep();
        if (postStep === 'notice' || postStep === 'passkey' || postStep === 'staysignedin') {
          // fall through to the signup fill below
        } else { askTwoFactorRequest(); return; }
      } else { askTwoFactorRequest(); return; }
    }
    if (!fillData) { stopPolling(); return; }
    try {
      var step = E.detectStep();

      if (step === 'done') {
        // v0.51 (Item 1): done needs TWO consecutive polls (see
        // doneStreak above) — a notice that renders a poll late is
        // seen on the second poll instead of the flow ending with
        // the notice unclicked (v0.50 live, CDP + built-in same fix).
        doneStreak++;
        if (doneStreak < 2) return;
        log('flow done');
        reportStatus('done', '');
        stopPolling();
        try { chrome.runtime.sendMessage({ type: 'fillDone', originalEmail: fillData.originalEmail || fillData.email || '' }); } catch (e) {}
        return;
      }
      doneStreak = 0;

      if (step === 'unknown') {
        // Page is mid-transition or an unfamiliar layout — wait for the
        // next poll. Never treat "step advanced" as a failure.
        return;
      }

      if (step === 'loading') {
        // v0.43 (Item 10): Microsoft Loading interstitial — the DOB
        // Next worked and Microsoft is holding the request. Wait
        // patiently: no fill, no click, no fail, no reload. Logged
        // once per episode (on the step change); the user can stop
        // manually if Microsoft never advances.
        if (step !== lastStep) { lastStep = step; log('Microsoft loading page — waiting patiently'); reportStatus('loading', ''); }
        return;
      }

      // Username-taken check: we clicked Next on the email step last poll.
      if (waitingForTakenCheck) {
        waitingForTakenCheck = false;
        if (step === 'email') {
          var emailEl = E.findEmail();
          var taken = emailEl ? E.findTakenError(emailEl) : null;
          if (taken) {
            setStatus('username taken: ' + taken);
            reportStatus('email', 'username taken: ' + taken);
            if (usernameAttempts < E.MAX_USERNAME_ATTEMPTS) {
              tryUsernameVariant(emailEl);
              return;
            }
            // Out of attempts — pause for the user.
            stopPolling();
            setStatus(t('pausedStatus'));
            reportChallenge('taken');
            showBanner(t('takenTitle'), true);
            return;
          }
          // No taken error and still on the email step: the page may just
          // be slow — fall through and refill/click again below.
        } else {
          // Step advanced past email: the (possibly variant) username was accepted.
          var accepted = (fillData.username || '').split('@')[0];
          if (accepted && usernameAttempts > 0) {
            try { chrome.runtime.sendMessage({ type: 'usernameAccepted', originalEmail: fillData.originalEmail || fillData.email || '', username: accepted }); } catch (e) {}
          }
          usernameAttempts = 0;
          fillData.retryFill = false; // retry over — later fills are normal again
        }
      }

      // Watch mode (v0.09): paused for a challenge / missing recovery
      // email, but still polling. When the user finishes, resume by
      // itself — Resume is only a manual fallback, never required.
      // (This is the fix for the stale-banner bug: the old code called
      // stopPolling() on a challenge, so nothing ever resumed and the
      // banner kept saying "CAPTCHA" on later pages like the DOB page.)
      if (pausedForChallenge || pausedForRecovery || pausedForRecoverySkip || pausedForDob || pausedForNotice || pausedForWrite) {
        // v0.51 (Item 1): the notice / passkey / stay-signed-in step
        // is clicked even while paused — a paused driver must still
        // click OK (v0.50 live: the notice sat unclicked while the
        // driver was paused). Skipped while pausedForNotice: that
        // pause means the OK button was NOT found, and re-running
        // fillStep would just re-scan (no click) every poll.
        if ((step === 'notice' || step === 'passkey' || step === 'staysignedin') && !pausedForNotice) {
          var _nr = null;
          try { _nr = E.fillStep(step, fillData); } catch (e) {}
          if (_nr && _nr.waiting) { hideBanner(); log('post-creation step while paused: ' + step + ' — button clicked'); }
          else if (_nr && _nr.noticeNoButton) { pausedForNotice = true; setStatus(t('pausedStatus')); reportChallenge('notice'); showBanner(t('noticeNoButtonTitle'), true); log('notice OK not found: ' + (_nr.noticeDiag || '')); }
          return;
        }
        var chNow = E.challengePresent();
        if (pausedForWrite) {
          // v0.29 (Item 7): resume by itself once the step's fields
          // hold their values (the user typed the field by hand) —
          // allStepFieldsFilled now verifies EXACT values, so a
          // half-typed field does not false-resume. The step moving
          // on (user clicked Next by hand) resumes too.
          if (E.allStepFieldsFilled(step, fillData)) {
            pausedForWrite = false;
            writeFailStreak = 0;
            hideBanner();
            log('field filled by hand — auto-resume');
          } else return; // still unfilled — keep the banner
        } else if (pausedForDob) {
          // v0.50 (Item 10 — MANUAL DOB): resume ONLY once the page
          // advances (the user typed the DOB and clicked Next
          // himself) — NOT when the fields fill, because the engine
          // never clicks Next on a DOB page. While still on the page
          // with a filled DOB, report the typed DOB once so the app
          // record matches what he typed.
          if (step !== 'dob' && step !== 'country') {
            pausedForDob = false;
            dobFailStreak = 0;
            dobTypedReported = false;
            hideBanner();
            log('DOB step left — auto-resume');
          } else {
            if (E.dobFilledOnPage && E.dobFilledOnPage() && !dobTypedReported) {
              dobTypedReported = true;
              try { chrome.runtime.sendMessage({ type: 'dobTyped', originalEmail: fillData.originalEmail || fillData.email || '', dob: E.dobPageValue() }); } catch (e) {}
              log('DOB typed on page: ' + E.dobPageValue());
            }
            return; // still on the DOB page — keep the banner
          }
        } else if (pausedForNotice) {
          // v0.50 (Item 9): resume by itself once the notice page is
          // gone (the user clicked OK by hand).
          if (step !== 'notice') {
            pausedForNotice = false;
            hideBanner();
            log('notice page left — auto-resume');
          } else return; // still on the notice page — keep the banner
        } else if (pausedForChallenge) {
          if (chNow) {
            if (chNow !== pausedKind) {
              pausedKind = chNow;
              setStatus(t('pausedStatus'));
              reportChallenge(chNow);
              showBanner(titleForKind(chNow), true);
            }
            return; // still waiting for the user
          }
          // Challenge gone — resume filling by itself.
          pausedForChallenge = false;
          pausedKind = '';
          hideBanner();
          log('challenge gone — auto-resume');
        } else if (pausedForRecoverySkip) {
          // v0.14 (Task 4): resume by itself once the recovery step is
          // gone (user clicked the page's own skip) or the recovery
          // field holds a value (user typed the address instead).
          if (step !== 'recovery') {
            pausedForRecoverySkip = false;
            hideBanner();
            log('recovery step left — auto-resume');
          } else {
            var recElSkip = E.findRecoveryEmailField();
            if (recElSkip && recElSkip.value) {
              pausedForRecoverySkip = false;
              hideBanner();
              log('recovery email typed — auto-resume');
            } else return; // still on the recovery page, nothing typed yet
          }
        } else {
          var recEl = E.findRecoveryEmailField();
          if (!recEl || !recEl.value) return; // user has not typed it yet
          pausedForRecovery = false;
          hideBanner();
          log('recovery email typed — auto-resume');
        }
        // Fall through and fill the (possibly new) step below.
      }

      // CAPTCHA / phone / OTP / press-and-hold: pause, never auto-advance
      // the human check itself. Polling KEEPS RUNNING in watch mode (above)
      // so the fill resumes by itself once the user finishes.
      var challengeKind = E.challengePresent();
      if (challengeKind) {
        pausedForChallenge = true;
        pausedKind = challengeKind;
        setStatus(t('pausedStatus'));
        reportChallenge(challengeKind);
        showBanner(titleForKind(challengeKind), true);
        return;
      }

      // Creation blocked by Microsoft (v0.08): report it and STOP — never
      // bypass. The app records the outcome (created / blocked + page
      // error) so the user sees the real rate.
      var blocked = E.findBlockError();
      if (blocked) {
        stopPolling();
        setStatus('blocked: ' + blocked);
        reportStatus('blocked', blocked);
        showBanner(t('blockedTitle') + ' — ' + blocked, false);
        try { chrome.runtime.sendMessage({ type: 'creationBlocked', originalEmail: fillData.originalEmail || fillData.email || '', text: blocked }); } catch (e) {}
        return;
      }

      // Fill the current step, then auto-click Next when it is complete.
      // The engine also handles the signup "Get a new email address"
      // variant: it clicks that link first and reports newEmailClicked
      // — we wait for the form to switch instead of clicking Next.
      if (step !== lastStep) { lastStep = step; dobFailStreak = 0; reportStatus(step, ''); }
      var res = E.fillStep(step, fillData);
      if (res.newEmailClicked) return;
      // v0.36: the DOB step's plain-language log — only when it
      // changes, so the log shows where the step stopped.
      if (res.dobLog && res.dobLog !== lastDobLog) { lastDobLog = res.dobLog; log('DOB: ' + res.dobLog); }
      // v0.14 (Task 4): the page's own skip control was clicked — the
      // flow advances itself. Report it before the waiting return
      // below (recoverySkipped always comes with waiting=true).
      if (res.recoverySkipped) { reportStatus('recovery', 'skipped'); return; }
      // v0.17 (Task 1): the DOB would not fill — never wait silently.
      // A failure that RECURS across ticks (3 straight failure
      // ticks, waiting or not) pauses with the reason on the banner +
      // popup status + the app log, so the user fills it by hand;
      // watch mode above resumes by itself once the DOB holds a
      // value. One transient failure never pauses: the streak only
      // grows on ticks that actually carry a failure, and resets when
      // the step changes or the DOB fills.
      if ((step === 'dob' || step === 'country') && res.dobFailure && !res.filled) {
        dobFailStreak++;
        reportStatus('dob', res.dobFailure);
        if (dobFailStreak >= 3 && !pausedForDob) {
          pausedForDob = true;
          dobFailReason = res.dobFailure;
          log('DOB fill failed: ' + res.dobFailure);
          try { chrome.runtime.sendMessage({ type: 'dobFailed', originalEmail: fillData.originalEmail || fillData.email || '', reason: res.dobFailure }); } catch (e) {}
          showBanner(t('dobFailureTitle') + ': ' + res.dobFailure, true);
        }
        return;
      }
      // v0.29 (Item 7): a main text field would not fill — same
      // discipline as the DOB block above. A failure that RECURS
      // across ticks (3 straight failure ticks) pauses with the
      // reason on the banner + popup status + the app log, so the
      // user fills it by hand; watch mode above resumes by itself
      // once the step's fields hold their values. One transient
      // failure never pauses: the streak only grows on ticks that
      // actually carry a failure, and resets when the step changes
      // (the `step !== lastStep` reset above) or the field fills.
      if (res.writeFailure && !res.filled) {
        writeFailStreak++;
        reportStatus(step, res.writeFailure);
        if (writeFailStreak >= 3 && !pausedForWrite) {
          pausedForWrite = true;
          writeFailReason = res.writeFailure;
          log('write failed: ' + res.writeFailure);
          try { chrome.runtime.sendMessage({ type: 'writeFailed', originalEmail: fillData.originalEmail || fillData.email || '', reason: res.writeFailure }); } catch (e) {}
          showBanner(t('writeFailureTitle') + ': ' + res.writeFailure, true);
        }
        return;
      }
      if (res.waiting) return; // custom dropdown opening — next poll picks the option
      if (res.needDob && !pausedForDob) {
        // v0.50 (Item 10 — MANUAL DOB): the DOB page is showing with
        // empty fields — pause with guidance; the user types the
        // form's DOB and clicks Next himself, and the watch mode
        // above resumes by itself once the page advances.
        pausedForDob = true;
        dobTypedReported = false;
        setStatus(t('pausedStatus'));
        reportChallenge('dobnext');
        showBanner(t('dobNextTitle'), true);
        return;
      }
      if (res.dobManualFilled && !dobTypedReported) {
        // The user typed the DOB (the engine never fills it) — report
        // it once so the app record matches the page. No banner: the
        // pausedForDob watch above already shows the guidance, and
        // the user still has to click Next himself.
        dobTypedReported = true;
        try { chrome.runtime.sendMessage({ type: 'dobTyped', originalEmail: fillData.originalEmail || fillData.email || '', dob: res.dobTyped || '' }); } catch (e) {}
        log('DOB typed on page: ' + (res.dobTyped || ''));
      }
      if (res.noticeNoButton && !pausedForNotice) {
        // v0.50 (Item 9): the notice is showing but its OK button
        // could not be found — pause with guidance; the user clicks
        // OK himself and the flow resumes when the page advances.
        // The diagnostic (what the engine saw) goes to the log so
        // the next report names the exact page shape.
        pausedForNotice = true;
        setStatus(t('pausedStatus'));
        reportChallenge('notice');
        showBanner(t('noticeNoButtonTitle'), true);
        log('notice OK not found: ' + (res.noticeDiag || ''));
        return;
      }
      if (step === 'dob' || step === 'country') dobFailStreak = 0;
      if (res.needRecoverySkipManual) {
        // Skip is ON but the page offers no skip control — NEVER invent
        // an address or click "Add email". Pause with guidance; the
        // user types the address or clicks the page's own skip link,
        // and the watch mode above resumes by itself.
        pausedForRecoverySkip = true;
        setStatus(t('pausedStatus'));
        reportChallenge('recovery-skip');
        showBanner(t('recoverySkipTitle'), true);
        return;
      }
      if (res.needRecoveryEmail) {
        // No stored recovery email — NEVER invent one. Pause with a clear
        // message; the user types it on the page and the watch mode above
        // resumes by itself (Resume is only a fallback).
        pausedForRecovery = true;
        setStatus(t('pausedStatus'));
        reportChallenge('recovery-email');
        showBanner(t('recoveryEmailTitle'), true);
        return;
      }
      if (res.filled && E.allStepFieldsFilled(step, fillData)) {
        if (step === 'email') waitingForTakenCheck = true;
        E.clickNext();
      }
    } catch (e) {
      // Never crash the page.
      log('tick error', e && e.message);
    }
  }

  function scheduleNextTick() {
    try {
      // A throwing tick must never kill polling (setInterval survived
      // one; a chained setTimeout would not) — tick is guarded, and
      // the next tick is scheduled regardless.
      pollTimer = setTimeout(function () { if (polling) { try { tick(); } catch (e) {} scheduleNextTick(); } },
        POLL_MIN_MS + Math.floor(Math.random() * POLL_JITTER_MS));
    } catch (e) {}
  }

  function startPolling() {
    try {
      if (polling) return;
      polling = true;
      lastStep = '';
      tick(); // run right after load
      scheduleNextTick();
    } catch (e) {}
  }

  function stopPolling() {
    try {
      polling = false;
      if (pollTimer) { clearTimeout(pollTimer); pollTimer = null; }
    } catch (e) {}
  }

  // ---------- session start ----------

  function startSession(data) {
    try {
      if (!data) return;
      var E = engine();
      if (!E) { log('fill engine (fill-engine.js) not loaded — fill disabled'); return; }
      if (E.HOSTS.indexOf(window.location.hostname) === -1) return;
      // v0.25 (Item 10, extension path): NEVER start a signup fill
      // on a 2FA page — a stored fill on a wizard page (browser
      // restart mid-wizard) would fill wizard fields with signup
      // data. The wizard is driven by twoFactorTick(), not fillStep().
      if (isTwoFactorPage()) return;
      fillData = data;
      // v0.37 (Item 2): a stored retry resumes in retry mode — the
      // first fill after a navigation/reload mid-retry is the BARE
      // variant, never the original username FULL again. A fresh
      // session (no stored retry) still fills FULL first.
      var resumingRetry = data.retryFill === true || data.retryFill === 'true';
      fillData.retryFill = resumingRetry;
      // v0.14 (Task 4): the native host writes the pending fill as a
      // string dict, so skipRecovery arrives as "true"/"false" — the
      // built-in driver passes a real boolean. Accept both.
      fillData.skipRecovery = data.skipRecovery === true || data.skipRecovery === 'true';
      lang = (data.lang && STRINGS[data.lang]) ? data.lang : 'en';
      usernameAttempts = resumingRetry ? (parseInt(data.usernameAttempts, 10) || 0) : 0;
      usernameBase = E.sanitizeUsername(data.username || data.email || '');
      waitingForTakenCheck = false;
      pausedForDob = false;
      dobFailStreak = 0;
      dobFailReason = '';
      hideBanner();
      log('fill session started for', data.originalEmail || data.email);
      startPolling();
    } catch (e) {}
  }

  function init() {
    try {
      var E = engine();
      if (!E) { log('fill engine (fill-engine.js) not loaded — fill disabled'); return; }
      // v0.25 (Item 10, extension path): the 2FA wizard lives on the
      // account hosts — start the 2FA poll there. The listener is
      // registered BEFORE polling starts, so the background worker's
      // 'twoFactor' / 'twoFactorCode' replies can never arrive before
      // this tab is listening. No signup fill ever runs on these
      // hosts (no requestFill is sent from here either — the signup
      // session lives on the login/signup hosts).
      if (isTwoFactorHost()) {
        try {
          chrome.runtime.onMessage.addListener(function (msg) {
            try {
              if (msg && msg.type === 'twoFactor' && msg.email) {
                twoFactorEmail = msg.email;
                twoFactorDoneReported = false;
                twoFactorReportedKey = '';
                twoFactorReportedRecovery = '';
                log('two-factor session started for', msg.email);
              } else if (msg && msg.type === 'twoFactorCode' && msg.code) {
                // One fresh code, entered once — a repeat delivery of
                // the same code is never re-entered.
                if (msg.code !== twoFactorLastCodeEntered) {
                  twoFactorLastCodeEntered = msg.code;
                  try { if (E.twoFactorEnterCode) E.twoFactorEnterCode(msg.code); } catch (e) {}
                }
              }
            } catch (e) {}
          });
        } catch (e) {}
        twoFactorActive = true;
        // v0.37 (Item 4): remember the creation email from the stored
        // fill, so the wizard reports even without the app's 2FA
        // request (see twoFactorTick's fallback). No signup fill ever
        // runs on these hosts — the email is only used for reporting.
        try {
          chrome.storage.local.get('pendingFill', function (res) {
            try { if (res && res.pendingFill && (res.pendingFill.originalEmail || res.pendingFill.email)) fillData = res.pendingFill; } catch (e) {}
          });
        } catch (e) {}
        startPolling();
        return;
      }
      if (E.HOSTS.indexOf(window.location.hostname) === -1) return;
      try {
        chrome.storage.local.get('pendingFill', function (res) {
          try {
            if (res && res.pendingFill) startSession(res.pendingFill);
            // v0.17 (Task 1): no stored fill — the background worker
            // may already be connected (it only claims on connect),
            // so ask it to claim the next queued fill from the host
            // instead of sitting idle with no data.
            else { try { chrome.runtime.sendMessage({ type: 'requestFill' }); } catch (e) {} }
          } catch (e) {}
        });
      } catch (e) {}
      try {
        chrome.runtime.onMessage.addListener(function (msg) {
          try {
            if (msg && msg.type === 'fill' && msg.data) startSession(msg.data);
          } catch (e) {}
        });
      } catch (e) {}
    } catch (e) {}
  }

  init();
})();
