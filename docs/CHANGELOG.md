# Changelog

## Build history
- 2026-11-27 — First Actions run (#1, head `b3ce7c54`, "Create build.yml") failed after ~40 s before producing an installer. The failing step could not be read from the logs available to the agent, so this commit re-triggers the build to check whether it was transient. No release was created from run #1.
- 2026-11-27 — Runs #1–#3 failed at "Restore and build" (CS1073 invalid pattern, then CS0104 ambiguous WPF/WinForms references, then CS0103/CS0246 missing `System.IO` using). Run #5 failed at the smoke-test script (ParserError: `param` must be the first statement in a script). Each was fixed and verified — run #6 (head `23a7bf64`) passed build + installer + smoke test. Release v1.1.0 is created by the follow-up commit carrying the exact `[release]` marker (note: `[release v1.1.0]` does not match the workflow's `contains(..., '[release]')` check — the closing bracket matters).
- 2026-11-27 — Release job failed at "Create GitHub Release" (`gh release create` ran outside a git checkout: `fatal: not a git repository`). Fix: `actions/checkout@v4` added as the first step of the release job in build.yml (commit `afce2815`). This commit re-triggers the release with the exact `[release]` marker.

## v1.1.0 — 2026-11-27 (auto-update release)
- **In-app auto-update:** checks official GitHub Releases on startup + every
  6 hours (never more often); Roman Urdu pop-up "Update aa gayi hai — update
  kar lein?" with [Abhi Update Karo] / [Baad Mein]; hash-verified download,
  10-second install countdown, app closes itself, in-place upgrade, relaunch.
  "Baad Mein" never forces — reminds after 6 hours / next startup.
- Settings (About tab): update check on/off, interval (1–24 h), manual check button.
- GitHub Actions now creates the public Release (tag v1.1.0) with the Setup
  exe + SHA256SUMS.txt, gated on the green smoke test. Repo owner is
  `shoaibulhassaninfo` (verified connected account).
- Icon stored as text (`app.ico.b64`) in the repo; CI restores `app.ico` before the build.

## v1.0.0 — 2026-11-27 (first release)
- Design 4 — Command Workspace: charcoal / amber, 3-panel layout, rounded corners, aligned cards, tabbed settings.
- Dashboard with 6 stat cards + account table (search / filter / sort / multi-select).
- Account Manager: Open / Edit / Test Login / Change Profile / Assign Emulator / Export / Remove (app-only removal).
- Add Account with Windows Credential Manager password storage (never in DB / logs / exports).
- Assisted Create Account on Microsoft's official signup page; manual CAPTCHA / phone / OTP with pause + Resume.
- Built-in WebView2 browser (address bar, Back / Forward / Refresh / Home, tabs, per-account profiles).
- Installed browser detection (Edge / Chrome / Firefox) with per-account isolated profiles.
- Multi-Window Manager: presets 1 / 2 / 3 / 4 / 6 / Custom, queue, resource check.
- Automatic window tiling (taskbar-aware Win32 work area): 1 full, 2 side-by-side, 3 one row, 4 2x2, 6 3x2, custom rows/cols/spacing/margins/screen.
- Emulator Manager: LDPlayer / MEmu detection, launch / stop / assign / tile, ADB support.
- Low Resource Mode for i5 6th gen / 8 GB RAM.
- Export .xlsx / .txt to Documents\Outlook Accounts; encrypted (DPAPI) credential export only with explicit confirmation.
- Automation logs (secrets never logged), resource monitor with warnings, tabbed Settings.
- Inno Setup installer (closes running app, in-place upgrade), GitHub Actions build + smoke test.
