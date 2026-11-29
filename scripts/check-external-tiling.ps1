# External-browser tiling gate (v0.16 Task 7, extended v0.17 Task 2).
# Bulk creation in Edge / Chrome / Firefox opened FULL-SCREEN windows:
# the old TileMixed path only read Process.MainWindowHandle once (+1
# x 600 ms retry) and MoveWindow'd it, which fails for external
# browsers three ways — (1) LAUNCHER HANDOFF: Process.Start returns
# a launcher that EXITS, so MainWindowHandle is dead forever (the
# real window belongs to a child process, or for Firefox -new-window
# into a running instance to a PID this launch never owned);
# (2) MAXIMIZED: browsers restore maximized, and MoveWindow on a
# maximized window has no visible effect — restore first;
# (3) SLOW START: a cold browser can take seconds to show a window.
# The fix: FindExternalWindow (wait + retry with timeout —
# MainWindowHandle -> EnumWindows by PID -> Toolhelp32 child
# processes -> any NEW window of the same exe, told apart from
# pre-existing windows by a pre-batch snapshot) + RestoreAndPlace
# (SW_RESTORE, then SetWindowPos). The batch keeps exited launchers
# (their Process object is still the launch record). One layout
# system only (TilingMath.LayoutForCount), built-in tiling untouched,
# tiling best-effort (log + continue, never throw).
#
# v0.17 (Task 2) — the 0.16 fix was not enough: ONE pass + ONE 4 s
# retry still left slow/cold windows (and windows absorbed by an
# already-running browser) full-screen, with no reason logged. So:
# (a) RE-TILE LOOP: TileCreationBatch re-tiles ONLY the windows
# still unplaced, every 2 s for up to 60 s (TilingMath policy:
# RetileIntervalSeconds = 2, RetileWindowSeconds = 60,
# MaxRetileAttempts = 30), stopping early when all are placed;
# the layout is computed for the FULL batch every pass, so a
# retried window keeps its own tile. (b) FAILURE STAGES: the
# finder / placer report WHERE they died (process-exited /
# no-window-for-pid / no-child-window / no-new-window-same-exe /
# restore-failed / place-failed) and every missed window is logged
# with browser + account + pid + cause — never silently skipped.
# (c) VERIFIED PLACE: RestoreAndPlace checks the rect after
# SetWindowPos — a window still ~full-screen is restored once more
# and placed again before it counts as failed. (d) LAUNCH PATHS
# VERIFIED: both bulk launches already pass a per-entry profile
# dir + --new-window (Extension: BrowserService.OpenAccount with
# ProfileDirFor per email; CDP: LaunchAttemptAsync with the
# reserved per-window dir, -no-remote for Firefox) — a FRESH dir
# per window is deliberately NOT used for the Extension path
# (a fresh profile has no extension installed, so no auto-fill).
#
# v0.21 (Item 3) — the CREATION batch now tiles MOBILE PORTRAIT:
# one row of 360x780 (capped) portrait tiles (TileMixedDetailed
# mobileRects: true, layout 1 x total) instead of the old
# LayoutForCount grids. The pins below accept the mobileRects
# flag on both TileMixedDetailed calls and REQUIRE it (a batch
# without it would tile wide again). Multi-Window manual layouts
# (TileProcesses / TileWindowHandles / LayoutForCount) are the
# user's explicit choices and stay untouched; single create opens
# mobile-sized via the launch flags / built-in default, so the
# total < 2 early return stays.
#
# v0.25 (Item 5) — the re-tile loop fought the user: 2 Edge windows
# opened ON TOP of each other, and a manual side-by-side arrangement
# was dragged back to the centred row every 2 s. Root causes (the
# rect math was innocent — ComputeMobileRects never overlaps): (1)
# the finder re-ran every pass with a FRESH claimed set, so an
# unplaced proc could steal a placed sibling's window; (2) the
# place check was SIZE-only, so a window that never moved off the
# centred launch default counted as "placed"; (3) nothing asked
# where a window IS before moving it. The fix (rule 14 below):
# TileMixedDetailed takes per-batch placedRects/seenRects memory,
# seeds claimed with placed handles, asks DecideRetile before every
# move (Place / AlreadyThere / UserMoved, 24 px tolerance), and
# RectLooksPlaced checks POSITION too. Windows are slightly smaller
# now: 360x780 (was 390x844) on all launch sites + tiling + built-in
# default — check-browser-setup.ps1 pins the new size.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. TilingMath (pure): LayoutForCount table 1->1x1, 2->1x2, 3->1x3,
#     4->2x2, 6->2x3; ComputeRects takes an explicit work-area rect;
#     PickUnclaimed (claimed + pre-batch skip, first free wins).
#  2. ONE layout system: WindowTilingService.LayoutForCount delegates
#     to TilingMath — no second switch / GridFor in the service.
#  3. Finder: FindExternalWindow(Process, TimeSpan timeout, claimed,
#     knownBefore) with EnumWindows + GetWindowThreadProcessId, a
#     deadline + poll sleep (wait + retry), Toolhelp32 descendants
#     (Process32First), and a same-exe fallback via
#     GetProcessesByName gated on the knownBefore snapshot.
#  4. Restore + place: RestoreAndPlace restores (SW_RESTORE) then
#     SetWindowPos (SWP_NOZORDER | SWP_SHOWWINDOW); TileMixed tiles
#     external procs through FindExternalWindow, NOT TryMoveProcess.
#  5. Bulk wiring: BulkStartBtn_Click snapshots pre-batch handles
#     (SnapshotBrowserWindows) BEFORE launching; batchProcs has NO
#     !p.HasExited filter (exited launchers are still launch
#     records); TileCreationBatch passes knownBefore to TileMixed in
#     BOTH calls (initial + 4 s retry); total < 2 still returns
#     early (single create stays full-window).
#  6. Built-in regression: TileMixed still MoveWindows the built-in
#     handles; TileWindowHandles still exists; TileProcesses still
#     uses TryMoveProcess (Multi-Window path untouched).
#  7. Fail-safe: TileCreationBatch is try/catch-guarded, logs
#     "Window positioning failed", and no 'throw' lives in the
#     TileMixed / FindExternalWindow path (tiling never breaks
#     creation).
#  8. Both launch paths feed the batch: the CDP session process AND
#     the Extension OpenAccount process are added to
#     _browserProcesses.
#  9. i18n: no new keys this task — the 4 Strings files have
#     identical key counts.
# 10. The code-path test links the REAL TilingMath.cs (no copy).
# 11. Re-tile loop (v0.17 Task 2): TilingMath policy 2 s / 60 s /
#     30 attempts + ShouldKeepRetiling; TileCreationBatch calls
#     TileMixedDetailed on the first pass and hands the unplaced
#     windows to RetileCreationBatchAsync, which delays
#     RetileIntervalSeconds, re-tiles with the placed sets as skip
#     sets, logs each pass ("re-tile pass"), and logs a final
#     verdict after RetileWindowSeconds. No Task.Delay(4000)
#     single-retry remains.
# 12. Failure stages (v0.17 Task 2): FindExternalWindowDetailed
#     returns (handle, stage) with the furthest step reached;
#     TileMixedDetailed returns per-window Attempts with a
#     FailureReason; TileCreationBatch logs every missed window
#     with browser + account + cause (DescribeMiss).
# 13. Launch paths verified (v0.17 Task 2): Extension OpenAccount
#     launches with the per-account profile dir (ProfileDirFor)
#     + --new-window, CDP LaunchAttemptAsync with its reserved
#     per-window dir + --new-window (+ -no-remote for Firefox) —
#     and OpenAccount never takes a fresh throwaway dir per window
#     (no per-launch Guid dir there).
# Negative test: run with -Negative to verify the script FAILS on
# the pre-Task-7 pattern (MainWindowHandle-only, no restore, no
# snapshot, exited launchers filtered out of the batch) AND on the
# pre-Task-2 pattern (single 4 s retry, no re-tile loop, no
# failure stages, no per-window miss log).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$tilingMath = Get-Content -Raw (Join-Path $src 'Services/TilingMath.cs')
$tiling = Get-Content -Raw (Join-Path $src 'Services/WindowTilingService.cs')
$mwcs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$browserSvc = Get-Content -Raw (Join-Path $src 'Services/BrowserService.cs')
$cdp = Get-Content -Raw (Join-Path $src 'Services/CdpBrowserService.cs')

