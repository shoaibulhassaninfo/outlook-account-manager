# Changelog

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
