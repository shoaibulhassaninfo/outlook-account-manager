# Changelog

## v0.03 — 2026-11-27 (Outlook Automation light design + bulk create + auto-fill)
- **Full light theme (approved design, 100%):** the app is now the light
  blue / white "Outlook Automation" design Shoaib approved — blue gradient
  header ("Outlook Automation Tool" + "Manage • Login • Create • Export",
  Settings / About buttons), navy sidebar (#0B2A5B), light background
  (#EAF2FB), white cards, blue primary buttons, green / purple action
  buttons. All 10 center pages restyled, plus the right rail and the
  built-in browser window (light toolbar, tabs, status bar, auto-fill
  pill). Standard Windows title bar kept (no custom chrome) for
  stability. The old charcoal / amber Command Workspace theme is gone.
- **Dashboard (as approved):** 4 stat cards (Total / Active / Pending
  Action / Today Activity) + "Work Smarter, Not Harder!" banner, accounts
  table with status pills (Online / Login Required / Not Ready / Failed)
  and a per-row Open button, Quick Access tiles (Installed Browser /
  Built-in Browser / Android Emulator — Coming Soon / Run in Background),
  and bottom Create / Export / Automation Log cards — all wired: the
  quick-create form opens signup, Export Now exports, the log card shows
  the live log.
- **Username fix:** Create Account takes a PLAIN username only — no
  ".usa" or any country suffix anywhere. Country selector (USA / UK /
  Canada / Australia / Ireland / New Zealand) drives ONLY the first/last
  name suggestions (+ a "Suggest names" button). Live preview shows
  `username@outlook.com`; validation allows letters, digits, `.` `_` `-`.
  Full email = username + "@outlook.com" everywhere (save, DB, browser).
- **Password show / hide:** eye toggle (Show / Hide) on the Add Account,
  Create Account and Dashboard quick-create password fields. Generate
  Secure still works and the generated password can be revealed.
- **Bulk creation (NEW):** Create Account has a queue for up to 5
  accounts (first / last name, country, username, date of birth, recovery
  email, password). "Start Bulk Creation" processes them ONE BY ONE:
  browser opens per account (Built-in or selected browser), auto-fills
  where possible, pauses at CAPTCHA / phone / OTP for the user, then
  "Done — Next Account" saves that account and opens the next ("Skip This
  Account" marks it Failed and moves on). Each entry shows Pending /
  Creating / Waiting verification / Done / Failed.
- **Auto-fill (THE BUG — implemented for real):** there was NO fill code
  at all before this version — the app only opened a URL. Now the
  Built-in browser (WebView2) injects JavaScript on every navigation
  (plus one delayed retry) and fills the fields present on the CURRENT
  step of Microsoft's signup (email / password / first / last name /
  date of birth) and login (email / password), using the native value
  setter + input/change events, only on Microsoft login/signup hosts,
  and it never throws. The false text "Supported fields are filled for
  your review" is replaced with the accurate note. External browsers
  (Edge / Chrome / Firefox) CANNOT be auto-filled — they open the page
  and the user types; the app says so on the Create Account and Browser
  Options pages. CAPTCHA / phone / OTP are always completed by the user.
- **Window opens fully on screen (BUG FIX):** the main window and the
  built-in browser now fit themselves to the work area on open (max 95%,
  centered, Top/Left clamped >= 0). Before this, a fixed 1440x900 window
  centered on a shorter screen (e.g. 1366x768 laptop) opened sunk upward
  with the title bar off-screen.
- **Emulator = Coming Soon:** the Emulator Manager page now shows a
  "Coming Soon" placeholder instead of the functional UI; the Dashboard
  emulator tile carries a "Coming Soon" badge and Account Manager's
  "Assign Emulator" button is disabled. Emulator service code is
  untouched — only the UI is Coming Soon, functionality ships later.
- Installed v1.1.0 is still numerically newer than 0.03, so the
  auto-updater will NOT offer 0.03 — install 0.03 manually once;
  0.03 → 0.04 then auto-updates.
- **CI green:** build + installer + smoke test all pass on the v0.03
  commit (run 46033482589, 14/14 steps). Release triggered by this commit.

## v0.02 — 2026-11-27 (Design 4 center redesign — visuals only, no logic changed)
- **All 10 center pages rebuilt to Design 4 (Command Workspace) standard:**
  sidebar + right rail untouched. Every page now has a consistent header
  (22px SemiBold title + muted subtitle), content grouped in cards with a
  15px SemiBold section title + thin divider, and the 20px / 16px / 12px
  spacing system. Dashboard stat cards have icon glyphs; Add Account is
  grouped into "Account details" / "Security & browser" / "Notes" cards;
  Create Account into "Account details" / "Personal details" /
  "Date of birth" / "Recovery & password" / "Browser" cards; Multi-Window
  into "Mode" / "Windows" / "Launch" / "Queue" cards; Browser Options,
  Emulator Manager, Export and Logs are card-grouped the same way; Settings
  tabs live inside one card with amber-underline tab headers.
- **Buttons:** new `SecondaryButton` (dark #2A2A33, #3A3A44 border) and
  `DangerButton` (red tint) styles in App.xaml. Amber `PrimaryButton` is
  now used ONLY for each page's main action; every other button is
  Secondary (Remove / Stop All = Danger). All buttons Height 36, 8px gaps.
- **DataGrid:** styled header row (uppercase 11px muted, #232329, 36px),
  row height 40, alternating #1C1C22 / #232329, subtle horizontal lines
  only, row hover + amber-tinted selection. Login Status is now a colored
  pill: Active = green, Login Required / Pending Verification = amber,
  Failed = red.
- **Inputs:** TextBox / PasswordBox / ComboBox / DatePicker share one
  rounded dark style (Height 36, CornerRadius 8, amber border on focus).
  ComboBox has a full dark template + dark dropdown; the Create Account
  Date of Birth calendar is dark with an amber today-highlight and amber
  selected day (no more default white calendar). Labels are 12px muted
  above each field; CheckBox / RadioButton use amber checks/dots.
- **Version strings fixed:** the two stale "v1.1.0" labels in MainWindow.xaml
  (sidebar pill + About tab) now read v0.02.
- Installed v1.1.0 is still numerically newer than 0.02, so the
  auto-updater will NOT offer 0.02 — install 0.02 manually once;
  0.02 → 0.03 then auto-updates.
- **CI green:** build + installer + smoke test all pass on the v0.02
  commit (run 46023594634, 14/14 steps). Release triggered by this commit.

## v0.01 — 2026-11-27 (released — tag 0.01)
- **CI run #15 green (14/14 steps):** the run #14 window-open failure was
  slow start, not a crash — the window opened within the 60s poll, and the
  silent install + installed exe passed too. Build + installer + smoke test
  all green on head `0aa49407`.
- **Version scheme changed:** 0.01, 0.02, 0.03... (+0.01 per update/feature).
  Standing rule: every update/feature bumps the version. Installed v1.1.0
  is numerically newer than 0.01, so the auto-updater will NOT offer 0.01 —
  it must be installed manually once; 0.01 → 0.02 → 0.03 then auto-updates.
- **Logo 3 — Orbit O (picked):** amber "O" ring + 3 dots on charcoal. New
  `app.ico` (16/32/48/64/128/256, transparent corners) + `app.ico.b64`.
- **Desktop shortcut renamed:** "Outlook AM" (Start menu / app name stays
  "Outlook Account Manager").
- **Installer diagnostics (ExitCode 7 hunt):** the smoke test now runs the
  installer with `/LOG`, prints the last 80 lines of the Inno log on
  failure, and prints the .NET desktop runtime registry keys — so the exact
  PrepareToInstall abort reason is visible in the CI log.
- **Startup crash fixed (root cause, Event 1026):** v1.1.0 died on launch with
  `TargetInvocationException` wrapping a `NullReferenceException` in
  `MainWindow.ApplyFilter()` (line 140): during `InitializeComponent()` the
  FilterCombo `SelectionChanged` event fires while `SearchBox` / `TopSearchBox`
  are still null. Fix: `ApplyFilter()` is null-safe (`TopSearchBox?.Text`,
  grid null checks) and a `_initialized` flag — set only at the end of the
  constructor — gates `ApplyFilter()` and the filter/search handlers, so
  events fired during XAML load can no longer crash startup. CI run #11
  proved it: built exe opened with window 'Outlook Account Manager'. The
  .NET runtime was NOT the cause (.NET 8.0.34 was installed).
- **Crash diagnostics:** unhandled exceptions now show the FULL chain
  (type + message + every InnerException + stack trace) in the dialog, and
  are appended to `%LocalAppData%\OutlookAccountManager\crash.log`
  (scrubbed — never passwords/OTPs/tokens), so a hidden crash can be
  diagnosed even when the SQLite log database is the thing that failed.
- **Smoke-test diagnostics (run #14: window did not open in 15s, no crash):**
  the app was alive with no crash.log, so the cause was slow start vs stuck
  — indistinguishable with a single 15s wait. The smoke test now polls the
  main-window title for up to 60s (every 5s) and, on failure, prints process
  diagnostics (start time, CPU time, window handle) plus `startup.log`.
  Every `SafeStartupStep` is timed (Stopwatch); steps slower than 2s are
  written to `%LocalAppData%\\OutlookAccountManager\\startup.log`, so the
  next run shows exactly which step is slow.
  After the dialog the process exits non-zero — a crash no longer hides
  behind an open dialog while the process stays alive.
- **Smoke test was blind — fixed:** the old test only checked "process is
  still running", and a crash dialog keeps the process alive, so v1.1.0
  passed CI yet crashed on first launch. The test now also requires a
  non-empty main-window title AND no fresh `crash.log`, and prints the
  crash.log content on failure, so a startup crash can never pass again.
- **Runtime install robustness:** `PrepareToInstall` now treats "runtime is
  detectable after the install attempt" as success whatever the installer
  exit code was (0 / 3010 / 1638 = already installed) — only a still-missing
  runtime fails the install.
- **Runtime detection fixed (root cause of ExitCode 7, run #12):** registry-only
  detection was WRONG — the CI runner had no registry entry yet the built exe
  ran (impossible without the runtime files). Detection now checks the registry
  OR the shared-framework folder (`dotnet\shared\Microsoft.WindowsDesktop.App\8.*`,
  checked under `{pf}`, `{commonpf}` and `{sd}\Program Files`). The bundled
  runtime installer's exit code is now written to the Inno log, and 1638
  ("already installed") is always success. The smoke test prints the folder
  check next to the registry check.
- **Resilient startup:** every MainWindow startup step runs in its own
  try/catch — one failing section shows a warning instead of killing the
  app. `DatabaseService` (temp-folder fallback + readable init errors),
  `ResourceMonitorService` (guarded PerformanceCounter) and `SettingsService`
  can no longer throw from their constructors.
- **.NET 8.0 Desktop Runtime bundled in the installer:** the Setup exe now
  carries `windowsdesktop-runtime-8.0.34-win-x64.exe` inside it (downloaded
  at build time from Microsoft, hash-verified — never committed). At install
  time it checks for a .NET 8.x desktop runtime and, only if
  missing, installs the bundled copy silently (`/install /quiet /norestart`)
  before the app files are installed. No separate runtime download anymore.
  (Runs #10–#12: silent install failed with ExitCode 7 — PrepareToInstall
  aborted. Run #12's Inno log gave the exact cause: registry said "not
  found" although the runtime files were present; detection is now
  registry OR shared-framework folder — see bullet above.)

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