if ($Negative) {
  # Simulate the pre-Task-7 pattern: no finder, no restore, no
  # snapshot, exited launchers filtered out, second layout switch.
  $tilingMath = $tilingMath.Replace('public static IntPtr PickUnclaimed', 'XXXNoPickXXX')
  $tiling = $tiling.Replace('public static TilingMath.Layout LayoutForCount(int n) => TilingMath.LayoutForCount(n);',
    'public static TilingMath.Layout LayoutForCount(int n) => n switch { 1 => new TilingMath.Layout(1, 1), _ => new TilingMath.Layout(1, 1) };')
  $tiling = $tiling.Replace('EnumWindows(', 'XXXNoEnumXXX')
  $tiling = $tiling.Replace('Process32First', 'XXXNoToolhelpXXX')
  $tiling = $tiling.Replace('GetProcessesByName(procName)', 'XXXNoFallbackXXX')
  $tiling = $tiling.Replace('var h = FindExternalWindow(procs[i], ExternalWindowTimeout, claimed, knownBefore);', 'var h = IntPtr.Zero; // MainWindowHandle only')
  $tiling = $tiling.Replace('ShowWindow(hWnd, SW_RESTORE)', 'XXXNoRestoreXXX')
  $tiling = $tiling.Replace('SetWindowPos(hWnd, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, SWP_NOZORDER | SWP_SHOWWINDOW)', 'XXXNoSetWindowPosXXX')
  $mwcs = $mwcs.Replace('SnapshotBrowserWindows(batch.Select(e => e.Browser)', 'XXXNoSnapshotXXX')
  $mwcs = $mwcs.Replace('var batchProcs = _browserProcesses.Where(p => !beforeProcs.Contains(p)).ToList();',
    'var batchProcs = _browserProcesses.Where(p => !p.HasExited && !beforeProcs.Contains(p)).ToList();')
  $mwcs = $mwcs.Replace('s.ScreenIndex, knownBefore)', 's.ScreenIndex)')
  # Simulate the pre-Task-2 pattern: single 4 s retry instead of
  # the re-tile loop, no failure stages, no per-window miss log,
  # no verified place, launch args without --new-window.
  $tilingMath = $tilingMath.Replace('ShouldKeepRetiling', 'XXXNoRetileXXX')
  $tilingMath = $tilingMath.Replace('RetileIntervalSeconds = 2', 'XXXNoIntervalXXX')
  $tilingMath = $tilingMath.Replace('StageNoNewWindowSameExe = "no-new-window-same-exe"', 'XXXNoStageXXX')
  $tilingMath = $tilingMath.Replace('public static string DescribeMiss(string who', 'XXXNoDescribeXXX')
  $tiling = $tiling.Replace('FindExternalWindowDetailed', 'XXXNoDetailedXXX')
  $tiling = $tiling.Replace('TileMixedDetailed', 'XXXNoDetailedTileXXX')
  $tiling = $tiling.Replace('RectLooksPlaced', 'XXXNoVerifyXXX')
  $mwcs = $mwcs.Replace('RetileCreationBatchAsync', 'XXXNoRetileLoopXXX')
  $mwcs = $mwcs.Replace('LogMissedCreationWindows', 'XXXNoMissLogXXX')
  $mwcs = $mwcs.Replace('TileMixedDetailed', 'XXXNoDetailedTileXXX')
  $browserSvc = $browserSvc.Replace('--new-window', 'XXXNoNewWindowXXX')
  $browserSvc = $browserSvc.Replace('ProfileDirFor(a)', 'XXXNoProfileDirXXX')
  $cdp = $cdp.Replace('--new-window', 'XXXNoNewWindowXXX')
  $cdp = $cdp.Replace('-no-remote', 'XXXNoNoRemoteXXX')
  # Simulate the pre-0.25 pattern: fresh claimed set every pass
  # (the finder can steal a placed sibling's window), size-only
  # place verification (a window that never moved counts as
  # placed), no manual-move check (the loop drags a user-arranged
  # window back to its tile).
  $tilingMath = $tilingMath.Replace('public static RetileDecision DecideRetile', 'XXXNoDecideXXX')
  $tilingMath = $tilingMath.Replace('public const int PlaceTolerancePx = 24;', 'XXXNoToleranceXXX')
  $tilingMath = $tilingMath.Replace('public static bool IsNearPosition', 'XXXNoNearXXX')
  $tiling = $tiling.Replace('foreach (var h in placedRects.Keys) claimed.Add(h);', 'XXXNoSeedXXX')
  $tiling = $tiling.Replace('IDictionary<IntPtr, System.Drawing.Rectangle>? placedRects = null, IDictionary<IntPtr, System.Drawing.Rectangle>? seenRects = null', 'XXXNoMemoryXXX')
  $tiling = $tiling.Replace('DecidePlace(h, target, placedRects, seenRects)', 'XXXNoDecidePlaceXXX')
  $tiling = $tiling.Replace('DecidePlace(hj, target, placedRects, seenRects)', 'XXXNoDecidePlaceXXX')
  $tiling = $tiling.Replace('TilingMath.IsNearPosition(', 'XXXNoNearXXX')
  $mwcs = $mwcs.Replace(', placedRects, seenRects', 'XXXNoMemoryXXX')
  $mwcs = $mwcs.Replace(', placedRects: placedRects, seenRects: seenRects', 'XXXNoMemoryXXX')
}

