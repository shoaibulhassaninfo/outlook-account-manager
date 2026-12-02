// Outlook Account Manager — Auto-fill background service worker (MV3)
// Bridges the desktop app (native messaging host) and the content script.
// If the native host is not registered, the extension still loads —
// errors are only logged to the console, never thrown.
//
// v0.17 (Task 1): per-entry FIFO fill queue. The host no longer hands
// out ONE shared pending-fill file: each getFill claims the oldest
// UNCLAIMED queued fill (claimId), so a slow browser still gets its
// OWN entry's data instead of the next entry's (or none). The claim
// survives a service-worker restart (stored with the fill, reclaimed
// by claimId on reconnect) and is only released by fillDone. A second
// claim while one is held is ignored — one worker, one live fill.
(function () {
  'use strict';

  var HOST_NAME = 'com.outlookaccountmanager.host';
  var HOSTS = ['login.live.com', 'signup.live.com', 'outlook.live.com', 'login.microsoftonline.com'];
  // v0.25 (Item 10, extension path): the 2FA wizard lives on the
  // account hosts, NOT the signup hosts — the wizard tab is found
  // and navigated here, never mixed with the signup fill tabs.
  var TWOFACTOR_HOSTS = ['account.microsoft.com', 'account.live.com'];
  var RECONNECT_MS = 5000;
  var MAX_QUIET_RETRIES = 5;
  // v0.25 (Item 10, extension path): retry the TOTP code ask while
  // the app has not answered yet (the app writes the code file when
  // its 2 s poll sees the request) — 12 tries x 5 s ≈ 60 s, then the
  // content script's own 10 s re-ask takes over.
  var TWOFACTOR_CODE_RETRY_MS = 5000;
  var TWOFACTOR_CODE_MAX_RETRIES = 12;

  var port = null;
  var retries = 0;
  var reconnectTimer = null;

  // Visible status (v0.05): the toolbar popup + badge show whether the
  // native host is actually connected and what the last fill did — the
  // user is never left guessing why a fill did not happen.
  var hostConnected = false;
  var hostError = '';
  var lastPongAt = 0;
  var lastFill = null; // {step, error, url, at}
  // v0.17 (Task 1): the claimId of the fill this worker currently
  // holds ('' = none). A worker restart reclaims the same fill by
  // claimId instead of claiming the NEXT queued entry.
  var currentClaimId = '';
  var claimInFlight = false;
  // v0.25 (Item 10, extension path): the live 2FA wizard —
  // {email, url, tabId}. One wizard at a time (the app queues them
  // one at a time, like the built-in windows).
  var twoFactorSession = null;
  // Tab that asked for the 2FA request (its reply goes there first).
  var pendingTwoFactorTabId = null;
  // TOTP code ask in flight: the content script wants a code and the
  // host has not served one yet — retry getTwoFactorCode until the
  // app writes the code file, or the retries run out.
  var twoFactorCodeWanted = false;
  var twoFactorCodeRetries = 0;
  var twoFactorCodeTimer = null;
  // v0.41 (Item F): close-tab poll — after the wizard finishes, the
  // tab stays open on Outlook until the user clicks Close in the
  // app's finish-confirm dialog. The poll asks the host every 5 s
  // for that close request (served once); the timer stops when the
  // session ends.
  var twoFactorCloseTimer = null;

  // v0.27 (Item 4): proxy auth — the saved proxy password (Windows
  // Credential Manager) answers the browser's proxy login, so the
  // "Sign in to access this site" dialog never appears on external
  // Chrome/Edge/Firefox. The challenge fires per request; each waits
  // at most 10 s for the host's reply, then lets the browser prompt
  // (cancel:false) — never hangs a request. Credentials travel the
  // native-messaging pipe only: never logged, never stored, never
  // sent anywhere else. Loop guard: a bad saved password makes the
  // browser re-challenge — after 2 credential answers for the same
  // proxy within 5 minutes, fall back to the dialog instead of
  // re-supplying the same bad password forever.
  var pendingProxyAuth = {}; // requestId -> { callback, timer, details }
  var proxyAuthAttempts = {}; // "host:port" -> { count, at }
  var PROXY_AUTH_TIMEOUT_MS = 10000;
  var PROXY_AUTH_MAX_TRIES = 2;
  var PROXY_AUTH_WINDOW_MS = 5 * 60 * 1000;

  function proxyAuthKey(details) {
    try {
      var c = details.challenger || {};
      return (c.host || '') + ':' + (c.port || '');
    } catch (e) { return ''; }
  }

  function proxyAuthAllowed(details) {
    try {
      var key = proxyAuthKey(details);
      if (!key || key === ':') return true;
      var rec = proxyAuthAttempts[key];
      var now = Date.now();
      if (!rec || now - rec.at > PROXY_AUTH_WINDOW_MS) {
        proxyAuthAttempts[key] = { count: 0, at: now };
        return true;
      }
      return rec.count < PROXY_AUTH_MAX_TRIES;
    } catch (e) { return true; }
  }

  function proxyAuthNoteAnswered(details) {
    try {
      var key = proxyAuthKey(details);
      if (!key || key === ':') return;
      var rec = proxyAuthAttempts[key] || { count: 0, at: Date.now() };
      rec.count++;
      proxyAuthAttempts[key] = rec;
    } catch (e) {}
  }

  function answerProxyAuth(details, callback) {
    // Exactly one callback, on every path — the request waits on it.
    var done = false;
    function once(res) {
      if (done) return;
      done = true;
      try { callback(res); } catch (e) {}
    }
    try {
      // A website's own login prompt (401) is NEVER answered with
      // the proxy password — proxy challenges (407, isProxy) only.
      if (!details || !details.isProxy) { once({ cancel: false }); return; }
      if (!proxyAuthAllowed(details)) { once({ cancel: false }); return; }
      if (!port) { once({ cancel: false }); return; }
      var requestId = details.requestId;
      var timer = setTimeout(function () {
        try {
          if (pendingProxyAuth[requestId]) {
            delete pendingProxyAuth[requestId];
            once({ cancel: false });
          }
        } catch (e) {}
      }, PROXY_AUTH_TIMEOUT_MS);
      pendingProxyAuth[requestId] = { callback: once, timer: timer, details: details };
      try {
        port.postMessage({
          type: 'getProxyCredentials',
          requestId: requestId,
          host: (details.challenger && details.challenger.host) || ''
        });
      } catch (e) {
        try { clearTimeout(timer); } catch (e2) {}
        delete pendingProxyAuth[requestId];
        once({ cancel: false });
      }
    } catch (e) { once({ cancel: false }); }
  }

  // Top-level registration (MV3): the service worker can be woken
  // by a challenge, so the listener must exist at load, not inside a
  // later callback. asyncBlocking hands the listener a callback as
  // its second argument (Chrome does NOT accept a Promise return
  // here); Firefox accepts the same form. Filter = the Microsoft
  // hosts the extension already has permission for — the proxy
  // challenge fires on requests TO those hosts during signup.
  try {
    if (chrome.webRequest && chrome.webRequest.onAuthRequired) {
      chrome.webRequest.onAuthRequired.addListener(
        function (details, asyncCallback) { answerProxyAuth(details, asyncCallback); },
        { urls: [
          'https://login.live.com/*',
          'https://signup.live.com/*',
          'https://outlook.live.com/*',
          'https://login.microsoftonline.com/*',
          'https://account.microsoft.com/*',
          'https://account.live.com/*'
        ] },
        ['asyncBlocking']
      );
    }
  } catch (e) {}

  function setBadge() {
    try {
      var ok = hostConnected;
      chrome.action.setBadgeText({ text: ok ? '✓' : '!' });
      chrome.action.setBadgeBackgroundColor({ color: ok ? '#16A34A' : '#D13438' });
    } catch (e) {}
  }

  function setHostState(connected, error) {
    hostConnected = connected;
    hostError = error || '';
    setBadge();
  }

  function pingHost() {
    try {
      if (port) port.postMessage({ type: 'ping' });
    } catch (e) {}
  }

  function log() {
    try { console.log.apply(console, ['[OAM background]'].concat(Array.prototype.slice.call(arguments))); } catch (e) {}
  }

  function matchesHost(url) {
    try {
      var h = new URL(url).hostname;
      return HOSTS.indexOf(h) !== -1;
    } catch (e) { return false; }
  }

  function matchesTwoFactorHost(url) {
    try {
      var h = new URL(url).hostname;
      return TWOFACTOR_HOSTS.indexOf(h) !== -1;
    } catch (e) { return false; }
  }

  // v0.25 (Item 10, extension path): deliver the 2FA request to the
  // wizard tab. A known tab gets it directly; otherwise the first
  // account-host tab is used. The tab is NAVIGATED to the wizard URL
  // when it is not already there — the creation tab sits on the
  // account home page after FillFinished, and the wizard must open
  // in THAT session (same cookies), never a fresh tab.
  function forwardTwoFactorToTabs(data, tabId) {
    try {
      if (tabId !== undefined && tabId !== null) {
        try {
          chrome.tabs.get(tabId, function (tab) {
            try {
              if (!tab) return;
              if (tab.url && data.url && tab.url !== data.url) {
                try { chrome.tabs.update(tabId, { url: data.url }); } catch (e) {}
              }
              chrome.tabs.sendMessage(tabId, { type: 'twoFactor', email: data.email || '', url: data.url || '' }, function () {
                try { void chrome.runtime.lastError; } catch (e) {}
              });
            } catch (e) {}
          });
        } catch (e) {}
        return;
      }
      chrome.tabs.query({}, function (tabs) {
        try {
          var list = tabs || [];
          for (var i = 0; i < list.length; i++) {
            var tab = list[i];
            if (tab && tab.id !== undefined && tab.url && matchesTwoFactorHost(tab.url)) {
              if (data.url && tab.url !== data.url) {
                try { chrome.tabs.update(tab.id, { url: data.url }); } catch (e) {}
              }
              chrome.tabs.sendMessage(tab.id, { type: 'twoFactor', email: data.email || '', url: data.url || '' }, function () {
                try { void chrome.runtime.lastError; } catch (e) {}
              });
              return;
            }
          }
        } catch (e) {}
      });
    } catch (e) {}
  }

  // v0.25 (Item 10, extension path): deliver a TOTP code to the
  // wizard tab. Retried (see scheduleTwoFactorCodeRetry) while the
  // app has not answered the code request yet.
  function forwardTwoFactorCodeToTab(code) {
    try {
      var tabId = twoFactorSession ? twoFactorSession.tabId : null;
      if (tabId === undefined || tabId === null) return;
      chrome.tabs.sendMessage(tabId, { type: 'twoFactorCode', code: code || '' }, function () {
        try { void chrome.runtime.lastError; } catch (e) {}
      });
    } catch (e) {}
  }

  function scheduleTwoFactorCodeRetry() {
    try {
      if (!twoFactorCodeWanted) return;
      if (twoFactorCodeRetries >= TWOFACTOR_CODE_MAX_RETRIES) {
        twoFactorCodeWanted = false;
        twoFactorCodeRetries = 0;
        log('twoFactor code retries exhausted — content script re-asks');
        return;
      }
      if (twoFactorCodeTimer) return;
      twoFactorCodeRetries++;
      twoFactorCodeTimer = setTimeout(function () {
        twoFactorCodeTimer = null;
        try { if (port) port.postMessage({ type: 'getTwoFactorCode' }); } catch (e) {}
      }, TWOFACTOR_CODE_RETRY_MS);
    } catch (e) {}
  }

  function stopTwoFactorCodeRetry() {
    try {
      twoFactorCodeWanted = false;
      twoFactorCodeRetries = 0;
      if (twoFactorCodeTimer) { clearTimeout(twoFactorCodeTimer); twoFactorCodeTimer = null; }
    } catch (e) {}
  }

  // v0.41 (Item F): close-tab poll — after the wizard finishes, the
  // tab stays open on Outlook until the user clicks Close in the
  // app's finish-confirm dialog. The app writes the close request
  // file; this poll asks the host for it every 5 s (served once).
  // Stops when the session ends (tab closed, or a new wizard).
  function startTwoFactorClosePoll() {
    try {
      if (twoFactorCloseTimer) return;
      twoFactorCloseTimer = setInterval(function () {
        try {
          if (!twoFactorSession) { stopTwoFactorClosePoll(); return; }
          if (port) port.postMessage({ type: 'getTwoFactorCloseTab' });
        } catch (e) {}
      }, 5000);
    } catch (e) {}
  }

  function stopTwoFactorClosePoll() {
    try { if (twoFactorCloseTimer) { clearInterval(twoFactorCloseTimer); twoFactorCloseTimer = null; } } catch (e) {}
  }

  function forwardFillToTabs(data) {
    try {
      chrome.tabs.query({}, function (tabs) {
        try {
          (tabs || []).forEach(function (tab) {
            try {
              if (tab && tab.id !== undefined && tab.url && matchesHost(tab.url)) {
                chrome.tabs.sendMessage(tab.id, { type: 'fill', data: data }, function () {
                  // Ignore errors: tabs without the content script loaded.
                  try { void chrome.runtime.lastError; } catch (e) {}
                });
              }
            } catch (e) {}
          });
        } catch (e) {}
      });
    } catch (e) {}
  }

  function onHostMessage(msg) {
    try {
      if (!msg || typeof msg !== 'object') return;
      // Any message proves the host is alive.
      setHostState(true, '');
      if (msg.type === 'pong') {
        lastPongAt = Date.now();
        return;
      }
      if (msg.type === 'proxyCredentials') {
        // v0.27 (Item 4): the host served the saved proxy login for
        // a pending auth challenge (or null — none saved / not
        // Windows). Answer the waiting request; the credentials are
        // used once and dropped — never logged, never stored.
        try {
          var pending = msg.requestId && pendingProxyAuth[msg.requestId];
          if (pending) {
            delete pendingProxyAuth[msg.requestId];
            try { clearTimeout(pending.timer); } catch (e) {}
            if (msg.username && msg.password) {
              proxyAuthNoteAnswered(pending.details);
              pending.callback({ authCredentials: { username: msg.username, password: msg.password } });
            } else {
              pending.callback({ cancel: false });
            }
          }
        } catch (e) {}
        return;
      }
      if (msg.type === 'twoFactor') {
        // v0.25 (Item 10, extension path): the host served the 2FA
        // request the app wrote (or null — no wizard queued). A
        // request starts the wizard in the tab that asked for it
        // (or the first account-host tab); null just clears the
        // pending ask — the content script re-asks on its own
        // cadence until a request appears.
        if (msg.data) {
          log('two-factor request received from host for', msg.data.email || '');
          twoFactorSession = { email: msg.data.email || '', url: msg.data.url || '', tabId: pendingTwoFactorTabId };
          forwardTwoFactorToTabs(msg.data, pendingTwoFactorTabId);
        }
        pendingTwoFactorTabId = null;
        return;
      }
      if (msg.type === 'twoFactorCode') {
        // v0.25 (Item 10, extension path): the host served the TOTP
        // code the app wrote (or null — not answered yet). A code
        // goes straight to the wizard tab and stops the retries; a
        // null keeps retrying until the app answers or the retries
        // run out (the content script then re-asks).
        if (msg.code) {
          log('two-factor code received from host');
          stopTwoFactorCodeRetry();
          forwardTwoFactorCodeToTab(msg.code);
        } else {
          scheduleTwoFactorCodeRetry();
        }
        return;
      }
      if (msg.type === 'twoFactorCloseTab') {
        // v0.41 (Item F): the host served the app's close request
        // (or null — the user has not clicked Close yet). A request
        // closes ONLY the recorded wizard tab, then the session ends.
        if (msg.data && msg.data.email) {
          var closeTabId = twoFactorSession ? twoFactorSession.tabId : null;
          stopTwoFactorClosePoll();
          stopTwoFactorCodeRetry();
          twoFactorSession = null;
          if (closeTabId !== undefined && closeTabId !== null) { try { chrome.tabs.remove(closeTabId); } catch (e) {} }
        }
        return;
      }
      if (msg.type === 'fill' && msg.data) {
        log('fill data received from host');
        // v0.17 (Task 1): one worker holds ONE claim. A fill with a
        // different claimId while one is held is a duplicate claim
        // (two getFill calls racing) — ignore it, never overwrite
        // the live session's data with another entry's fill.
        if (msg.data.claimId) {
          if (currentClaimId && currentClaimId !== msg.data.claimId) {
            log('ignoring second fill claim', msg.data.claimId, '(holding', currentClaimId + ')');
            return;
          }
          currentClaimId = msg.data.claimId;
        }
        claimInFlight = false;
        // Language follows the app: the pending-fill JSON carries lang
        // ("en"/"ur"/"bn"/"es"); default "en" if absent. It travels with
        // the fill data to the content script, which translates its few
        // user-visible strings from it.
        if (!msg.data.lang) msg.data.lang = 'en';
        try {
          chrome.storage.local.set({ pendingFill: msg.data }, function () {
            try { void chrome.runtime.lastError; } catch (e) {}
          });
        } catch (e) {}
        forwardFillToTabs(msg.data);
      }
    } catch (e) {}
  }

  function connectNative() {
    try {
      if (port) return;
      port = chrome.runtime.connectNative(HOST_NAME);
      retries = 0;
      log('native host connected');
      port.onMessage.addListener(onHostMessage);
      port.onDisconnect.addListener(function () {
        try {
          var err = chrome.runtime.lastError;
          if (err) {
            log('native host disconnected:', err.message);
            setHostState(false, err.message);
          } else {
            log('native host disconnected');
            setHostState(false, 'Host disconnected');
          }
        } catch (e) {
          setHostState(false, 'Host disconnected');
        }
        port = null;
        claimInFlight = false;
        scheduleReconnect();
      });
      // Handshake: the host answers {type:'pong'} — if no pong ever
      // arrives, the popup shows "Connected, no answer" instead of a
      // false green. The getFill below also proves the host is alive.
      try { port.postMessage({ type: 'ping' }); } catch (e) {}
      // v0.18 (Item 2): identify the LIVE extension to the app — the
      // host writes extension-version.json and the app shows the
      // version actually running in the browser (a manually installed
      // .xpi never auto-updates, so a stale 0.16 extension otherwise
      // stays invisible). Firefox exposes the `browser` namespace;
      // Chromium does not.
      try {
        var kind = (typeof browser !== 'undefined' && browser.runtime) ? 'Firefox' : 'Chromium';
        port.postMessage({ type: 'hello', version: chrome.runtime.getManifest().version, browser: kind });
      } catch (e) {}
      // v0.17 (Task 1): reclaim the fill this worker already holds
      // (service-worker restart) instead of claiming the NEXT queued
      // entry; a fresh worker claims the oldest unclaimed fill.
      try {
        chrome.storage.local.get('pendingFill', function (res) {
          try {
            if (!port) return;
            var pending = res && res.pendingFill;
            if (pending && pending.claimId) {
              currentClaimId = pending.claimId;
              port.postMessage({ type: 'getFill', claimId: pending.claimId });
            } else {
              claimInFlight = true;
              port.postMessage({ type: 'getFill' });
            }
          } catch (e) {}
        });
      } catch (e) {}
    } catch (e) {
      // Host not registered / native messaging unavailable — extension
      // still works (loads, content script idle). Log only.
      log('native host unavailable:', e && e.message);
      setHostState(false, (e && e.message) || 'Host not registered');
      port = null;
      scheduleReconnect();
    }
  }

  function scheduleReconnect() {
    try {
      if (reconnectTimer) return;
      if (retries >= MAX_QUIET_RETRIES) {
        log('native host reconnects exhausted — will retry on next browser start / extension reload');
        return;
      }
      retries++;
      reconnectTimer = setTimeout(function () {
        reconnectTimer = null;
        connectNative();
      }, RECONNECT_MS);
    } catch (e) {}
  }

  // Messages from the content script and the popup.
  try {
    chrome.runtime.onMessage.addListener(function (msg, sender, sendResponse) {
      try {
        if (!msg || typeof msg !== 'object') return false;
        if (msg.type === 'fillStatus') {
          // Last fill step / error for the popup (content script only
          // sends when something changes).
          lastFill = { step: msg.step || '', error: msg.error || '', url: msg.url || '', at: Date.now() };
          // v0.40 (routing watchdog): forward the liveness signal to
          // the native host, which writes fill-status.json — the
          // app's ONLY proof the extension is alive in the browser.
          // Without this the app cannot tell an installed extension
          // from a missing one, and an Extension-method launch with
          // no extension stalls silently forever.
          if (port) {
            try { port.postMessage({ type: 'fillStatus', originalEmail: msg.originalEmail || '', step: msg.step || '', error: msg.error || '', url: msg.url || '' }); } catch (e) {}
          }
          try { sendResponse({ ok: true }); } catch (e) {}
          return false;
        }
        if (msg.type === 'getStatus') {
          // Popup: host state + last fill + whether a fill session is
          // waiting. Async (reads storage), so return true.
          try {
            chrome.storage.local.get('pendingFill', function (res) {
              try {
                var pending = res && res.pendingFill;
                sendResponse({
                  ok: true,
                  hostConnected: hostConnected,
                  hostError: hostError,
                  lastPongAt: lastPongAt,
                  lastFill: lastFill,
                  hasPendingFill: !!pending,
                  pendingEmail: pending ? (pending.originalEmail || pending.email || '') : ''
                });
              } catch (e) { try { sendResponse({ ok: false }); } catch (e2) {} }
            });
          } catch (e) { try { sendResponse({ ok: false }); } catch (e2) {} }
          // If the host is down, try to bring it back while the popup
          // is open — the next popup open shows the fresh state.
          if (!port) { try { retries = 0; connectNative(); } catch (e) {} }
          return true;
        }
        if (msg.type === 'reconnect') {
          // Popup "Reconnect" button: fresh attempt, retries reset.
          retries = 0;
          try { if (port) { try { port.disconnect(); } catch (e) {} port = null; } } catch (e) {}
          try { connectNative(); } catch (e) {}
          try { sendResponse({ ok: true }); } catch (e) {}
          return false;
        }
        if (msg.type === 'requestFill') {
          // v0.17 (Task 1): a content script loaded with no stored
          // fill (worker already connected) asks for the next queued
          // fill. A stored fill is forwarded as-is; otherwise one
          // getFill claims the oldest unclaimed entry — a second
          // request while the claim is in flight waits for the
          // broadcast instead of claiming another entry.
          try {
            chrome.storage.local.get('pendingFill', function (res) {
              try {
                var pending = res && res.pendingFill;
                if (pending) { forwardFillToTabs(pending); return; }
                if (port && !claimInFlight) {
                  claimInFlight = true;
                  port.postMessage({ type: 'getFill' });
                }
              } catch (e) {}
            });
          } catch (e) {}
          try { sendResponse({ ok: true }); } catch (e) {}
          return false;
        }
        if (msg.type === 'dobFailed') {
          // v0.17 (Task 1): the DOB would not fill — report the
          // reason to the app (dob-failed.json marker, like the
          // challenge marker) and show it in the popup status.
          lastFill = { step: 'dob', error: msg.reason || '', url: '', at: Date.now() };
          if (port) {
            try { port.postMessage({ type: 'dobFailed', originalEmail: msg.originalEmail || '', reason: msg.reason || '' }); } catch (e) {}
          }
          try { sendResponse({ ok: true }); } catch (e) {}
          return false;
        }
        if (msg.type === 'dobTyped') {
          // v0.50 (Item 10 — MANUAL DOB): the user typed the DOB on
          // the page (the engine never fills it) — report it to the
          // app (dob-typed.json marker, like the dobFailed marker)
          // so the account record holds the DOB he typed, never a
          // silent random one.
          if (port) {
            try { port.postMessage({ type: 'dobTyped', originalEmail: msg.originalEmail || '', dob: msg.dob || '' }); } catch (e) {}
          }
          try { sendResponse({ ok: true }); } catch (e) {}
          return false;
        }
        if (msg.type === 'writeFailed') {
          // v0.29 (Item 7): a main text field (email, password,
          // first/last name, recovery email) would not fill in 3
          // verify+retry attempts — report the reason to the app
          // (write-failed.json marker, like the dobFailed marker)
          // and show it in the popup status.
          lastFill = { step: 'write', error: msg.reason || '', url: '', at: Date.now() };
          if (port) {
            try { port.postMessage({ type: 'writeFailed', originalEmail: msg.originalEmail || '', reason: msg.reason || '' }); } catch (e) {}
          }
          try { sendResponse({ ok: true }); } catch (e) {}
          return false;
        }
        if (msg.type === 'requestTwoFactor') {
          // v0.25 (Item 10, extension path): a content script on an
          // account host wants the queued 2FA request. Remember the
          // asking tab (the host reply goes there); if a session is
          // already live for this tab, re-forward it at once instead
          // of asking the host again.
          try {
            var askTabId = (sender && sender.tab && sender.tab.id !== undefined) ? sender.tab.id : null;
            if (twoFactorSession && twoFactorSession.email && askTabId !== null && twoFactorSession.tabId === askTabId) {
              forwardTwoFactorToTabs({ email: twoFactorSession.email, url: twoFactorSession.url }, askTabId);
            } else {
              pendingTwoFactorTabId = askTabId;
              if (port) { try { port.postMessage({ type: 'getTwoFactor' }); } catch (e) {} }
            }
          } catch (e) {}
          try { sendResponse({ ok: true }); } catch (e) {}
          return false;
        }
        if (msg.type === 'twoFactorKey') {
          // v0.25 (Item 10, extension path): the wizard showed its
          // manual secret key — report it to the app
          // (two-factor-key.json marker, like the challenge marker).
          // Sender-tab tracking: this tab IS the wizard tab.
          try {
            if (sender && sender.tab && sender.tab.id !== undefined) {
              if (!twoFactorSession) twoFactorSession = { email: msg.originalEmail || '', url: '', tabId: sender.tab.id };
              else twoFactorSession.tabId = sender.tab.id;
            }
          } catch (e) {}
          if (port) {
            try { port.postMessage({ type: 'twoFactorKey', email: msg.originalEmail || '', key: msg.key || '' }); } catch (e) {}
          }
          try { sendResponse({ ok: true }); } catch (e) {}
          return false;
        }
        if (msg.type === 'twoFactorRecoveryCode') {
          // v0.25 (Item 10, extension path): the wizard showed its
          // recovery code — report it to the app (marker, saved
          // under its own Credential Manager target).
          try {
            if (sender && sender.tab && sender.tab.id !== undefined) {
              if (!twoFactorSession) twoFactorSession = { email: msg.originalEmail || '', url: '', tabId: sender.tab.id };
              else twoFactorSession.tabId = sender.tab.id;
            }
          } catch (e) {}
          if (port) {
            try { port.postMessage({ type: 'twoFactorRecoveryCode', email: msg.originalEmail || '', code: msg.code || '' }); } catch (e) {}
          }
          try { sendResponse({ ok: true }); } catch (e) {}
          return false;
        }
        if (msg.type === 'twoFactorDone') {
          // v0.41 (Items F + H): the wizard finished — report it and
          // NOTHING else. The old code closed the wizard tab here
          // (silent auto-close); that is BANNED now. The tab stays
          // open on Outlook (content.js navigates it there) until
          // the user clicks Close in the app's finish-confirm
          // dialog, which arrives via the close-tab poll
          // (getTwoFactorCloseTab) below.
          if (port) {
            try { port.postMessage({ type: 'twoFactorDone', email: msg.originalEmail || '' }); } catch (e) {}
          }
          // v0.41 (Item F): the tab stays open on Outlook — start
          // polling the host for the user's close request (the
          // finish-confirm dialog's Close button).
          try { startTwoFactorClosePoll(); } catch (e) {}
          try { sendResponse({ ok: true }); } catch (e) {}
          return false;
        }
        if (msg.type === 'requestTwoFactorCode') {
          // v0.25 (Item 10, extension path): the wizard is on its
          // verify-code step — ask the host for the TOTP code the
          // app writes (getTwoFactorCode, retried while the app has
          // not answered). Sender-tab tracking: the code goes back
          // to THIS tab.
          try {
            if (sender && sender.tab && sender.tab.id !== undefined) {
              if (!twoFactorSession) twoFactorSession = { email: msg.originalEmail || '', url: '', tabId: sender.tab.id };
              else twoFactorSession.tabId = sender.tab.id;
            }
            twoFactorCodeWanted = true;
            twoFactorCodeRetries = 0;
            if (port) { try { port.postMessage({ type: 'getTwoFactorCode' }); } catch (e) {} }
          } catch (e) {}
          try { sendResponse({ ok: true }); } catch (e) {}
          return false;
        }
        if (msg.type === 'usernameAccepted') {
          // Forward to the native host so the app can update the record.
          if (port) {
            try { port.postMessage({ type: 'usernameAccepted', originalEmail: msg.originalEmail || '', username: msg.username || '' }); } catch (e) {}
          }
        } else if (msg.type === 'creationBlocked') {
          // v0.08: a Microsoft creation block is REPORTED to the app (the
          // app records created / blocked + page error), never bypassed.
          if (port) {
            try { port.postMessage({ type: 'creationBlocked', originalEmail: msg.originalEmail || '', text: msg.text || '' }); } catch (e) {}
          }
        } else if (msg.type === 'fillChallenge') {
          // v0.16 (Task 3, F5): a pause for a challenge is REPORTED to
          // the app so the header pill shows Paused (the Extension fill
          // method has no FillChallenge event — this marker file is the
          // channel instead, same as creationBlocked / fillDone).
          if (port) {
            try { port.postMessage({ type: 'fillChallenge', originalEmail: msg.originalEmail || '', kind: msg.kind || '' }); } catch (e) {}
          }
        } else if (msg.type === 'fillDone') {
          // v0.17 (Task 1): the claim is released — the next signup
          // in this browser claims the next queued entry.
          currentClaimId = '';
          claimInFlight = false;
          try {
            chrome.storage.local.get('pendingFill', function (res) {
              try {
                var pending = res && res.pendingFill;
                if (pending && (pending.originalEmail || pending.email) === msg.originalEmail) {
                  chrome.storage.local.remove('pendingFill', function () {
                    try { void chrome.runtime.lastError; } catch (e) {}
                  });
                }
              } catch (e) {}
            });
          } catch (e) {}
          if (port) {
            try { port.postMessage({ type: 'fillDone', originalEmail: msg.originalEmail || '' }); } catch (e) {}
          }
        }
      } catch (e) {}
      try { sendResponse({ ok: true }); } catch (e) {}
      return false;
    });
  } catch (e) {}

  // Badge starts red ("!") until the first successful host handshake.
  try { setBadge(); } catch (e) {}

  // Connect on service-worker start.
  try { connectNative(); } catch (e) {}
})();
