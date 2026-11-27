# Outlook Account Manager & Multi-Window Automation Tool — v1.1.0

**Design 4 — Command Workspace** (selected by Shoaib): charcoal background, amber accent,
3-panel professional workspace — sidebar | main content | launch-controls rail. Rounded
corners, aligned cards, equal spacing, compact window, tabbed settings.

A real working Windows desktop app (C# / .NET 8 / WPF / WebView2 / SQLite), not a mockup.
Every button is wired. No mandatory cloud server.

## What it does

- **Dashboard** — Total / Active / Login Required / Pending Verification / Browser Windows
  Running / Emulator Instances Running, plus the account table.
- **Account Manager** — search, filter, sort, multi-select. Open / Edit / Test Login /
  Change Browser Profile / Assign Emulator / Export / Remove (removing from the app
  never deletes the real Microsoft account).
- **Add Account** — existing authorised Outlook accounts. Passwords go ONLY to
  Windows Credential Manager, never to the database, logs or exports.
- **Create Account** — assisted creation on Microsoft's **official** signup page.
  You review every step; CAPTCHA / phone / OTP pause for you, with a Resume button.
  Nothing bypasses Microsoft security, no signup-limit evasion, no bulk creation.
- **Multi-Window Manager** — Single / Multi mode, presets 1 / 2 / 3 / 4 / 6 / Custom,
  per-account isolated profiles, queue when the count exceeds the safe limit,
  resource check with a warning before launching.
- **Automatic tiling** — Win32 work-area (taskbar-aware, never off-screen):
  1 = full area, 2 = side-by-side, 3 = one row, 4 = 2×2, 6 = 3×2, plus custom
  rows / columns / spacing / margins / screen selection.
- **Built-in browser** — real WebView2: address bar, Back / Forward / Refresh / Home,
  tabs, loading indicator, per-account user-data folder (isolated sessions).
- **Installed browsers** — Edge / Chrome / Firefox auto-detected, per-account profiles.
- **Emulator Manager** — LDPlayer / MEmu detection, instance launch / stop, account
  assignment, tiling, ADB open-Outlook where ADB is available.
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

## Auto-update (v1.1.0)

The app checks its **official GitHub Releases only**
(`github.com/shoaibulhassaninfo/outlook-account-manager/releases/latest`) —
on startup and then once every 6 hours, never more often. When a newer
version is published, a Roman Urdu pop-up asks:

> "Update aa gayi hai — update kar lein?" — [Abhi Update Karo] / [Baad Mein]

- **Abhi Update Karo** — downloads the Setup exe from the release, checks
  its size and SHA256 (from the release's `SHA256SUMS.txt`), then shows a
  10-second countdown with [Abhi Install Karo] / [Baad Mein]. Installing
  closes the app first and upgrades in place — no manual uninstall.
- **Baad Mein** — never forced. The app reminds again after 6 hours or on
  the next startup.
- Settings (About tab): "Startup par update check karo" on/off, check
  interval in hours (1–24), and an "Abhi Update Check Karo" button.

## Build on Windows (your laptop)

1. Install **.NET 8 SDK** from https://dotnet.microsoft.com/download
   (the Microsoft Store stub does not count).
   The app also needs the **.NET 8 Desktop Runtime** (included in the SDK) and the
   **WebView2 Evergreen Runtime** (already on most Windows 10/11 PCs; if the
   built-in browser reports WebView2 missing, install it from
   https://developer.microsoft.com/microsoft-edge/webview2/).
2. Extract this source zip, double-click `scripts\Build-Windows.bat`.
   It builds the app; if **Inno Setup 6** is installed it also builds
   `out\OutlookAccountManager-Setup-1.1.0.exe`.
3. Run the installer (it closes any running copy first, upgrades in place —
   no manual uninstall), then launch from the Start menu.

## Build via GitHub Actions (recommended)

1. Connect GitHub in Muse, create repo `outlook-account-manager`
   (e.g. `github.com/shoaibulhassaninfo/outlook-account-manager`).
2. Push this source to `main`. The workflow `.github/workflows/build.yml`
   runs the version check, builds, builds the installer, and runs the
   smoke test (built exe starts + reports v1.1.0, silent install, installed
   exe starts + reports v1.1.0). The release is gated on a green smoke run.
3. Download `OutlookAccountManager-Setup-1.1.0.exe` from the
   [v1.1.0 Release](https://github.com/shoaibulhassaninfo/outlook-account-manager/releases/tag/v1.1.0)
   (or from the run's artifacts). Verify its SHA256 against `SHA256SUMS.txt`.

Exact commands (after GitHub is connected):
```
git init
git add .
git commit -m "Outlook Account Manager v1.1.0 - Design 4 Command Workspace + auto-update [release v1.1.0]"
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

Single source of truth: `VERSION` file (`1.1.0`). `scripts/check-version.ps1`
fails the build if the .csproj, `AppVersion.cs` or installer disagree with it.