# Slices.
$bulkStart = $mwcs.Substring($mwcs.IndexOf('private async void BulkStartBtn_Click'))
$bulkStart = $bulkStart.Substring(0, $bulkStart.IndexOf("`n    private void FailBulkEntry"))
$tileBatch = $mwcs.Substring($mwcs.IndexOf('private void TileCreationBatch'))
$tileBatch = $tileBatch.Substring(0, $tileBatch.IndexOf("`n    private void StopAllBrowsersBtn_Click"))
$tileMixed = $tiling.Substring($tiling.IndexOf('public (int Applied, int Failed) TileMixed'))
$tileMixed = $tileMixed.Substring(0, $tileMixed.IndexOf("`n    // Browser kind -> process image name"))
$finder = $tiling.Substring($tiling.IndexOf('public static IntPtr FindExternalWindow'))
$finder = $finder.Substring(0, $finder.IndexOf("`n    // Restores a maximized/minimized window first"))
$restore = $tiling.Substring($tiling.IndexOf('private static bool RestoreAndPlace'))
$restore = $restore.Substring(0, $restore.IndexOf("`n    // Moves one external process window to its rect."))
$tileProcs = $tiling.Substring($tiling.IndexOf('public (int Applied, int Failed) TileProcesses'))
$tileProcs = $tileProcs.Substring(0, $tileProcs.IndexOf("`n    // Tiles a MIXED batch"))

