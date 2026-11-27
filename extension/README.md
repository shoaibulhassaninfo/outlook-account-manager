# Outlook Account Manager — Auto-fill (Edge / Chrome, MV3)

Fills Microsoft signup/login pages in the **external** browser (Edge or
Chrome) from the Outlook Account Manager desktop app — the same auto-fill
the app's built-in browser already does.

**CAPTCHA / phone / OTP are always done by the user.** The extension pauses
at any verification step and shows an amber banner — fill the challenge
yourself, then press **Resume**.

Firefox is **NOT** supported in 0.04.

## Install

1. **Register the native host** (one time, on Windows):
   - In the app: **Browser Options → Register Extension Host**, or
   - Run the host exe directly: `OutlookAccountManager.NativeHost.exe --register`
   - The host manifest needs the extension's ID (Chrome generates it when
     the extension is loaded). If you register **before** loading the
     extension, run it again with the ID afterwards:
     `OutlookAccountManager.NativeHost.exe --register --extension-id <id from chrome://extensions>`
2. **Load the extension:**
   - Chrome: open `chrome://extensions` → **Developer mode ON** → **Load unpacked** → select this `extension` folder.
   - Edge: open `edge://extensions` → same steps.
   - Copy the extension ID shown on the extensions page if step 1 needs it.
3. **Use it:** open a signup/login page from the app (Browser Options →
   external browser). The extension attaches automatically and fills the
   current step, clicks Next, and moves on. If a username is already taken,
   it tries up to 5 variants automatically (e.g. `oliver.taylor247`) and
   reports the accepted one back to the app.

## Uninstall

- Remove the extension from `chrome://extensions` / `edge://extensions`.
- Run `OutlookAccountManager.NativeHost.exe --unregister` (removes the
  manifest + registry keys).

## How it works

- `background.js` (service worker) opens a native-messaging port to the
  host `com.outlookaccountmanager.host` and asks for pending fill data.
- `content.js` runs on `login.live.com`, `signup.live.com`,
  `outlook.live.com`, `login.microsoftonline.com` only. It polls every 2s
  while a fill session is active, detects the current step from the visible
  fields, fills only that step, and clicks Next. A step advancing is never
  treated as a failure — only an error message shown by the page counts.
- Fill data (email, username, password, names, DOB, recovery email) comes
  from the app only, is kept in `chrome.storage.local` for the session,
  and is cleared when the flow finishes. Passwords are never written to
  disk by the extension.
- The banner / Resume text follows the app's language (English, Roman
  Urdu, Bengali, Spanish) via the `lang` field in the fill data.
