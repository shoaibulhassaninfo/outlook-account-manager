// Outlook Account Manager — extension status popup (v0.05).
// Asks the background worker for host + fill state and shows it, so the
// user can see WHY a fill did not happen instead of guessing.
(function () {
  'use strict';

  var STEP_NAMES = {
    email: 'Step 1/6 — Email / username',
    password: 'Step 2/6 — Password',
    name: 'Step 3/6 — First / last name',
    country: 'Step 4/6 — Country / region',
    dob: 'Step 5/6 — Date of birth',
    recovery: 'Step 6/6 — Recovery email',
    done: 'Done — mailbox reached',
    blocked: 'Blocked — Microsoft refused this signup',
    paused: 'Paused',
    unknown: 'Waiting for a step…'
  };

  function el(id) { return document.getElementById(id); }

  function timeAgo(ts) {
    if (!ts) return '';
    var s = Math.max(0, Math.round((Date.now() - ts) / 1000));
    if (s < 5) return 'just now';
    if (s < 60) return s + 's ago';
    return Math.floor(s / 60) + 'm ago';
  }

  function refresh() {
    el('hostPill').textContent = 'Checking…';
    el('hostPill').className = 'pill warn';
    el('hostErrRow').style.display = 'none';
    el('fillSession').textContent = 'Checking…';
    el('lastFill').textContent = 'Checking…';
    el('fillHint').textContent = '';
    try {
      chrome.runtime.sendMessage({ type: 'getStatus' }, function (res) {
        if (!res || !res.ok) {
          el('hostPill').textContent = 'No answer';
          el('hostPill').className = 'pill bad';
          el('hostErr').textContent = 'Background worker did not answer. Reload the extension.';
          el('hostErrRow').style.display = 'flex';
          el('fillSession').textContent = 'Unknown';
          el('lastFill').textContent = 'Unknown';
          return;
        }
        if (res.hostConnected) {
          el('hostPill').textContent = 'Connected';
          el('hostPill').className = 'pill ok';
          if (res.lastPongAt) {
            el('hostErrRow').style.display = 'flex';
            el('hostErr').textContent = '';
            el('hostErr').style.color = '#5B6B84';
            el('hostErr').textContent = 'Host answered ' + timeAgo(res.lastPongAt) + '.';
          }
        } else {
          el('hostPill').textContent = 'Not connected';
          el('hostPill').className = 'pill bad';
          el('hostErrRow').style.display = 'flex';
          el('hostErr').style.color = '#B3261E';
          el('hostErr').textContent = res.hostError || 'Native host not reachable. In the app: Browser Options → Register Extension Host, then press Reconnect.';
        }
        el('fillSession').textContent = res.hasPendingFill
          ? (res.pendingEmail || 'Ready')
          : 'No fill session';
        if (res.lastFill && res.lastFill.step) {
          var txt = STEP_NAMES[res.lastFill.step] || res.lastFill.step;
          if (res.lastFill.error) txt += ' — ' + res.lastFill.error;
          txt += ' (' + timeAgo(res.lastFill.at) + ')';
          el('lastFill').textContent = txt;
        } else {
          el('lastFill').textContent = 'No fill yet';
        }
        if (!res.hasPendingFill) {
          el('fillHint').textContent = 'Open a signup / login page from the app (Built-in or Edge / Chrome) to start a fill session.';
        } else if (!res.hostConnected) {
          el('fillHint').textContent = 'Fill data is waiting, but the host is not connected — press Reconnect.';
        } else {
          el('fillHint').textContent = '';
        }
      });
    } catch (e) {
      el('hostPill').textContent = 'Error';
      el('hostPill').className = 'pill bad';
    }
  }

  document.addEventListener('DOMContentLoaded', function () {
    // v0.07 (Task 2): the version is read from the manifest, never
    // hardcoded — so a stale install is visible at a glance.
    try { el('extVersion').textContent = 'v' + chrome.runtime.getManifest().version; } catch (e) {}
    el('refreshBtn').addEventListener('click', refresh);
    el('reconnectBtn').addEventListener('click', function () {
      try {
        chrome.runtime.sendMessage({ type: 'reconnect' }, function () {
          setTimeout(refresh, 800);
        });
      } catch (e) { refresh(); }
    });
    refresh();
  });
})();
