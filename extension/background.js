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
  var RECONNECT_MS = 5000;
  var MAX_QUIET_RETRIES = 5;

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
