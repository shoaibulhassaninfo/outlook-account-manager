# CDP vs Extension — external-browser fill methods (v0.14, Task 2)

Settings → Browser → **External browser fill method**: **Extension**
(default, unchanged) or **CDP**. The Built-in browser always uses its
own engine and ignores this setting.

## v0.15 — Tasks 8–9 (from his 12:01 EST live test)

- **Edge + CDP worked — first live CDP success ✅.** Firefox + CDP failed
  with "The browser closed before its debugging port answered."
- **Task 8 — Firefox root cause:** the 0.14 launch had NO `-no-remote`,
  so a running Firefox swallowed the launch via remoting (the new
  process hands over and exits — the debugging port never opens).
  Fix: `-no-remote` first in the Firefox args (Mozilla: "Do not accept
  or send remote commands", i.e. always start a separate instance),
  Firefox discovery 60 s (was 30 s) + 250 ms poll (was 500 ms), and a
  profile-in-use hint via `parent.lock` on early exit. Second line: if
  CDP still cannot attach, `OpenAccountAsync` falls back to the
  Extension method automatically in the same call (Firefox-only catch;
  Edge/Chrome CDP failures still fail loudly), with a plain dialog
  (`Cdp_FirefoxFallback` / `Title_CdpFallback`, all 4 languages) and the
  full reason in the log. CDP is never blocked in the UI for Firefox.
- **Task 9 — two browsers at once. CORRECTION 12:11 EST: BOTH were
  Edge, not Firefox** (the "second browser was Firefox" hypothesis is
  dropped). Root causes, checked in code: (a) PORT — `GetFreePort()`
  released the port the moment it was picked, so two near-simultaneous
  launches could receive the SAME port and the second browser's
  debugging server could not bind. Fixed: ports are reserved in-process
  for the session's lifetime (`ReservedPorts` + `LaunchLock`), allocate
  + `Process.Start` run under one static lock, and a still-running
  browser whose endpoint never answers is killed and retried once with
  a fresh port (early exits are NOT retried). (b) PROFILE (most likely)
  — Chromium's single-instance lock is per user-data-dir: a second
  launch against a dir another process holds is silently absorbed (the
  new `--remote-debugging-port` is ignored, the port never binds). Two
  CDP windows for the same account shared `ProfileDirFor(account)` —
  and windows never auto-close, so a create window left open still
  holds its profile. Fixed: every CDP window reserves its own profile
  dir (requested dir when free, else `<dir>-2`, `-3`, …;
  `ReservedProfileDirs` + `EffectiveProfileDir`, logged when suffixed).
  (c) HANDOFF — Edge sometimes exits its spawned launcher (code 0)
  while a relaunched browser takes over the same port: discovery now
  gives the endpoint a 5 s grace window after the process exits instead
  of failing at once. Bulk launches are sequential (`await` + 4 s
  delay), so the parallel path that hit this was multi-select Open
  (fire-and-forget) / same-account re-open; the guarantees now hold for
  every combination. Edge-vs-Firefox comparison test (this sandbox):
  no browser and no loopback TCP from .NET here — see "Local evidence"
  below; the live Edge+Edge and Firefox re-tests can only happen on his
  PC.

## Comparison (code-path trace — see "Local evidence" below)

| Step | Extension (existing) | CDP (new) |
|---|---|---|
| Launch | `BrowserService.OpenAccount` — `--user-data-dir` / `-profile`, no debugging port | `CdpBrowserService.LaunchAsync` — same profile dirs + `--remote-debugging-port=<free port>` per window (`TcpListener(Loopback, 0)`) |
| Attach / inject | Extension content script loads `fill-engine.js` on Microsoft pages | `GET /json/list` → `webSocketDebuggerUrl` → `ClientWebSocket` → `Page.enable` + `Page.navigate`; engine injected via `Runtime.evaluate` once per page |
| Step detect | `content.js` driver calls `detectStep()` per tick | Same driver script (byte-identical logic to `BrowserWindow.FillDriverScript`, verified by diff) over `Runtime.evaluate` |
| Fill + Next click | `fillStep(step, data)` + `clickNext()` in the content script | Same `fillStep` + `clickNext()` calls, same JSON shape |
| Challenge pause + resume | `content.js` pauses, reports; user finishes CAPTCHA/phone/OTP | Watch mode: tick keeps running with `watch=true`, `FillChallenge` event raised once per kind, auto-resume when the challenge disappears — same as built-in |
| Taken retry (max 5) | Content script + native host `accepted-username.json` → app poll | In-process state machine (same `MakeVariant` algorithm) → `FillUsernameAccepted` event → same `ApplyAcceptedUsername` |
| Recovery skip (Task 4) | `pending-fill.json` carries `skipRecovery` | Fill JSON carries `skipRecovery = _fill.SkipRecoveryEmail` (same engine branch) → `FillRecoverySkipped` event |
| Done detect | Extension writes `completed-creation.json` → 2 s poll → auto-save | `done=true` in the driver JSON → `FillFinished` event → single: `AutoSaveSingleCreated`; bulk: `SaveBulkEntry` / `CompleteBulkEntry` path (same handlers as built-in) |
| Auto-save | Task 3 marker poll (`PollCompletedCreation`) | In-process event (no marker file needed) |
| Blocked | `blocked-creation.json` → poll | `blocked` in driver JSON → `FillBlocked` event |
| Browser exit | Process list only | `Exited` event → bulk row fails (same as built-in window close) |
| Proxy | Chromium `--proxy-server`; Firefox none (documented) | Same: Chromium `--proxy-server`; Firefox none (same documented limit) |
| Pacing | Jittered ticks (extension driver) | Jittered 1.7–2.6 s ticks (same as built-in, v0.13 Task 4) |

## Honest limits (do NOT hide these)

- **Chrome/Edge show a "controlled by automated software" infobar**
  while a CDP client is attached. Expected, not suppressed, not a bug.
- **Firefox CDP is partial.** Page + Runtime (everything this driver
  uses) work in recent Firefox, but some domains are missing and the
  `/json` endpoint may not answer at all — then launch retries once with
  a fresh port and fails with a clear message, and the app falls back to
  the Extension method for Firefox automatically (v0.15, Task 8) instead
  of failing the create. Firefox is never CDP-blocked in the UI.
- **No fingerprint spoofing, no UA override, no `Emulation.*` domain.**
  The browser runs exactly as installed; only `Page` + `Runtime` are
  used. CAPTCHA / phone / OTP are never automated — the driver only
  waits (watch mode) and resumes after the user finishes them.
- **No engine swap.** WebView2 is still Edge/Chromium; CDP just drives
  the *installed* browser instead of the extension.

## Local evidence (Linux, this machine)

- `dotnet build -c Release -p:EnableWindowsTargeting=true` — **green,
  0 warnings, 0 errors**.
- `scripts/check-cdp.ps1` — **OK** (launch args, `/json` + WS,
  Page/Runtime, free ports, no-spoofing scan, driver parity,
  skipRecovery, setting default Extension, Browser-tab combo, single +
  bulk auto-save wiring, 3 i18n keys × 4 languages, no new NuGet,
  extension path + Tasks 1/3/4 untouched). `-Negative` correctly fails
  (4 errors on the old pattern).
- Driver-script diff vs `BrowserWindow.FillDriverScript`: **logic
  identical** (only comments differ).
- `check-xaml.ps1` OK, `check-bindings.ps1` OK,
  `check-skip-recovery.ps1` OK, `check-auto-add.ps1` OK.
- **Runtime test blocked in this sandbox, not by the code:** a
  compiled test harness linking the real `CdpBrowserService.cs`
  against a fake CDP server (`/tmp/cdptest/`, kept for the record)
  could not run — every TCP connection from a .NET process here is
  intercepted at the socket level ("Other TCP connections is turned
  off … switch other_tcp from Deny to Ask"), while curl to the same
  fake server works. The harness itself is ready; it needs a machine
  (or a permission) where .NET loopback TCP is allowed.

### v0.15 — Tasks 8–9 (this tree)

- `dotnet build -c Release -p:EnableWindowsTargeting=true` — **green,
  0 warnings, 0 errors** (rebuilt after the `StopAsync` kill-before-
  release reorder, still green).
- `dotnet publish` (same flags, to a scratch dir) — **green**;
  `check-version.ps1` — **passed: 0.15** (VERSION / csproj /
  AppVersion.cs / installer / icon agree).
- `scripts/check-cdp.ps1` — **OK** (rules 11–12 added: Firefox
  `-no-remote`, 60 s discovery + 250 ms poll, `parent.lock` hint,
  port reservation + `LaunchLock`, profile-dir reservation +
  `<dir>-2` suffix + `EffectiveProfileDir`, relaunch retry, handoff
  grace, attempt-id guard, Firefox Extension fallback, 5 i18n keys ×
  4 languages). `-Negative` correctly fails (7 errors on the old
  pattern). `check-cdp.ps1` itself parses with 0 errors.
- Edge-vs-Firefox comparison harness (`/tmp/cdptest15/`, kept for the
  record — real `CdpBrowserService.cs` linked, stubs only for
  `BrowserFillData` / event args / `BrowserService.DetectInstalled`,
  fake CDP server on `websockets` 17.4): **runtime attach is still
  blocked in this sandbox, not by the code** — the sandbox intercepts
  every .NET loopback TCP connection, so `/json/list` can never answer
  here and every `LaunchAsync` fails at discovery. What the harness DID
  prove against the real code (**ALL PASS, 12/12**): Edge+Edge parallel
  launches with the SAME requested profile dir got distinct ports
  (40679 vs 41181) and distinct dirs (base vs `<dir>-2`); same for
  Firefox+Firefox (39425 vs 38191, base vs `-2`); the failure message
  said "Tried twice with different ports" (retry ran, fresh port);
  after `StopAsync` the base dir was reusable (no `-2` leak); the argv
  log showed all 4 Firefox launches carrying `-no-remote` and all 6
  Edge launches using `--user-data-dir`, every launch with its own
  `--remote-debugging-port`. The retry also re-reserved the same dirs
  with fresh ports, as designed. Worst case on a genuine failure is now
  2 attempts: Edge ≤ ~60 s, Firefox ≤ ~120 s before the error/fallback
  dialog. Re-run after the final `StopAsync` reorder: ALL PASS again.

## PC-par-unproven (only Shoaib's PC can prove these)

- CDP attach works on his real Chrome / Edge / Firefox installs.
- **Firefox CDP attach with `-no-remote` on his Firefox while his
  normal Firefox is running** (the exact 12:01 EST failure), and the
  Extension auto-fallback when CDP still fails.
- **Two Edge CDP windows at once** (the exact 12:01 EST failure — both
  Edge, second window attach + fill).
- A full signup completes over CDP (email → password → name → DOB →
  done) and auto-saves.
- Challenge pause + auto-resume works over CDP.
- Taken-username retry works over CDP.
- Firefox `/json` answers on his Firefox version.
- Whether the automation infobar changes Microsoft's block rate vs
  the extension (no claim either way — test both, keep the better one).