# 1. TilingMath (pure): layout table + area rects + claim picking.
foreach ($pair in @('1 => new\(1, 1\)', '2 => new\(1, 2\)', '3 => new\(1, 3\)', '4 => new\(2, 2\)', '6 => new\(2, 3\)')) {
  if ($tilingMath -notmatch $pair) { $errors += "TilingMath.cs : LayoutForCount table missing '$pair' (2 -> 1x2, 3 -> 1x3, 4 -> 2x2, 5 -> 2x3 via GridFor)" }
}
if ($tilingMath -notmatch 'public static List<Rectangle> ComputeRects\(int count, int rows, int cols, int hSpace, int vSpace, int margin, Rectangle area\)') {
  $errors += "TilingMath.cs : ComputeRects must take an explicit work-area Rectangle (pure rect math, no Screen call inside)"
}
if ($tilingMath -notmatch 'public static IntPtr PickUnclaimed\(IReadOnlyList<IntPtr> candidates, HashSet<IntPtr> claimed, IReadOnlySet<IntPtr>\? knownBefore\)') {
  $errors += "TilingMath.cs : PickUnclaimed(candidates, claimed, knownBefore) missing (one window per tile, never twice)"
}

# 2. ONE layout system — the service delegates, no second switch.
if ($tiling -notmatch 'public static TilingMath\.Layout LayoutForCount\(int n\) => TilingMath\.LayoutForCount\(n\);') {
  $errors += "WindowTilingService.cs : LayoutForCount must delegate to TilingMath.LayoutForCount (one layout system, never a second one)"
}
if ($tiling -match '=> n switch') {
  $errors += "WindowTilingService.cs : a second layout switch lives in the service — LayoutForCount must delegate to TilingMath"
}
if ($tiling -match 'GridFor') {
  $errors += "WindowTilingService.cs : GridFor must live only in TilingMath (one layout system)"
}

# 3. Finder: signature + EnumWindows + wait/retry + descendants + fallback.
if ($tiling -notmatch 'public static IntPtr FindExternalWindow\(Process p, TimeSpan timeout, HashSet<IntPtr> claimed, IReadOnlySet<IntPtr>\? knownBefore\)') {
  $errors += "WindowTilingService.cs : FindExternalWindow(Process, TimeSpan timeout, claimed, knownBefore) missing"
}
if ($tiling -notmatch 'EnumWindows' -or $tiling -notmatch 'GetWindowThreadProcessId') {
  $errors += "WindowTilingService.cs : the finder must use EnumWindows + GetWindowThreadProcessId (MainWindowHandle alone misses launcher hand-offs)"
}
if ($tiling -notmatch 'ExternalWindowTimeout = TimeSpan\.FromSeconds\(5\)') {
  $errors += "WindowTilingService.cs : the finder needs a 5 s wait timeout (cold start takes seconds)"
}
if ($tiling -notmatch 'DateTime\.UtcNow \+ timeout' -or $tiling -notmatch 'Thread\.Sleep\(ExternalWindowPollMs\)') {
  $errors += "WindowTilingService.cs : the finder must poll until a deadline (wait + retry with timeout, not one shot)"
}
if ($tiling -notmatch 'Process32First' -or $tiling -notmatch 'DescendantPids\(p\.Id\)') {
  $errors += "WindowTilingService.cs : the finder must look in the launcher's child processes (Toolhelp32 — Edge/Chrome launchers exit)"
}
if ($finder -notmatch 'GetProcessesByName\(procName\)') {
  $errors += "WindowTilingService.cs : the finder needs the same-exe fallback (Firefox -new-window into a running instance), gated on knownBefore"
}

# 4. Restore + place: SW_RESTORE first, then SetWindowPos; TileMixed uses the finder.
if ($restore -notmatch 'ShowWindow\(hWnd, SW_RESTORE\)') {
  $errors += "WindowTilingService.cs : RestoreAndPlace must ShowWindow(SW_RESTORE) first (MoveWindow/SetWindowPos on a maximized window does nothing visible)"
}
if ($restore -notmatch 'SetWindowPos\(hWnd, IntPtr\.Zero, r\.X, r\.Y, r\.Width, r\.Height, SWP_NOZORDER \| SWP_SHOWWINDOW\)') {
  $errors += "WindowTilingService.cs : RestoreAndPlace must SetWindowPos the tile rect (SWP_NOZORDER | SWP_SHOWWINDOW)"
}
if ($restore -notmatch 'RectLooksPlaced\(hWnd, r\)') {
  $errors += "WindowTilingService.cs : RestoreAndPlace must VERIFY the place (RectLooksPlaced) — a window still ~full-screen after SetWindowPos is not placed (v0.17 Task 2)"
}
if ($tileMixed -notmatch 'FindExternalWindowDetailed\(procs\[i\]') {
  $errors += "WindowTilingService.cs : TileMixedDetailed must tile external procs through FindExternalWindowDetailed (not MainWindowHandle-only)"
}
if ($tileMixed -match 'TryMoveProcess\(procs\[i\]') {
  $errors += "WindowTilingService.cs : TileMixed must NOT use TryMoveProcess for batch procs anymore (MainWindowHandle-only is the bug)"
}

