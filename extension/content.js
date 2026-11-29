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
      pausedStatus: 'Auto-fill paused'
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
      pausedStatus: 'Auto-fill paused'
    },
    bn: {
      bannerTitle: 'CAPTCHA / যাচাইকরণ সম্পূর্ণ করুন, তারপর Resume চাপুন',
      pressHoldTitle: 'মানব যাচাই এসেছে — বোতাম টিপে ধরে রাখুন, তারপর টুল নিজে এগিয়ে যাবে',
      recoveryEmailTitle: 'পুনরুদ্ধারের ইমেল দরকার — পাতায় আপনার পুনরুদ্ধারের ইমেল লিখুন, তারপর Resume চাপুন।',
      recoverySkipTitle: "Microsoft এই পাতায় স্কিপের সুযোগ দেয়নি — পুনরুদ্ধারের ইমেল লিখুন বা পাতায় 'Skip' / 'I'll do this later' খুঁজে ক্লিক করুন, তারপর Resume চাপুন।",
      resumeBtn: 'Resume',
      takenTitle: 'ব্যবহারকারীর নামটি নেওয়া হয়েছে — ৮টি ভিন্ন নাম চেষ্টা করা হয়েছে (৩টি সাধারণ + ৫টি ডটসহ)। নিজে নতুন নাম লিখে Resume চাপুন — বানান বদলে বা মাঝে অন্য শব্দ যোগ করে।',
      blockedTitle: 'Microsoft অ্যাকাউন্ট তৈরি আটকে দিয়েছে — পাতায় লেখা ত্রুটি দেখুন',
      dobFailureTitle: 'জন্ম তারিখ পূরণ হয়নি — নিজে পূরণ করে Resume চাপুন',
      pausedStatus: 'অটো-ফিল থেমে আছে'
    },
    es: {
      bannerTitle: 'Completa el CAPTCHA / verificación y pulsa Reanudar',
      pressHoldTitle: 'Verificación humana — mantén pulsado el botón y la herramienta seguirá sola',
      recoveryEmailTitle: 'Falta el correo de recuperación — escríbelo en la página y pulsa Reanudar.',
      recoverySkipTitle: "Microsoft no ofrece omitir este paso en esta página: escribe el correo de recuperación o busca 'Skip' / 'I'll do this later' en la página y pulsa Reanudar.",
      resumeBtn: 'Reanudar',
      takenTitle: 'Ese nombre de usuario está en uso; se probaron 8 variantes (3 simples + 5 con punto). Escribe un nombre nuevo y pulsa Reanudar — prueba otra ortografía o añade una palabra.',
      blockedTitle: 'Microsoft bloqueó la creación de la cuenta: revisa el error de la página',
      dobFailureTitle: 'La fecha de nacimiento no se rellenó — complétala y pulsa Reanudar',
      pausedStatus: 'Autocompletado en pausa'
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
      chrome.runtime.sendMessage({ type: 'fillStatus', step: step, error: error || '', url: window.location.hostname });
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

  // ---------- main poll ----------

  function tick() {
    if (!fillData) { stopPolling(); return; }
    var E = engine();
    if (!E) { stopPolling(); return; }
    try {
      var step = E.detectStep();

      if (step === 'done') {
        log('flow done');
        reportStatus('done', '');
        stopPolling();
        try { chrome.runtime.sendMessage({ type: 'fillDone', originalEmail: fillData.originalEmail || fillData.email || '' }); } catch (e) {}
        return;
      }

      if (step === 'unknown') {
        // Page is mid-transition or an unfamiliar layout — wait for the
        // next poll. Never treat "step advanced" as a failure.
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
      if (pausedForChallenge || pausedForRecovery || pausedForRecoverySkip || pausedForDob) {
        var chNow = E.challengePresent();
        if (pausedForDob) {
          // v0.17 (Task 1): resume by itself once the DOB is filled
          // (the user typed/picked it by hand) or the flow moved on
          // past the DOB page — otherwise keep the banner up.
          if (step !== 'dob' && step !== 'country') {
            pausedForDob = false;
            dobFailStreak = 0;
            hideBanner();
            log('DOB step left — auto-resume');
          } else if (E.allStepFieldsFilled('dob', fillData)) {
            pausedForDob = false;
            dobFailStreak = 0;
            hideBanner();
            log('DOB filled by hand — auto-resume');
          } else return; // still unfilled — keep the banner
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
      if (res.waiting) return; // custom dropdown opening — next poll picks the option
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
      fillData = data;
      fillData.retryFill = false; // fresh session — first fill is FULL
      // v0.14 (Task 4): the native host writes the pending fill as a
      // string dict, so skipRecovery arrives as "true"/"false" — the
      // built-in driver passes a real boolean. Accept both.
      fillData.skipRecovery = data.skipRecovery === true || data.skipRecovery === 'true';
      lang = (data.lang && STRINGS[data.lang]) ? data.lang : 'en';
      usernameAttempts = 0;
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
