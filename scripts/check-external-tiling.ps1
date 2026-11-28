# External-browser tiling gate (v0.16 Task 7).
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
# Negative test: run with -Negative to verify the script FAILS on
# the pre-Task-7 pattern (MainWindowHandle-only, no restore, no
# snapshot, exited launchers filtered out of the batch).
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
if ($tileMixed -notmatch 'FindExternalWindow\(procs\[i\]') {
  $errors += "WindowTilingService.cs : TileMixed must tile external procs through FindExternalWindow (not MainWindowHandle-only)"
}
if ($tileMixed -match 'TryMoveProcess\(procs\[i\]') {
  $errors += "WindowTilingService.cs : TileMixed must NOT use TryMoveProcess for batch procs anymore (MainWindowHandle-only is the bug)"
}

# 5. Bulk wiring: snapshot before launching, exited launchers kept, knownBefore through both calls, single stays full.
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
if ($tileBatch -notmatch 'TileMixed\(procs, handles, layout\.Rows, layout\.Cols, s\.HorizontalSpacing, s\.VerticalSpacing, s\.WindowMargin, s\.ScreenIndex, knownBefore\)') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must pass knownBefore to the first TileMixed call"
}
if ($tileBatch -notmatch 'TileMixed\(retryProcs, h2, layout\.Rows, layout\.Cols, s\.HorizontalSpacing, s\.VerticalSpacing, s\.WindowMargin, s\.ScreenIndex, knownBefore\)') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must pass knownBefore to the 4 s retry TileMixed call too"
}
if ($tileBatch -notmatch 'if \(total < 2\) return;') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must still return early when total < 2 (single create stays full-window)"
}
if ($tileBatch -notmatch 'TileCreationBatch\(IReadOnlyList<System\.Diagnostics\.Process> procs, IReadOnlyList<BrowserWindow> windows, IReadOnlySet<IntPtr>\? knownBefore = null\)') {
  $errors += "MainWindow.xaml.cs : TileCreationBatch must take the knownBefore snapshot parameter"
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

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-external-tiling NEGATIVE TEST FAILED: script passed on the pre-Task-7 pattern'; exit 1 }
  Write-Host "check-external-tiling negative test OK (script correctly fails on the pre-Task-7 pattern: $($errors.Count) error(s))."
  exit 0
}

if ($errors.Count -gt 0) {
  Write-Host "check-external-tiling FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-external-tiling OK (TilingMath pure layout/rects/claim, one layout system, EnumWindows + Toolhelp32 descendants + same-exe fallback with 5 s wait/retry, SW_RESTORE + SetWindowPos, pre-batch snapshot, exited launchers kept in the batch, knownBefore through both TileMixed calls, single stays full-window, built-in/Multi-Window untouched, best-effort log + continue, CDP + Extension both feed _browserProcesses, i18n $($counts['en']) keys x 4 identical, test links real TilingMath.cs)."