# 5. Bulk wiring: snapshot before launching, exited launchers kept, knownBefore through the first call, single opens mobile-sized (not tiled).
$snapAt = $bulkStart.IndexOf('SnapshotBrowserWindows')
$launchAt = $bulkStart.IndexOf('await StartBulkEntry(entry')
if ($snapAt -lt 0 -or $launchAt -lt 0 -or $snapAt -gt $launchAt) {
  $errors += "MainWindow.xaml.cs : BulkStartBtn_Click must snapshot pre-batch handles (SnapshotBrowserWindows) BEFORE launching the batch"
}
$batchProcsLine = ($bulkStart -split "`r?`n" | Where-Object { $_ -match 'var batchProcs =' }) -join ''
if ($batchProcsLine -match '!p\.HasExited') {
  $errors += "MainWindow.xaml.cs : batchProcs must NOT filter !p.HasExited — an exited launcher is still the launch record (Id + exe name) the finder uses"
}
if ($batchProcsLine -notmatch '!beforeProcs\.Contains\(p\)') {
  $errors += "MainWindow.xaml.cs : batchProcs must still exclude the pre-batch processes (only THIS batch gets tiled)"
}
if ($tileBatch -notmatch 'TileMixedDetailed\(procs, handles, layout\.Rows, layout\.Cols, s\.HorizontalSpacing, s\.VerticalSpacing, s\.WindowMargin, s\.ScreenIndex, knownBefore, mobileRects: true, placedRects: placedRects, seenRects: seenRects\)') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must call TileMixedDetailed on the first pass, passing knownBefore + the per-batch placedRects/seenRects memory"
}
if ($tileBatch -notmatch 'TileMixedDetailed\(procs, handles, layout\.Rows, layout\.Cols, s\.HorizontalSpacing, s\.VerticalSpacing, s\.WindowMargin, s\.ScreenIndex, knownBefore, mobileRects: true, placedRects: placedRects, seenRects: seenRects\)') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch first pass must tile mobile portrait (mobileRects: true) — the old wide grid is not phone-sized"
}
if ($tileBatch -match 'Task\.Delay\(4000\)') {
  $errors += "MainWindow.xaml.cs : the single 4 s retry is gone — TileCreationBatch must use the re-tile loop (RetileCreationBatchAsync), not Task.Delay(4000)"
}
if ($tileBatch -notmatch 'if \(total < 2\) return;') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must still return early when total < 2 (single create opens mobile-sized via the launch flags / built-in default instead — tiling still skipped below 2)"
}
if ($tileBatch -notmatch 'private void TileCreationBatch\(IReadOnlyList<System\.Diagnostics\.Process> procs, IReadOnlyList<BrowserWindow> windows, IReadOnlySet<IntPtr>\? knownBefore = null, IReadOnlyList<string>\? procLabels = null\)') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must take the knownBefore snapshot AND the procLabels (browser + account per proc, for the miss log)"
}
if ($bulkStart -notmatch 'TileCreationBatch\(batchProcs, batchWins, beforeHandles, batchLabels\)') {
  $errors += "MainWindow.xaml.cs : BulkStartBtn_Click must pass the batch labels (browser + email per external entry) to TileCreationBatch"
}

# 6. Built-in regression: handles still MoveWindow, TileWindowHandles + TileProcesses untouched.
if ($tileMixed -notmatch 'MoveWindow\(handles\[j\]') {
  $errors += "WindowTilingService.cs : TileMixed must still MoveWindow the built-in handles (built-in tiling regression)"
}
if ($tiling -notmatch 'public \(int Applied, int Failed\) TileWindowHandles') {
  $errors += "WindowTilingService.cs : TileWindowHandles missing (built-in tiling regression)"
}
if ($tileProcs -notmatch 'TryMoveProcess\(procs\[i\]') {
  $errors += "WindowTilingService.cs : TileProcesses (Multi-Window) must still use TryMoveProcess — this task touches the creation batch only"
}

# 7. Fail-safe: guarded, logged, never throws.
if ($tileBatch -notmatch 'catch \{ \}') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must stay try/catch-guarded (tiling never breaks creation)"
}
if ($tileBatch -notmatch 'Window positioning failed for') {
  $errors += "MainWindow.xaml.cs : a failed tile must be logged ('Window positioning failed for ...')"
}
$noThrow = $tileMixed + $finder
if ($noThrow -match '\bthrow\b') {
  $errors += "WindowTilingService.cs : TileMixed / FindExternalWindow must never throw (tiling is best-effort — log + continue)"
}

# 8. Both launch paths feed the batch.
if ($mwcs -notmatch 'if \(session\.Process != null\) _browserProcesses\.Add\(session\.Process\);') {
  $errors += "MainWindow.xaml.cs : the CDP session process must be added to _browserProcesses (or CDP bulk windows never reach the tiler)"
}
if ($mwcs -notmatch 'if \(proc != null\) _browserProcesses\.Add\(proc\);') {
  $errors += "MainWindow.xaml.cs : the Extension OpenAccount process must be added to _browserProcesses (or Extension bulk windows never reach the tiler)"
}

