# Outlook Automation Tool (Outlook Account Manager) — v0.05

**Outlook Automation — light blue / white design** (approved by Shoaib, v0.05):
blue gradient header, navy sidebar, light background, white cards, blue primary
buttons, green / purple action buttons, status pills. 3-panel workspace —
sidebar | main content | launch-controls rail. Rounded corners, aligned cards,
equal spacing, compact window, tabbed settings.

A real working Windows desktop app (C# / .NET 8 / WPF / WebView2 / SQLite), not a mockup.
Every button is wired. No mandatory cloud server.

## What it does

- **Dashboard** — Total / Active / Pending Action / Today Activity stat cards,
  "Work Smarter, Not Harder!" banner, accounts table with status pills
  (Online / Login Required / Not Ready / Failed) + per-row Open button,
  Quick Access tiles (Installed Browser / Built-in Browser / Emulator —
  Coming Soon / Run in Background), plus quick Create / Export / Automation
  Log cards.
- **Account Manager** — search, filter, sort, multi-select. Open / Edit / Test Login /
  Change Browser Profile / Export / Remove (removing from the app
  never deletes the real Microsoft account). Assign Emulator is disabled —
  emulator support is Coming Soon.
- **Add Account** — existing authorised Outlook accounts. Passwords go ONLY to
  Windows Credential Manager, never to the database, logs or exports.
  Password field has a Show / Hide eye toggle.
- **Create Account** — assisted creation on Microsoft's **official** signup page.
  You type only a **username** — `@outlook.com` is added automatically
  (plain name, no country suffix). Country selector (USA / UK / Canada /
  Australia / Ireland / New Zealand) suggests first / last names in that
  country's style, with a live `username@outlook.com` preview. Password
  has a Show / Hide eye toggle + Generate Secure. **Bulk creation:** queue
  up to 5 accounts and create them one by one (browser opens per account,
  you complete CAPTCHA / phone / OTP, then press "Done — Next Account").
  You review every step; CAPTCHA / phone / OTP pause for you, with a Resume button.
  Nothing bypasses Microsoft security, no signup-limit evasion.
- **Auto-fill (Built-in browser only)** — when the app opens the signup or
  login page in the Built-in browser (WebView2), it fills the fields of the
  current step automatically (email / password / first / last name / date
  of birth). External browsers (Edge / Chrome / Firefox) open the page and
  you type the details yourself — an app cannot type into another
  browser's pages. CAPTCHA / phone / OTP are always completed by you.
- **Multi-Window Manager** — Single / Multi mode, presets 1 / 2 / 3 / 4 / 6 / Custom,
  per-account isolated profiles, queue when the count exceeds the safe limit,
  resource check with a warning before launching.
- **Automatic tiling** — Win32 work-area (taskbar-aware, never off-screen):
  1 = full area, 2 = side-by-side, 3 = one row, 4 = 2×2, 6 = 3×2, plus custom
  rows / columns / spacing / margins / screen selection.
- **Built-in browser** — real WebView2: address bar, Back / Forward / Refresh / Home,
  tabs, loading indicator, per-account user-data folder (isolated sessions),
  auto-fill on Microsoft login / signup pages.
- **Installed browsers** — Edge / Chrome / Firefox auto-detected, per-account profiles.
- **Emulator Manager** — **Coming Soon.** The page shows a Coming Soon
  placeholder; LDPlayer / MEmu support ships in a future update. The
  emulator service code stays in the app, only the UI is Coming Soon.
- **Window opens fully on screen** — the main window and the built-in
  browser fit themselves to the work area on open (no more opening sunk
  above the screen on short displays).
- **Low Resource Mode** — for i5 6th gen / 8 GB RAM / integrated graphics: starts with
  1 emulator, warns before heavy launches, monitors memory. Multiple emulators on
  8 GB RAM are NOT guaranteed to run smoothly.
- **Export** — .xlsx (ClosedXML) and .txt to `Documents\Outlook Accounts` by default.
  Passwords never exported in plain text; encrypted (DPAPI) export only with
  explicit confirmation.
- **Automation Logs** — full event log; passwords / OTPs / tokens are never logged.
- **Resource Monitor** — CPU / RAM / available RAM, warnings, stop selected tasks.
- **Settings** — tabbed (General / Browser / Emulator / Export & Security / About),
  defaults, restore defaults. Version shown on the main screen.

## Auto-update (v0.05)

The app checks its **official GitHub Releases only**
(`github.com/shoaibulhassaninfo/outlook-account-manager/releases/latest`) —
on startup and then once every 6 hours, never more often. When a newer
version is published, a Roman Urdu pop-up asks:

> "Update aa gayi hai — update kar lein?" — [Abhi Update Karo] / [Baad Mein]

- **Abhi Update Karo** — downloads the Setup exe from the release (fast
  streaming download with a big progress bar, MB downloaded / total,
  speed in MB/s, ETA and a Cancel button — all inside the same window, no
  plain popup), checks its size and SHA256 (from the release's
  `SHA256SUMS.txt`), then shows a 10-second countdown with
  [Abhi Install Karo] / [Baad Mein]. Installing closes the app first and
  upgrades in place — no manual uninstall.
- **Baad Mein** — never forced. The app reminds again after 6 hours or on
  the next startup.
- Settings (About tab): "Startup par update check karo" on/off, check
  interval in hours (1–24), and an "Abhi Update Check Karo" button.

## Browser extension (Edge / Chrome, v0.05)

A Manifest V3 extension (`extension/`) auto-fills the same Outlook
login/signup pages in Edge and Chrome, with the same step-aware flow as
the built-in browser (fill → auto-Next → next step, pause at CAPTCHA /
phone / OTP, username taken-retry up to 5 variants). It talks to the app
through a Native Messaging host (`src/NativeHost/`), registered by the
installer (Chrome + Edge registry keys) or from Browser Options →
**Register Extension Host**. Install: `chrome://extensions` (or
`edge://extensions`) → Developer mode → Load unpacked → select the
`extension/` folder. Firefox is not covered in 0.05.

## Build on Windows (your laptop)

1. Install **.NET 8 SDK** from https://dotnet.microsoft.com/download
   (the Microsoft Store stub does not count).
   The app also needs the **.NET 8 Desktop Runtime** (included in the SDK) and the
   **WebView2 Evergreen Runtime** (already on most Windows 10/11 PCs; if the
   built-in browser reports WebView2 missing, install it from
   https://developer.microsoft.com/microsoft-edge/webview2/).
2. Extract this source zip, double-click `scripts\Build-Windows.bat`.
   It builds the app; if **Inno Setup 6** is installed it also builds
   `out\OutlookAccountManager-Setup-0.05.exe`.
3. Run the installer (it closes any running copy first, upgrades in place —
   no manual uninstall), then launch from the Start menu.

## Build via GitHub Actions (recommended)

1. Connect GitHub in Muse, create repo `outlook-account-manager`
   (e.g. `github.com/shoaibulhassaninfo/outlook-account-manager`).
2. Push this source to `main`. The workflow `.github/workflows/build.yml`
   runs the version check, builds, builds the installer, and runs the
   smoke test (built exe starts + reports v0.05, silent install, installed
   exe starts + reports v0.05). The release is gated on a green smoke run.
3. Download `OutlookAccountManager-Setup-0.05.exe` from the
   [v0.05 Release](https://github.com/shoaibulhassaninfo/outlook-account-manager/releases/tag/0.05)
   (or from the run's artifacts). Verify its SHA256 against `SHA256SUMS.txt`.

Exact commands (after GitHub is connected):
```
git init
git add .
git commit -m "Outlook Automation Tool v0.05 - same-to-same design + full auto-fill + extension + languages + batch bulk + IP modes [release]"
git branch -M main
git remote add origin https://github.com/shoaibulhassaninfo/outlook-account-manager.git
git push -u origin main
```

## Data locations (Windows)

- Database: `%LocalAppData%\OutlookAccountManager\accounts.db`
- Settings: `%LocalAppData%\OutlookAccountManager\settings.json`
- Browser profiles: `%LocalAppData%\OutlookAccountManager\Profiles\<Browser>\<email>`
- Default export folder: `Documents\Outlook Accounts`

## Version

Single source of truth: `VERSION` file (`0.05`). `scripts/check-version.ps1`
fails the build if the .csproj, `AppVersion.cs` or installer disagree with it.
