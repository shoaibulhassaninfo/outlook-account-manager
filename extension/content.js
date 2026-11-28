// Outlook Account Manager — Auto-fill content script (MV3)
// Fills Microsoft signup/login pages step by step, from fill data supplied
// by the desktop app (via the background service worker + native host).
// NEVER crashes the page: every step is wrapped in try/catch. If anything
// is missing, the fields are left for the user.
// CAPTCHA / phone / OTP are ALWAYS done by the user — the script pauses
// and shows a banner with a Resume button.
(function () {
  'use strict';

  var HOSTS = ['login.live.com', 'signup.live.com', 'outlook.live.com', 'login.microsoftonline.com'];
  var POLL_MS = 2000;
  var MAX_USERNAME_ATTEMPTS = 5;

  var fillData = null;      // {email, username, password, firstName, lastName, dob, recoveryEmail, originalEmail, lang?}
  var lang = 'en';

  // User-visible strings only (4 strings). The app passes lang ("en"/"ur"/"bn"/"es")
  // in the pending-fill JSON; "ur" is Roman Urdu (Latin script), so its
  // strings are the same as the English ones here. Default "en" if missing/unknown.
  var STRINGS = {
    en: {
      bannerTitle: 'CAPTCHA / verification complete karo, phir Resume dabao',
      resumeBtn: 'Resume',
      takenTitle: 'Username taken hai — khud naya username likh kar Resume dabao.',
      pausedStatus: 'Auto-fill paused'
    },
    ur: {
      bannerTitle: 'CAPTCHA / verification complete karo, phir Resume dabao',
      resumeBtn: 'Resume',
      takenTitle: 'Username taken hai — khud naya username likh kar Resume dabao.',
      pausedStatus: 'Auto-fill paused'
    },
    bn: {
      bannerTitle: 'CAPTCHA / যাচাইকরণ সম্পূর্ণ করুন, তারপর Resume চাপুন',
      resumeBtn: 'Resume',
      takenTitle: 'ব্যবহারকারীর নামটি নেওয়া হয়েছে — নিজে নতুন নাম লিখে Resume চাপুন।',
      pausedStatus: 'অটো-ফিল থেমে আছে'
    },
    es: {
      bannerTitle: 'Completa el CAPTCHA / verificación y pulsa Reanudar',
      resumeBtn: 'Reanudar',
      takenTitle: 'Ese nombre de usuario ya está en uso; escribe uno nuevo y pulsa Reanudar.',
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
  var bannerEl = null;

  function log() {
    try { console.log.apply(console, ['[OAM autofill]'].concat(Array.prototype.slice.call(arguments))); } catch (e) {}
  }

  // ---------- helpers ----------

  function isVisible(el) {
    try {
      if (!el) return false;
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

  function setNativeValue(el, value) {
    try {
      var proto = el.tagName === 'TEXTAREA' ? window.HTMLTextAreaElement.prototype
        : el.tagName === 'SELECT' ? window.HTMLSelectElement.prototype
        : window.HTMLInputElement.prototype;
      var setter = Object.getOwnPropertyDescriptor(proto, 'value').set;
      setter.call(el, value);
      el.dispatchEvent(new Event('input', { bubbles: true }));
      el.dispatchEvent(new Event('change', { bubbles: true }));
      return true;
    } catch (e) { return false; }
  }

  function fillField(el, value) {
    if (!el || value === undefined || value === null || value === '') return false;
    try {
      if (el.value === value) return true;
      el.focus();
      setNativeValue(el, value);
      // Verify the value stuck; fall back to a plain assignment if needed.
      if (el.value !== value) {
        el.value = value;
        el.dispatchEvent(new Event('input', { bubbles: true }));
        el.dispatchEvent(new Event('change', { bubbles: true }));
      }
      return el.value === value || el.value !== '';
    } catch (e) { return false; }
  }

  function setSelect(el, value, monthName) {
    // value: option value (e.g. "1" for January) or option text.
    try {
      var opts = el.options;
      for (var i = 0; i < opts.length; i++) {
        if (opts[i].value === String(value) || opts[i].text.trim().toLowerCase() === String(value).toLowerCase()
          || (monthName && opts[i].text.trim().toLowerCase().indexOf(monthName.toLowerCase()) === 0)) {
          el.selectedIndex = i;
          el.dispatchEvent(new Event('change', { bubbles: true }));
          return true;
        }
      }
      // Last resort: set by value directly.
      setNativeValue(el, value);
      return el.value === String(value);
    } catch (e) { return false; }
  }

  // ---------- field selectors ----------

  var EMAIL_SELECTORS = [
    'input[name="loginfmt"]', '#MemberName', 'input[type="email"]', '#i0118',
    'input[name*="mail" i]', 'input[id*="email" i]', 'input[placeholder*="mail" i]',
    'input[placeholder*="email" i]', 'input[placeholder*="username" i]'
  ];
  var PASSWORD_SELECTORS = ['input[type="password"]', '#i0118', 'input[name="passwd"]'];
  var FIRST_SELECTORS = ['#FirstName', 'input[name="FirstName"]', 'input[name*="first" i]', 'input[id*="first" i]'];
  var LAST_SELECTORS = ['#LastName', 'input[name="LastName"]', 'input[name*="last" i]', 'input[id*="last" i]'];
  var MONTH_SELECTORS = ['#BirthMonth', 'select[name="BirthMonth"]', 'select[name*="month" i]'];
  var DAY_SELECTORS = ['#BirthDay', 'select[name="BirthDay"]', 'input[name="BirthDay"]', 'select[name*="day" i]'];
  var YEAR_SELECTORS = ['#BirthYear', 'select[name="BirthYear"]', 'input[name="BirthYear"]', 'select[name*="year" i]'];
  var DATE_SELECTORS = ['input[type="date"]'];

  function findEmail() { return firstVisible(EMAIL_SELECTORS); }
  function findPassword() { return firstVisible(PASSWORD_SELECTORS); }
  function findFirst() { return firstVisible(FIRST_SELECTORS); }
  function findLast() { return firstVisible(LAST_SELECTORS); }
  function findMonth() { return firstVisible(MONTH_SELECTORS); }
  function findDay() { return firstVisible(DAY_SELECTORS); }
  function findYear() { return firstVisible(YEAR_SELECTORS); }
  function findDateInput() { return firstVisible(DATE_SELECTORS); }

  // ---------- step detection (visible fields only) ----------

  function detectStep() {
    try {
      var host = window.location.hostname;
      var path = window.location.pathname || '';
      if (host === 'outlook.live.com' && (path.indexOf('/mail') === 0 || path === '/')) return 'done';
      if (findPassword()) return 'password';
      if (findFirst() || findLast()) return 'name';
      if (findMonth() || findDay() || findYear() || findDateInput()) return 'dob';
      if (findEmail()) return 'email';
      // Account page / mailbox reached without a recognised field.
      if (host === 'outlook.live.com') return 'done';
      return 'unknown';
    } catch (e) { return 'unknown'; }
  }

  function clickNext() {
    try {
      var btn = firstVisible(['button[type="submit"]', '#idSIButton9', 'input[type="submit"]']);
      if (btn) { btn.click(); return true; }
      var buttons = document.querySelectorAll('button');
      for (var i = 0; i < buttons.length; i++) {
        var b = buttons[i];
        if (isVisible(b) && /next|continue/i.test(b.textContent || '')) { b.click(); return true; }
      }
    } catch (e) {}
    return false;
  }

  // ---------- challenge detection (CAPTCHA / phone / OTP) ----------

  function challengePresent() {
    // Returns the challenge kind ('captcha' | 'phone' | 'otp') or ''.
    try {
      if (document.querySelector('iframe[src*="captcha" i], .g-recaptcha, [id*="captcha" i], [data-testid*="captcha" i], [class*="hcaptcha" i], [id*="hcaptcha" i]')) return 'captcha';
      var tel = firstVisible(['input[type="tel"]']);
      if (tel) return 'phone';
      var otp = firstVisible(['input[name*="otp" i]', 'input[name*="code" i]', 'input[inputmode="numeric"]']);
      if (otp) return 'otp';
      // Visible "enter the code" style prompt without a fillable field yet.
      var alerts = document.querySelectorAll('[role="alert"], [aria-live="assertive"]');
      for (var i = 0; i < alerts.length; i++) {
        if (isVisible(alerts[i]) && /verif|code sent|enter the code|captcha/i.test(alerts[i].textContent || '')) return 'captcha';
      }
    } catch (e) {}
    return '';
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
          hideBanner();
          usernameAttempts = 0; // Resume adopts whatever is in the field now.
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

  var TAKEN_RE = /already|taken|not available|isn'?t available|try another|in use|already exists/i;

  function findTakenError(emailEl) {
    try {
      var els = document.querySelectorAll('[role="alert"], [aria-live="assertive"], [class*="error" i], [id*="error" i]');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (isVisible(el) && TAKEN_RE.test(el.textContent || '')) return (el.textContent || '').trim();
      }
      // Email field's parent container, up to 2 levels up — scoped, so a
      // generic "Already have an account?" elsewhere on the page never matches.
      var node = emailEl;
      for (var level = 0; level < 2 && node; level++) {
        node = node.parentElement;
        if (!node) break;
        var txt = node.textContent || '';
        // Only the container's own error-ish text: check child error nodes
        // or a short container text, not the whole page.
        var errKids = node.querySelectorAll('[class*="error" i], [id*="error" i], [role="alert"]');
        for (var j = 0; j < errKids.length; j++) {
          if (TAKEN_RE.test(errKids[j].textContent || '')) return (errKids[j].textContent || '').trim();
        }
      }
    } catch (e) {}
    return null;
  }

  function sanitizeBase(base) {
    try {
      base = (base || '').split('@')[0];
      base = base.replace(/[^A-Za-z0-9._-]/g, '');
      if (!/^[A-Za-z]/.test(base)) base = 'user.' + base;
      return base;
    } catch (e) { return 'user'; }
  }

  function randDigits(n) {
    var s = '';
    for (var i = 0; i < n; i++) s += Math.floor(Math.random() * 10);
    return s;
  }

  function buildVariant(base, attempt) {
    // attempt is 1-based (1..5). Keep within 64 chars.
    var year = String(new Date().getFullYear());
    var suffix = '';
    var joiner = '';
    if (attempt === 1) { suffix = randDigits(3); }
    else if (attempt === 2) { suffix = randDigits(3); joiner = '.'; }
    else if (attempt === 3) { suffix = randDigits(2); joiner = '_'; }
    else if (attempt === 4) { suffix = year; }
    else { suffix = randDigits(4); joiner = '.'; }
    var maxBase = 64 - joiner.length - suffix.length;
    var b = base.length > maxBase ? base.slice(0, maxBase) : base;
    return b + joiner + suffix;
  }

  function tryUsernameVariant(emailEl) {
    // Returns true if a variant was filled + Next clicked.
    try {
      if (usernameAttempts >= MAX_USERNAME_ATTEMPTS) return false;
      usernameAttempts++;
      var variant = buildVariant(usernameBase, usernameAttempts);
      log('username taken — trying variant', usernameAttempts, variant);
      setNativeValue(emailEl, '');
      fillField(emailEl, variant);
      fillData.username = variant;
      clickNext();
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

  // ---------- per-step fill ----------

  function emailValueForStep() {
    try {
      // SIGNUP page (signup.live.com) takes the USERNAME ONLY — the page
      // appends @outlook.com itself (domain dropdown). Filling the full
      // "user@outlook.com" here is rejected by the page. LOGIN pages
      // (login.live.com / outlook.live.com) take the full email.
      // (v0.05 fix: the old code always returned the full email, so the
      // signup step never filled — the WPF built-in browser already did
      // this host check correctly.)
      if (window.location.hostname === 'signup.live.com') {
        if (fillData.username) return fillData.username.split('@')[0];
        return (fillData.email || '').split('@')[0];
      }
      if (fillData.username) return fillData.username + '@outlook.com';
      return fillData.email || '';
    } catch (e) { return ''; }
  }

  function fillStep(step) {
    try {
      if (step === 'email') {
        var emailEl = findEmail();
        if (!emailEl) return false;
        var val = emailValueForStep();
        if (val && !emailEl.value) fillField(emailEl, val);
        if (!emailEl.value) return false;
        if (!usernameBase) usernameBase = sanitizeBase(fillData.username || (fillData.email || ''));
        return true; // filled (or already filled) — caller clicks Next
      }
      if (step === 'password') {
        var pwEl = findPassword();
        if (!pwEl) return false;
        if (fillData.password && !pwEl.value) fillField(pwEl, fillData.password);
        return !!pwEl.value;
      }
      if (step === 'name') {
        var f = findFirst(), l = findLast();
        var ok = true;
        if (f && fillData.firstName && !f.value) fillField(f, fillData.firstName);
        if (l && fillData.lastName && !l.value) fillField(l, fillData.lastName);
        if (f && !f.value) ok = false;
        if (l && !l.value) ok = false;
        return ok;
      }
      if (step === 'dob') {
        if (!fillData.dob) return false;
        var parts = String(fillData.dob).split('-'); // yyyy-MM-dd
        if (parts.length !== 3) return false;
        var year = parts[0], monthNum = parseInt(parts[1], 10), day = parseInt(parts[2], 10);
        var monthNames = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
        var okDob = true;
        var dateEl = findDateInput();
        if (dateEl) {
          if (!dateEl.value) fillField(dateEl, fillData.dob);
          return !!dateEl.value;
        }
        var mEl = findMonth(), dEl = findDay(), yEl = findYear();
        if (mEl) {
          if (mEl.tagName === 'SELECT') { if (!setSelect(mEl, monthNum, monthNames[monthNum - 1])) okDob = false; }
          else if (!mEl.value) fillField(mEl, String(monthNum));
        }
        if (dEl) {
          if (dEl.tagName === 'SELECT') { if (!setSelect(dEl, day)) okDob = false; }
          else if (!dEl.value) fillField(dEl, String(day));
        }
        if (yEl) {
          if (yEl.tagName === 'SELECT') { if (!setSelect(yEl, year)) okDob = false; }
          else if (!yEl.value) fillField(yEl, String(year));
        }
        return okDob;
      }
    } catch (e) {}
    return false;
  }

  function allStepFieldsFilled(step) {
    // Only the fields we know about for this step, and only visible ones.
    try {
      if (step === 'email') { var e = findEmail(); return e && !!e.value; }
      if (step === 'password') { var p = findPassword(); return p && !!p.value; }
      if (step === 'name') {
        var f = findFirst(), l = findLast();
        if (f && !f.value) return false;
        if (l && !l.value) return false;
        return !!(f || l);
      }
      if (step === 'dob') {
        var m = findMonth(), d = findDay(), y = findYear(), dt = findDateInput();
        if (dt) return !!dt.value;
        if (m && m.value === '') return false;
        if (d && d.value === '') return false;
        if (y && y.value === '') return false;
        return !!(m || d || y);
      }
    } catch (e) {}
    return false;
  }

  // ---------- main poll ----------

  function tick() {
    if (!fillData) { stopPolling(); return; }
    try {
      var step = detectStep();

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
          var emailEl = findEmail();
          var taken = emailEl ? findTakenError(emailEl) : null;
          if (taken) {
            setStatus('username taken: ' + taken);
            reportStatus('email', 'username taken: ' + taken);
            if (usernameAttempts < MAX_USERNAME_ATTEMPTS) {
              tryUsernameVariant(emailEl);
              return;
            }
            // Out of attempts — pause for the user.
            stopPolling();
            setStatus(t('pausedStatus'));
            reportStatus('paused', 'username taken');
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
        }
      }

      // CAPTCHA / phone / OTP: pause, never auto-advance.
      var challengeKind = challengePresent();
      if (challengeKind) {
        stopPolling();
        setStatus(t('pausedStatus'));
        reportStatus('paused', challengeKind);
        showBanner(t('bannerTitle'), true);
        return;
      }

      // Fill the current step, then auto-click Next when it is complete.
      if (step !== lastStep) { lastStep = step; reportStatus(step, ''); }
      var filled = fillStep(step);
      if (filled && allStepFieldsFilled(step)) {
        if (step === 'email') waitingForTakenCheck = true;
        clickNext();
      }
    } catch (e) {
      // Never crash the page.
      log('tick error', e && e.message);
    }
  }

  function startPolling() {
    try {
      if (polling) return;
      polling = true;
      lastStep = '';
      tick(); // run right after load
      pollTimer = setInterval(tick, POLL_MS);
    } catch (e) {}
  }

  function stopPolling() {
    try {
      polling = false;
      if (pollTimer) { clearInterval(pollTimer); pollTimer = null; }
    } catch (e) {}
  }

  // ---------- session start ----------

  function startSession(data) {
    try {
      if (!data) return;
      if (HOSTS.indexOf(window.location.hostname) === -1) return;
      fillData = data;
      lang = (data.lang && STRINGS[data.lang]) ? data.lang : 'en';
      usernameAttempts = 0;
      usernameBase = sanitizeBase(data.username || data.email || '');
      waitingForTakenCheck = false;
      hideBanner();
      log('fill session started for', data.originalEmail || data.email);
      startPolling();
    } catch (e) {}
  }

  function init() {
    try {
      if (HOSTS.indexOf(window.location.hostname) === -1) return;
      try {
        chrome.storage.local.get('pendingFill', function (res) {
          try {
            if (res && res.pendingFill) startSession(res.pendingFill);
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