# 9. i18n: no new keys this task — the 4 files have identical key counts.
$counts = @{}
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  $counts[$lang] = ([regex]::Matches($dict, 'x:Key="')).Count
}
$distinct = ($counts.Values | Select-Object -Unique).Count
if ($distinct -ne 1) {
  $errors += "Strings : key counts differ across languages ($($counts['en'])/$($counts['ur'])/$($counts['bn'])/$($counts['es']) en/ur/bn/es — this task adds no keys)"
}

# 10. The code-path test links the REAL TilingMath.cs (no copy).
$testCsproj = Get-Content -Raw (Join-Path $Root 'tests/ExternalTilingTest/ExternalTilingTest.csproj')
if ($testCsproj -notmatch 'Services\\TilingMath\.cs') {
  $errors += "tests/ExternalTilingTest : the test project must link the real Services/TilingMath.cs (no copies)"
}

# 11. Re-tile loop (v0.17 Task 2): 2 s / 60 s / 30 attempts policy
#     + ShouldKeepRetiling, first pass + loop that retries ONLY the
#     unplaced windows, per-pass + final logs.
if ($tilingMath -notmatch 'public const int RetileIntervalSeconds = 2;') {
  $errors += "TilingMath.cs : RetileIntervalSeconds must be 2 (re-tile every 2 s)"
}
if ($tilingMath -notmatch 'public const int RetileWindowSeconds = 60;') {
  $errors += "TilingMath.cs : RetileWindowSeconds must be 60 (re-tile budget 60 s)"
}
if ($tilingMath -notmatch 'public const int MaxRetileAttempts = RetileWindowSeconds / RetileIntervalSeconds;') {
  $errors += "TilingMath.cs : MaxRetileAttempts must be RetileWindowSeconds / RetileIntervalSeconds (30)"
}
if ($tilingMath -notmatch 'public static bool ShouldKeepRetiling\(int placed, int total, int attemptsMade\)') {
  $errors += "TilingMath.cs : ShouldKeepRetiling(placed, total, attemptsMade) missing (the loop's stop condition, unit-tested)"
}
if ($tileBatch -notmatch 'RetileCreationBatchAsync\(procs, windows, knownBefore, procLabels, layout, placedProcs, placedHandles, missStages, missHandleStages, 1, placedRects, seenRects\)') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must hand the unplaced windows to RetileCreationBatchAsync (placed sets + per-batch placedRects/seenRects memory travel with it)"
}
if ($tileBatch -notmatch 'while \(TilingMath\.ShouldKeepRetiling\(placedProcs\.Count \+ placedHandles\.Count, placeableTotal, attemptsMade\)\)') {
  $errors += "MainWindow.xaml.cs : the re-tile loop must run while ShouldKeepRetiling(placed, placeableTotal, attemptsMade)"
}
if ($tileBatch -notmatch 'Task\.Delay\(TimeSpan\.FromSeconds\(TilingMath\.RetileIntervalSeconds\)\)') {
  $errors += "MainWindow.xaml.cs : the re-tile loop must delay RetileIntervalSeconds (2 s) between passes"
}
if ($tileBatch -notmatch 'TileMixedDetailed\(procs, hs, layout\.Rows, layout\.Cols, s\.HorizontalSpacing, s\.VerticalSpacing, s\.WindowMargin, s\.ScreenIndex, knownBefore, placedProcs, placedHandles, mobileRects: true, placedRects: placedRects, seenRects: seenRects\)') {
  $errors += "MainWindow.xaml.cs : each re-tile pass must call TileMixedDetailed with the placed sets as skip sets (only unplaced windows are retried)"
}
if ($tileBatch -notmatch 'TileMixedDetailed\(procs, hs, layout\.Rows, layout\.Cols, s\.HorizontalSpacing, s\.VerticalSpacing, s\.WindowMargin, s\.ScreenIndex, knownBefore, placedProcs, placedHandles, mobileRects: true, placedRects: placedRects, seenRects: seenRects\)') {
  $errors += "MainWindow.xaml.cs : each re-tile pass must keep the mobile portrait rects (mobileRects: true) — a retried window keeps its phone-sized tile"
}
if ($tileBatch -notmatch 're-tile pass \{attemptsMade\}/\{TilingMath\.MaxRetileAttempts\}') {
  $errors += "MainWindow.xaml.cs : each re-tile pass must be logged ('re-tile pass N/30')"
}
if ($tileBatch -notmatch 'after \{TilingMath\.RetileWindowSeconds\}s of re-tiling') {
  $errors += "MainWindow.xaml.cs : the loop must log a final verdict after the full RetileWindowSeconds budget"
}

