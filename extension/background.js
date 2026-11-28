// Outlook Account Manager — Auto-fill background service worker (MV3)
// Bridges the desktop app (native messaging host) and the content script.
// If the native host is not registered, the extension still loads —
// errors are only logged to the console, never thrown.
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
        scheduleReconnect();
      });
      // Handshake: the host answers {type:'pong'} — if no pong ever
      // arrives, the popup shows "Connected, no answer" instead of a
      // false green. The getFill below also proves the host is alive.
      try { port.postMessage({ type: 'ping' }); } catch (e) {}
      try { port.postMessage({ type: 'getFill' }); } catch (e) {}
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
