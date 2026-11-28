# Outlook Account Manager — Auto-fill (Edge / Chrome, MV3)

Fills Microsoft signup/login pages in the **external** browser (Edge or
Chrome) from the Outlook Account Manager desktop app — the same auto-fill
the app's built-in browser already does.

**CAPTCHA / phone / OTP are always done by the user.** The extension pauses
at any verification step and shows an amber banner — fill the challenge
yourself, then press **Resume**.

Firefox is **NOT** supported in 0.05.

## Install

1. **Register the native host** (one time, on Windows):
   - In the app: **Browser Options → Register Extension Host**, or
   - Run the host exe directly: `OutlookAccountManager.NativeHost.exe --register`
   - The extension ID is **stable** (v0.05): the extension's `manifest.json`
     carries a public key, so Chrome always gives it the same ID
     (`olehidhfohbflniiddcfibgjmebaikpn`). One click registers — there is
     no "copy the ID and register again" step any more.
2. **Load the extension:**
   - Chrome: open `chrome://extensions` → **Developer mode ON** → **Load unpacked** → select this `extension` folder.
   - Edge: open `edge://extensions` → same steps.
3. **Use it:** open a signup/login page from the app (Browser Options →
   external browser). The extension attaches automatically and fills the
   current step, clicks Next, and moves on. If a username is already taken,
   it tries up to 5 variants automatically (e.g. `oliver.taylor247`) and
   reports the accepted one back to the app.

## Status popup (v0.05)

Click the extension icon in the browser toolbar to see the live status:

- **Host: Connected / Not connected** — whether the native host
  (the app's bridge) is actually reachable, plus the error when it is not.
  The toolbar badge shows ✓ (green) when connected, ! (red) when not.
- **Fill session** — which account's fill data is waiting (if any).
- **Last fill** — the last step the content script reached
  (Step 1/4 email … Step 4/4 date of birth, Done, or Paused with the
  reason: CAPTCHA / phone / OTP / username taken).
- **Reconnect host** — re-establishes the native-messaging connection
  without reloading the extension.

If the page was already open when the extension was installed, **reload
the Microsoft page once** — content scripts only attach on navigation.

## Uninstall

- Remove the extension from `chrome://extensions` / `edge://extensions`.
- Run `OutlookAccountManager.NativeHost.exe --unregister` (removes the
  manifest + registry keys).

## How it works

- `background.js` (service worker) opens a native-messaging port to the
  host `com.outlookaccountmanager.host` and asks for pending fill data.
  It pings the host (`{"type":"ping"}` → `{"type":"pong"}`) after
  connecting, so the popup/badge show a real handshake, not a guess.
  The host protocol is Chrome native messaging framing: every message is
  a 4-byte little-endian length prefix + UTF-8 JSON, both directions.
- `content.js` runs on `login.live.com`, `signup.live.com`,
  `outlook.live.com`, `login.microsoftonline.com` only. It polls every 2s
  while a fill session is active, detects the current step from the visible
  fields, fills only that step, and clicks Next. A step advancing is never
  treated as a failure — only an error message shown by the page counts.
  **Signup vs login:** on `signup.live.com` the username field takes the
  username ONLY (the page appends @outlook.com); on login pages the full
  email is filled. (v0.05 fix — the old script always filled the full
  email, so the signup step never filled.)
- Fill data (email, username, password, names, DOB, recovery email) comes
  from the app only, is kept in `chrome.storage.local` for the session,
  and is cleared when the flow finishes. Passwords are never written to
  disk by the extension.
- The banner / Resume text follows the app's language (English, Roman
  Urdu, Bengali, Spanish) via the `lang` field in the fill data.