# 12. Failure stages (v0.17 Task 2): finder reports the furthest
#     step reached, TileMixedDetailed reports per-window outcomes,
#     every missed window is logged with browser + account + cause.
if ($tiling -notmatch 'public static \(IntPtr Handle, string FailureStage\) FindExternalWindowDetailed\(Process p, TimeSpan timeout, HashSet<IntPtr> claimed, IReadOnlySet<IntPtr>\? knownBefore\)') {
  $errors += "WindowTilingService.cs : FindExternalWindowDetailed(Process, TimeSpan timeout, claimed, knownBefore) must return (Handle, FailureStage)"
}
foreach ($stage in @('StageProcessExited = "process-exited"', 'StageNoWindowForPid = "no-window-for-pid"', 'StageNoChildWindow = "no-child-window"', 'StageNoNewWindowSameExe = "no-new-window-same-exe"', 'StageRestoreFailed = "restore-failed"', 'StagePlaceFailed = "place-failed"')) {
  if ($tilingMath -notmatch [regex]::Escape($stage)) {
    $errors += "TilingMath.cs : failure stage missing '$stage' (the finder/placer must say where it died)"
  }
}
if ($tiling -notmatch 'public sealed record TileAttempt\(Process\? Proc, IntPtr Handle, bool Placed, string\? FailureReason\)') {
  $errors += "WindowTilingService.cs : TileAttempt(Proc, Handle, Placed, FailureReason) missing (per-window outcome for the miss log)"
}
if ($tiling -notmatch 'public \(int Applied, int Failed, List<TileAttempt> Attempts\) TileMixedDetailed\(') {
  $errors += "WindowTilingService.cs : TileMixedDetailed must return (Applied, Failed, Attempts)"
}
if ($tilingMath -notmatch 'public static string DescribeMiss\(string who, int pid, string stage\)') {
  $errors += "TilingMath.cs : DescribeMiss(who, pid, stage) missing (one loggable line per missed window: browser + account + pid + cause)"
}
if ($tileBatch -notmatch 'LogMissedCreationWindows\(attempts, procs, procLabels, handles, handleLabels, 1\)') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must log the missed windows of the first pass (LogMissedCreationWindows)"
}
if ($tileBatch -notmatch 'DescribeMiss\(who, pid,') {
  $errors += "MainWindow.xaml.cs : the miss log must use TilingMath.DescribeMiss (browser + account + pid + stage)"
}

# 13. Launch paths verified (v0.17 Task 2): per-entry profile dir
#     + --new-window on both bulk launches; no fresh throwaway dir
#     per window on the Extension path.
$openAccount = $browserSvc.Substring($browserSvc.IndexOf('public Process? OpenAccount'))
$openAccount = $openAccount.Substring(0, $openAccount.IndexOf("`n    // Opens one installed browser to a URL"))
if ($openAccount -notmatch 'ProfileDirFor\(a\)') {
  $errors += "BrowserService.cs : OpenAccount must launch in the per-account profile dir (ProfileDirFor) — a running browser must not absorb the launch"
}
if ($openAccount -notmatch '--new-window') {
  $errors += "BrowserService.cs : OpenAccount must pass --new-window (a separate window, never the running browser's)"
}
if ($openAccount -match 'Guid\.NewGuid') {
  $errors += "BrowserService.cs : OpenAccount must NOT take a fresh throwaway profile per window (a fresh profile has no extension installed — no auto-fill)"
}
$launchAttempt = $cdp.Substring($cdp.IndexOf('private async Task<string> LaunchAttemptAsync'))
$launchAttempt = $launchAttempt.Substring(0, $launchAttempt.IndexOf("`n    // Starts the browser process for one attempt"))
if ($launchAttempt -notmatch '--user-data-dir' -or $launchAttempt -notmatch 'attemptDir') {
  $errors += "CdpBrowserService.cs : LaunchAttemptAsync must launch in its reserved per-window profile dir (--user-data-dir=<attemptDir>)"
}
if ($launchAttempt -notmatch '--new-window') {
  $errors += "CdpBrowserService.cs : LaunchAttemptAsync must pass --new-window"
}
if ($launchAttempt -notmatch '-no-remote') {
  $errors += "CdpBrowserService.cs : LaunchAttemptAsync must pass -no-remote for Firefox (a running Firefox absorbs the launch otherwise)"
}

