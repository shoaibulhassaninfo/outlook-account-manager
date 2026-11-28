# Outlook Account Manager — Auto-fill (Edge / Chrome, MV3)

Fills Microsoft signup/login pages in the **external** browser (Edge or
Chrome) from the Outlook Account Manager desktop app — the same auto-fill
the app's built-in browser already does.

**CAPTCHA / phone / OTP are always done by the user.** The extension pauses
at any verification step and shows an amber banner — fill the challenge
yourself, then press **Resume**.

Firefox is supported since 0.06 (MV3 port, `.xpi` ships inside the installer; a permanent install in normal Firefox needs Mozilla (AMO) signing — see `extension/firefox/README-FIREFOX.md`).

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
   it tries up to 5 variants automatically (e.g. `olivertaylor247` — firstname+lastname+digits, no separator) and
   reports the accepted one back to the app.

## Status popup (v0.05)

Click the extension icon in the browser toolbar to see the live status:

- **Host: Connected / Not connected** — whether the native host
  (the app's bridge) is actually reachable, plus the error when it is not.
  The toolbar badge shows ✓ (green) when connected, ! (red) when not.
- **Fill session** — which account's fill data is waiting (if any).
- **Last fill** — the last step the content script reached
  (Step 1/5 email … Step 5/5 date of birth, Done, or Paused with the
  reason: CAPTCHA / phone / OTP / username taken).
- **Reconnect host** — re-establishes the native-messaging connection
  without reloading the extension.

If the page was already open when the extension was installed, **reload
the Microsoft page once** — content scripts only attach on navigation.

## Auto-install (Edge / Chrome, v0.09)

Three ways to get the extension into the browser — the manual route
still works, and the popup now shows its own version (from the
manifest, never hardcoded), so a stale install is visible at a glance.
After an app update, **restart the browser** so it loads the new
extension version (unpacked extensions reload on browser restart).

1. **Policy auto-install (new):** in the app, **Browser Options →
   Install Extension (Auto)** writes the `ExtensionInstallForcelist`
   policy for Chrome + Edge (`<id>;<update manifest URL>`). On browser
   restart the browser fetches `extension-update.xml` from the GitHub
   release and installs the `.crx` it points at. **Honest limit:** a
   self-hosted forcelist is honoured ONLY on managed devices
   (domain-joined / MDM-enrolled / Entra ID / Chrome Enterprise Core);
   on an unmanaged personal PC Chrome/Edge IGNORE it. The real
   auto-install there is the Web Store / Edge Add-ons route (needs the
   user's developer accounts).
2. **One-click open (new):** **Browser Options → Open browser with
   extension** launches Edge/Chrome once with `--load-extension`
   (session-only). The browser must not already be running, or the
   flags are ignored; it shows a developer-mode notice and unloads on
   restart.
3. **Manual (unchanged):** Developer mode ON → Load unpacked → select
   the `extension` folder. Developer Mode cannot be switched on by any
   program — Chrome/Edge do not allow it (security).

The `.crx` + `extension-update.xml` are built by
`scripts/build-crx.ps1` (CRX3, signed with the stable key — the same
private key behind the manifest `"key"`; the key itself is never in
the repo). They must ALSO be uploaded by the release job — that needs
two small workflow edits (repo owner, web UI only; agents must not
touch `.github/workflows/build.yml`):

```yaml
# build job — upload the extension files too (currently only the
# installer exe is uploaded):
      - name: Upload installer artifact
        uses: actions/upload-artifact@v4
        with:
          name: OutlookAccountManager-Setup
          path: |
            out\OutlookAccountManager-Setup-*.exe
            out\OutlookAccountManager-Extension-*.crx
            out\extension-update.xml
          if-no-files-found: error

# release job — publish them (append to the gh release create line):
          gh release create $v --title "Outlook Account Manager v$v" --notes "..." $exe out\SHA256SUMS.txt out\OutlookAccountManager-Extension-$v.crx out\extension-update.xml
```

Until the release contains those two files, the policy does nothing —
the app checks the manifest URL when you press Install and says so.

One more thing the snippet above does not solve: CI has no private
key, so `build-crx.ps1` skips the `.crx` there. Two options: (a) the
repo owner adds the private key as a GitHub Actions secret named
`EXTENSION_PRIVATE_KEY_PEM` and the workflow passes it to `build.ps1`
(the key never appears in logs — it is only read by the signing step);
(b) after the release is created, upload the locally built `.crx` +
`extension-update.xml` by hand (`gh release upload 0.09
out/OutlookAccountManager-Extension-0.09.crx out/extension-update.xml`).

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
- `fill-engine.js` (v0.09) is the SHARED fill engine — the step
  definitions, selectors, custom-dropdown handling and the taken-username
  retry live in ONE place, and both hosts use it: the extension loads it
  before `content.js`, and the built-in browser injects the same file.
  `content.js` runs on `login.live.com`, `signup.live.com`,
  `outlook.live.com`, `login.microsoftonline.com` only. It polls every 2s
  while a fill session is active, asks the engine for the current step,
  fills only that step, and clicks Next. A step advancing is never
  treated as a failure — only an error message shown by the page counts.
  Steps (v0.09): 1/6 email/username → 2/6 password → 3/6 first/last name
  → 4/6 country/region → 5/6 date of birth → 6/6 recovery email ("Help
  protect your account": Add email → fill stored recovery email → Next
  → OTP is entered by the user). Microsoft's DOB fields are
  often custom dropdowns (div/button), not native `<select>` — the engine
  opens the dropdown and picks the option. On `signup.live.com` the engine
  clicks "Get a new email address" first when the page wants a full email,
  then fills the username.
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
