# Firefox extension — Outlook Account Manager (v0.06)

The Firefox port is the same MV3 extension as Chrome/Edge, with a Firefox
manifest (`manifest.firefox.json`): a stable Gecko ID
(`outlook-am@shoaibazeez.com`), and a `background.scripts` event page
instead of a Chrome service worker. The code (`background.js`,
`content.js`, `popup.js`) uses only `chrome.*` APIs that Firefox
supports (`nativeMessaging`, `storage`, `action`, `tabs`,
`runtime.connectNative` / `sendMessage`).

The `.xpi` is built by `scripts/build.ps1` from the `extension/` folder
(Firefox manifest swapped in as `manifest.json`) and ships inside the
installer at `{app}\extension\OutlookAccountManager-Firefox-0.08.xpi`.

## Install — honest limit

Normal Firefox does **NOT** allow a permanent install of an unsigned
add-on (there is no Chrome-style "load unpacked forever"). A permanent
install needs **Mozilla (AMO) signing** — that needs Shoaib's Mozilla
account + API key (his step, not something the app can do itself).
Until then, test it one of these two ways:

### 1. Temporary install (quick test — gone after a Firefox restart)
1. Open `about:debugging` → **This Firefox** → **Load Temporary Add-on…**
2. Pick the `.xpi` file (or `extension/manifest.firefox.json`).
3. The extension loads with the ID `outlook-am@shoaibazeez.com`.
4. In the app: **Browser Options → Register Extension Host** (it also
   writes the Firefox native-messaging registry key), then open a
   Microsoft signup/login page in Firefox — the toolbar popup shows
   Host Connected / Not connected.

### 2. Firefox Developer Edition (stays installed, unsigned)
1. Install Firefox Developer Edition.
2. `about:config` → set `xpinstall.signatures.required` = **false**.
3. Drag the `.xpi` onto a Firefox window (or open it with Firefox)
   and confirm the install.

## Permanent install — AMO signing (Shoaib's step)
1. Create a Mozilla account at https://addons.mozilla.org and get an
   API key (Account → Manage API keys: JWT issuer + secret).
2. Install `web-ext`: `npm install -g web-ext`
3. From the repo root:
   `web-ext sign --source-dir extension-firefox --api-key <issuer> --api-secret <secret>`
   (build `extension-firefox/` first: copy `extension/`, replace
   `manifest.json` with `manifest.firefox.json`, remove
   `manifest.firefox.json`).
4. Mozilla returns a **signed .xpi** — that file installs permanently
   in normal Firefox, and its ID stays `outlook-am@shoaibazeez.com`,
   so the native host (already registered by the app) just works.

## Native messaging (how the app talks to it)
- Host manifest (Firefox format): `allowed_extensions` lists the Gecko
  ID, `type: stdio`, `path` = the installed native host exe.
- Registry: `HKCU\Software\Mozilla\NativeMessagingHosts\com.outlookaccountmanager.host`
  → path of the Firefox host manifest. Written by the installer AND by
  the app's Register button.
- Protocol: same as Chrome/Edge — 4-byte little-endian length-prefix +
  JSON over stdio, same host exe.

## Firefox quirks (known)
- The MV3 background page is an **event page** (not persistent): it can
  be suspended when idle. The extension reconnects on demand (popup
  Reconnect button + automatic reconnect on the next fill), so a
  suspended background worker only delays the first fill after idle.
- Firefox has no `--proxy-server` CLI flag: the app's Free/Custom proxy
  modes do **not** apply to Firefox windows (they open on System IP).
  Built-in browser and Chrome/Edge honour the proxy.