# 14. Manual-move respect (v0.25, Item 5): the re-tile loop must
#     NOT fight a window the user dragged, and the finder must
#     never steal a placed sibling's window. Pure policy in
#     TilingMath (DecideRetile + IsNearPosition + PlaceTolerancePx);
#     TileMixedDetailed seeds claimed with already-placed handles,
#     asks DecideRetile before moving, and records verified places
#     in placedRects / observations in seenRects; MainWindow creates
#     ONE placedRects/seenRects pair per batch and passes it to the
#     first pass AND the re-tile loop; RectLooksPlaced checks the
#     window's POSITION on its tile, not just its size (a window
#     that never moved off the centred launch default used to count
#     as "placed" on size alone).
if ($tilingMath -notmatch 'public const int PlaceTolerancePx = 24;') {
  $errors += "TilingMath.cs : PlaceTolerancePx must be 24 (the 'on its tile' slack for the manual-move check)"
}
if ($tilingMath -notmatch 'public static bool IsNearPosition\(Rectangle current, Rectangle target, int tolerance\)') {
  $errors += "TilingMath.cs : IsNearPosition(current, target, tolerance) missing (position-only 'on its tile' check)"
}
if ($tilingMath -notmatch 'public enum RetileDecision \{ Place, AlreadyThere, UserMoved \}') {
  $errors += "TilingMath.cs : RetileDecision enum (Place / AlreadyThere / UserMoved) missing"
}
if ($tilingMath -notmatch 'public static RetileDecision DecideRetile\(Rectangle current, Rectangle assigned, Rectangle\? lastPlaced, Rectangle\? lastSeen, int tolerance\)') {
  $errors += "TilingMath.cs : DecideRetile(current, assigned, lastPlaced, lastSeen, tolerance) missing (the pure re-tile decision)"
}
if ($tiling -notmatch 'IDictionary<IntPtr, System\.Drawing\.Rectangle>\? placedRects = null, IDictionary<IntPtr, System\.Drawing\.Rectangle>\? seenRects = null\)') {
  $errors += "WindowTilingService.cs : TileMixedDetailed must take the per-batch placedRects / seenRects memory (handle -> tile / last-seen rect)"
}
if ($tiling -notmatch 'foreach \(var h in placedRects\.Keys\) claimed\.Add\(h\);') {
  $errors += "WindowTilingService.cs : TileMixedDetailed must seed claimed with the already-placed handles (placedRects keys) — otherwise an unplaced proc's finder can steal a placed sibling's window"
}
if ($tiling -notmatch 'DecidePlace\(h, target, placedRects, seenRects\)') {
  $errors += "WindowTilingService.cs : TileMixedDetailed must ask DecidePlace before moving an external window (manual-move respect)"
}
if ($tiling -notmatch 'DecidePlace\(hj, target, placedRects, seenRects\)') {
  $errors += "WindowTilingService.cs : TileMixedDetailed must ask DecidePlace before moving a built-in window too"
}
if ($restore -notmatch 'TilingMath\.IsNearPosition\(') {
  $errors += "WindowTilingService.cs : RectLooksPlaced must check the window's POSITION on its tile (IsNearPosition) — a size-only check passes a window that never moved off the centred launch default"
}
if ($tileBatch -notmatch 'var placedRects = new Dictionary<IntPtr, System\.Drawing\.Rectangle>\(\);') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must create ONE placedRects dict per batch (handle -> verified tile)"
}
if ($tileBatch -notmatch 'var seenRects = new Dictionary<IntPtr, System\.Drawing\.Rectangle>\(\);') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must create ONE seenRects dict per batch (handle -> last-seen rect)"
}
if ($tileBatch -notmatch 'TileMixedDetailed\(procs, handles, layout\.Rows, layout\.Cols, s\.HorizontalSpacing, s\.VerticalSpacing, s\.WindowMargin, s\.ScreenIndex, knownBefore, mobileRects: true, placedRects: placedRects, seenRects: seenRects\)') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch first pass must pass placedRects + seenRects to TileMixedDetailed"
}
if ($tileBatch -notmatch 'TileMixedDetailed\(procs, hs, layout\.Rows, layout\.Cols, s\.HorizontalSpacing, s\.VerticalSpacing, s\.WindowMargin, s\.ScreenIndex, knownBefore, placedProcs, placedHandles, mobileRects: true, placedRects: placedRects, seenRects: seenRects\)') {
  $errors += "MainWindow.xaml.cs : each re-tile pass must pass the SAME placedRects + seenRects (per-batch memory, never a fresh pair per pass)"
}
if ($tileBatch -notmatch 'RetileCreationBatchAsync\(procs, windows, knownBefore, procLabels, layout, placedProcs, placedHandles, missStages, missHandleStages, 1, placedRects, seenRects\)') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must hand placedRects + seenRects to RetileCreationBatchAsync with the placed sets"
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-external-tiling NEGATIVE TEST FAILED: script passed on the pre-Task-7 / pre-Task-2 pattern'; exit 1 }
  Write-Host "check-external-tiling negative test OK (script correctly fails on the pre-Task-7 / pre-Task-2 / pre-0.25 pattern: $($errors.Count) error(s))."
  exit 0
}

if ($errors.Count -gt 0) {
  Write-Host "check-external-tiling FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-external-tiling OK (TilingMath pure layout/rects/claim, one layout system, EnumWindows + Toolhelp32 descendants + same-exe fallback with 5 s wait/retry, SW_RESTORE + SetWindowPos with verified place, pre-batch snapshot, exited launchers kept in the batch, knownBefore through the first TileMixedDetailed call, re-tile loop 2 s / 60 s / 30 attempts retrying only unplaced windows, per-window failure stages + browser/account/pid miss log, launch paths verified per-entry profile + --new-window on both paths, single opens mobile-sized via launch flags / built-in default (tiling still skipped below 2), creation batch tiles mobile portrait 1xN, built-in/Multi-Window untouched, best-effort log + continue, CDP + Extension both feed _browserProcesses, i18n $($counts['en']) keys x 4 identical, test links real TilingMath.cs, manual-move respect (v0.25 Item 5: claimed seeded with placed handles, DecideRetile before every move, position-verified place, 360x780 tiles))."
