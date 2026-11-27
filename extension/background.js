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
          if (err) log('native host disconnected:', err.message);
          else log('native host disconnected');
        } catch (e) {}
        port = null;
        scheduleReconnect();
      });
      try { port.postMessage({ type: 'getFill' }); } catch (e) {}
    } catch (e) {
      // Host not registered / native messaging unavailable — extension
      // still works (loads, content script idle). Log only.
      log('native host unavailable:', e && e.message);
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

  // Messages from the content script.
  try {
    chrome.runtime.onMessage.addListener(function (msg, sender, sendResponse) {
      try {
        if (!msg || typeof msg !== 'object') return;
        if (msg.type === 'usernameAccepted') {
          // Forward to the native host so the app can update the record.
          if (port) {
            try { port.postMessage({ type: 'usernameAccepted', originalEmail: msg.originalEmail || '', username: msg.username || '' }); } catch (e) {}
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

  // Connect on service-worker start.
  try { connectNative(); } catch (e) {}
})();
