using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace OutlookAccountManager.Services;

// Tiles windows on the real work area (taskbar-aware, never off-screen).
// 1 = full area, 2 = side-by-side, 3 = one row, 4 = 2x2, 6 = 3x2.
// Custom rows/columns/spacing/margins and screen selection are supported.
// Layout + rect math live in TilingMath (pure, Linux-tested) — this
// class is only the Win32 shell around it, so there is exactly ONE
// layout system (LayoutForCount delegates, never a second switch).
// v0.21 (Item 3): the CREATION batch tiles mobile portrait instead
// (TileMixedDetailed mobileRects: one row of 360x780 portrait tiles
// via TilingMath.ComputeMobileRects) — the Multi-Window manual
// layouts above are the user's explicit choices and stay as-is.
public sealed class WindowTilingService
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int w, int h, bool repaint);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int SW_RESTORE = 9;
    private const uint SW_SHOWMAXIMIZED = 3;
    private const uint SW_SHOWMINIMIZED = 2;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint TH32CS_SNAPPROCESS = 0x00000002;

    // How long to wait for ONE external browser window to appear
    // (cold start on a fresh profile is slow; the batch already
    // staggered launches by 4 s, so this is the tail, not the norm).
    // Poll every 250 ms so a fast window tiles at once.
    private static readonly TimeSpan ExternalWindowTimeout = TimeSpan.FromSeconds(5);
    private const int ExternalWindowPollMs = 250;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public uint length;
        public uint flags;
        public uint showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    // ONE layout system: delegates to TilingMath (pure, tested).
    public static TilingMath.Layout LayoutForCount(int n) => TilingMath.LayoutForCount(n);

    public System.Drawing.Rectangle WorkArea(int screenIndex)
    {
        var screens = Screen.AllScreens;
        var s = (screenIndex >= 0 && screenIndex < screens.Length) ? screens[screenIndex] : Screen.PrimaryScreen!;
        return s.WorkingArea;
    }

    public List<System.Drawing.Rectangle> ComputeRects(int count, int rows, int cols, int hSpace, int vSpace, int margin, int screenIndex)
        => TilingMath.ComputeRects(count, rows, cols, hSpace, vSpace, margin, WorkArea(screenIndex));

    // v0.21 (Item 3): mobile portrait rects for the creation batch —
    // one row of 360x780 (capped) portrait tiles, centred.
    public List<System.Drawing.Rectangle> ComputeMobileRects(int count, int hSpace, int vSpace, int margin, int screenIndex)
        => TilingMath.ComputeMobileRects(count, hSpace, vSpace, margin, WorkArea(screenIndex));

    public (int Applied, int Failed) TileProcesses(IReadOnlyList<Process> procs, int rows, int cols, int hSpace, int vSpace, int margin, int screenIndex)
    {
        var rects = ComputeRects(procs.Count, rows, cols, hSpace, vSpace, margin, screenIndex);
        int ok = 0, fail = 0;
        for (int i = 0; i < procs.Count && i < rects.Count; i++)
        {
            if (TryMoveProcess(procs[i], rects[i])) ok++; else fail++;
        }
        return (ok, fail);
    }

    // Tiles a MIXED batch (external processes + in-app WPF windows) on ONE
    // shared layout — processes first, then window handles. (TileProcesses
    // and TileWindowHandles each compute their own rects, so calling them
    // separately would overlap when both lists are non-empty.) Used by
    // bulk creation: one batch = one layout (2 → 1x2, 3 → 1x3, 4 → 2x2,
    // 5 → 2x3 via LayoutForCount), so every creation window is a mini
    // tiled window, visible at the same time like Multi-Window.
    //
    // v0.16 (Task 7) — external windows actually tile now. The old
    // TryMoveProcess path only read Process.MainWindowHandle once (+1
    // x 600 ms retry) and MoveWindow'd it, which failed for external
    // browsers three ways: (1) LAUNCHER HANDOFF: Edge/Chrome/Firefox
    // Process.Start returns a launcher that EXITS (its
    // MainWindowHandle is dead forever — the real window belongs to a
    // child process, or, for Firefox -new-window into a running
    // instance, to a PID this launch never owned); (2) MAXIMIZED:
    // browsers restore maximized, and MoveWindow on a maximized
    // window has no visible effect — it must be restored first;
    // (3) SLOW START: a cold browser can take seconds to show a
    // window. External processes therefore go through
    // FindExternalWindow (wait + retry with timeout: MainWindowHandle
    // -> EnumWindows by PID -> child processes via Toolhelp32 ->
    // any NEW window of the same browser exe, told apart from
    // pre-existing windows by the knownBefore snapshot) and then
    // RestoreAndPlace (SW_RESTORE when maximized/minimized, then
    // SetWindowPos on the work-area rect). Built-in handles are
    // unchanged (MoveWindow, as before). Tiling is best-effort: a
    // window that never appears counts as Failed, is logged by the
    // caller, and creation carries on — tiling never throws.
    //
    // v0.17 (Task 2): TileMixed delegates to TileMixedDetailed,
    // which reports per window WHY it missed (finder stage, e.g.
    // no-new-window-same-exe, or place stage, e.g.
    // restore-failed) and can skip windows the re-tile loop already
    // placed — the caller retries only the unplaced ones, every 2 s
    // for up to 60 s, instead of once after 4 s.
    public (int Applied, int Failed) TileMixed(IReadOnlyList<Process> procs, IReadOnlyList<IntPtr> handles, int rows, int cols, int hSpace, int vSpace, int margin, int screenIndex, IReadOnlySet<IntPtr>? knownBefore = null)
    {
        var (ok, fail, _) = TileMixedDetailed(procs, handles, rows, cols, hSpace, vSpace, margin, screenIndex, knownBefore);
        return (ok, fail);
    }

    // One attempt per window: the process (null for a built-in
    // handle), the handle found (Zero when none appeared), whether
    // it landed on its tile, and the failure stage when it did not
    // (TilingMath stage — the step the find / place died on).
    public sealed record TileAttempt(Process? Proc, IntPtr Handle, bool Placed, string? FailureReason);

    // TileMixed with per-window outcomes. skipProcs / skipHandles
    // are windows the re-tile loop already placed: their rects
    // still count (the layout is computed for the FULL batch, so a
    // retried window keeps its own tile, never the first tile),
    // but they are not searched or moved again. Attempts only
    // covers windows actually tried this pass. mobileRects (v0.21,
    // Item 3): the creation batch tiles mobile portrait — one row
    // of 360x780 (capped) tiles via ComputeMobileRects instead of
    // the rows x cols grid; rows/cols are then only the log shape
    // (1 x total). placedRects / seenRects (v0.25, Item 5) are the
    // per-batch memory the caller creates once and passes to the
    // first pass AND every re-tile pass: placedRects maps a handle
    // to the tile rect it was VERIFIED on (so the finder can never
    // steal it for another proc, and a window the user dragged
    // away from its tile is left alone), seenRects maps a handle
    // to the rect it was last observed at without being placed
    // (so a window that moved since we last saw it — the user
    // arranged it — is left alone too). Both are updated in place.
    // Never throws.
    public (int Applied, int Failed, List<TileAttempt> Attempts) TileMixedDetailed(IReadOnlyList<Process> procs, IReadOnlyList<IntPtr> handles, int rows, int cols, int hSpace, int vSpace, int margin, int screenIndex, IReadOnlySet<IntPtr>? knownBefore = null, IReadOnlySet<Process>? skipProcs = null, IReadOnlySet<IntPtr>? skipHandles = null, bool mobileRects = false, IDictionary<IntPtr, System.Drawing.Rectangle>? placedRects = null, IDictionary<IntPtr, System.Drawing.Rectangle>? seenRects = null)
    {
        int total = procs.Count + handles.Count;
        var rects = mobileRects
            ? ComputeMobileRects(total, hSpace, vSpace, margin, screenIndex)
            : ComputeRects(total, rows, cols, hSpace, vSpace, margin, screenIndex);
        int ok = 0, fail = 0;
        var attempts = new List<TileAttempt>();
        var claimed = new HashSet<IntPtr>();
        // v0.25 (Item 5): the finder MUST NOT steal a window this
        // batch already placed for another proc. claimed used to be
        // fresh every pass, so an unplaced proc's same-exe fallback
        // could return a placed sibling's window, move it to its
        // own tile and be marked "placed" — the loop then stopped
        // with the other window never tiled (still sitting at the
        // centred launch default, on top of its sibling). Seeding
        // claimed with every already-placed handle (placedRects'
        // keys — one entry per verified place, external + built-in
        // — plus the skipped built-in handles) closes that hole:
        // the finder can only ever return a window nobody owns yet.
        if (skipHandles != null) foreach (var h in skipHandles) claimed.Add(h);
        if (placedRects != null) foreach (var h in placedRects.Keys) claimed.Add(h);
        for (int i = 0; i < procs.Count && i < rects.Count; i++)
        {
            if (skipProcs != null && skipProcs.Contains(procs[i])) continue;
            try
            {
                var (h, stage) = FindExternalWindowDetailed(procs[i], ExternalWindowTimeout, claimed, knownBefore);
                if (h == IntPtr.Zero) { fail++; attempts.Add(new TileAttempt(procs[i], IntPtr.Zero, false, stage)); continue; }
                claimed.Add(h);
                var target = rects[i];
                // v0.25 (Item 5): ask where the window IS before
                // moving it (TilingMath.DecideRetile) — a window
                // already on its tile is not moved, and a window
                // the user dragged away is left alone and counts
                // as settled, so the re-tile loop cannot fight a
                // manual move. Only a first sighting, or a window
                // still sitting where we last saw it, is (re-)placed.
                var (decision, current) = DecidePlace(h, target, placedRects, seenRects);
                if (decision != TilingMath.RetileDecision.Place)
                {
                    ok++; attempts.Add(new TileAttempt(procs[i], h, true, null));
                    if (decision == TilingMath.RetileDecision.AlreadyThere && placedRects != null) placedRects[h] = target;
                    continue;
                }
                if (current.HasValue && seenRects != null) seenRects[h] = current.Value;
                if (RestoreAndPlace(h, target, out var placeStage)) { ok++; attempts.Add(new TileAttempt(procs[i], h, true, null)); if (placedRects != null) placedRects[h] = target; }
                else { fail++; attempts.Add(new TileAttempt(procs[i], h, false, placeStage)); }
            }
            catch { fail++; attempts.Add(new TileAttempt(procs[i], IntPtr.Zero, false, TilingMath.StageUnknown)); }
        }
        for (int j = 0; j < handles.Count && procs.Count + j < rects.Count; j++)
        {
            if (skipHandles != null && skipHandles.Contains(handles[j])) continue;
            try
            {
                var hj = handles[j];
                var target = rects[procs.Count + j];
                var (decision, current) = DecidePlace(hj, target, placedRects, seenRects);
                if (decision != TilingMath.RetileDecision.Place)
                {
                    ok++; attempts.Add(new TileAttempt(null, hj, true, null));
                    if (decision == TilingMath.RetileDecision.AlreadyThere && placedRects != null) placedRects[hj] = target;
                    continue;
                }
                if (current.HasValue && seenRects != null) seenRects[hj] = current.Value;
                if (MoveWindow(handles[j], target.X, target.Y, target.Width, target.Height, true)) { ok++; attempts.Add(new TileAttempt(null, handles[j], true, null)); if (placedRects != null) placedRects[handles[j]] = target; }
                else { fail++; attempts.Add(new TileAttempt(null, handles[j], false, TilingMath.StagePlaceFailed)); }
            }
            catch { fail++; attempts.Add(new TileAttempt(null, handles[j], false, TilingMath.StagePlaceFailed)); }
        }
        return (ok, fail, attempts);
    }

    // Browser kind -> process image name (no .exe). BuiltIn has no
    // process and maps to null.
    private static string? ProcessNameForBrowserKind(string kind) => kind switch
    {
        "Edge" => "msedge",
        "Chrome" => "chrome",
        "Firefox" => "firefox",
        _ => null
    };

    // Visible top-level windows of the given browser kinds, BEFORE a
    // batch launches — the "already existed" set the fallback must
    // never claim as a batch window.
    public static HashSet<IntPtr> SnapshotBrowserWindows(IReadOnlyCollection<string> browserKinds)
    {
        var result = new HashSet<IntPtr>();
        try
        {
            foreach (var kind in browserKinds)
            {
                var name = ProcessNameForBrowserKind(kind);
                if (name == null) continue;
                Process[] procs;
                try { procs = Process.GetProcessesByName(name); } catch { continue; }
                foreach (var p in procs)
                {
                    try { foreach (var h in TopLevelWindowsForPid(p.Id)) result.Add(h); }
                    catch { }
                }
            }
        }
        catch { }
        return result;
    }

    // All visible top-level (non-tool, non-zero-size) windows owned by
    // one PID. Never throws.
    private static List<IntPtr> TopLevelWindowsForPid(int pid)
    {
        var found = new List<IntPtr>();
        try
        {
            EnumWindows((hWnd, _) =>
            {
                try
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    if (GetParent(hWnd) != IntPtr.Zero) return true;
                    if ((GetWindowLong(hWnd, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) return true;
                    GetWindowThreadProcessId(hWnd, out var wpid);
                    if ((int)wpid != pid) return true;
                    if (!GetWindowRect(hWnd, out var r)) return true;
                    if (r.Right - r.Left <= 0 || r.Bottom - r.Top <= 0) return true;
                    found.Add(hWnd);
                }
                catch { }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return found;
    }

    // Every descendant PID of one process (Toolhelp32 snapshot — the
    // parent PID is still recorded after the parent exits, so a dead
    // launcher's browser child is still found). Never throws.
    private static List<int> DescendantPids(int pid)
    {
        var result = new List<int>();
        var snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == new IntPtr(-1)) return result;
        var children = new Dictionary<int, List<int>>();
        try
        {
            var pe = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            if (!Process32First(snapshot, ref pe)) return result;
            do
            {
                var parent = (int)pe.th32ParentProcessID;
                var child = (int)pe.th32ProcessID;
                if (!children.TryGetValue(parent, out var list)) children[parent] = list = new List<int>();
                list.Add(child);
            } while (Process32Next(snapshot, ref pe));
        }
        catch { return result; }
        finally { try { CloseHandle(snapshot); } catch { } }
        var queue = new Queue<int>();
        var seen = new HashSet<int> { pid };
        if (children.TryGetValue(pid, out var first)) foreach (var c in first) queue.Enqueue(c);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (!seen.Add(cur)) continue;
            result.Add(cur);
            if (children.TryGetValue(cur, out var next)) foreach (var c in next) queue.Enqueue(c);
        }
        return result;
    }

    // Finds the top-level window of one launched external browser,
    // waiting for it (cold start): MainWindowHandle first, then
    // EnumWindows by PID, then the child processes the launcher
    // handed off to (Edge/Chrome's launcher exits — its
    // MainWindowHandle is dead forever), then — only with a pre-batch
    // snapshot — any NEW window of the same browser exe (Firefox
    // -new-window into a running instance opens its window under a
    // PID this launch never owned). claimed keeps one batch from
    // tiling the same window twice; knownBefore keeps pre-existing
    // windows out. Returns IntPtr.Zero on timeout; never throws.
    public static IntPtr FindExternalWindow(Process p, TimeSpan timeout, HashSet<IntPtr> claimed, IReadOnlySet<IntPtr>? knownBefore)
    {
        var (h, _) = FindExternalWindowDetailed(p, timeout, claimed, knownBefore);
        return h;
    }

    // Same search, but also says WHERE it died: the returned stage
    // is "" when a window was found, else the furthest step reached
    // with no result — process-exited, no-window-for-pid,
    // no-child-window, or no-new-window-same-exe (TilingMath
    // stages). The caller logs that stage per window instead of
    // silently skipping it. Returns (Zero, stage) on timeout;
    // never throws.
    public static (IntPtr Handle, string FailureStage) FindExternalWindowDetailed(Process p, TimeSpan timeout, HashSet<IntPtr> claimed, IReadOnlySet<IntPtr>? knownBefore)
    {
        string procName;
        try { procName = p.ProcessName; } catch { procName = ""; }
        var deadline = DateTime.UtcNow + timeout;
        var stage = TilingMath.StageProcessExited;
        while (true)
        {
            try
            {
                var exited = false;
                try { p.Refresh(); exited = p.HasExited; } catch { exited = true; }
                if (!exited)
                {
                    IntPtr h;
                    try { h = p.MainWindowHandle; } catch { h = IntPtr.Zero; }
                    if (h != IntPtr.Zero)
                    {
                        var pick = TilingMath.PickUnclaimed(new[] { h }, claimed, knownBefore);
                        if (pick != IntPtr.Zero) return (pick, "");
                    }
                    var pickOwn = TilingMath.PickUnclaimed(TopLevelWindowsForPid(p.Id), claimed, knownBefore);
                    if (pickOwn != IntPtr.Zero) return (pickOwn, "");
                    stage = TilingMath.StageNoWindowForPid;
                }
                // Launcher handoff: the real browser is a child process.
                var sawChild = false;
                foreach (var childPid in DescendantPids(p.Id))
                {
                    try
                    {
                        var child = Process.GetProcessById(childPid);
                        if (!string.IsNullOrEmpty(procName) && !child.ProcessName.Equals(procName, StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    catch { continue; }
                    sawChild = true;
                    var pickChild = TilingMath.PickUnclaimed(TopLevelWindowsForPid(childPid), claimed, knownBefore);
                    if (pickChild != IntPtr.Zero) return (pickChild, "");
                }
                if (sawChild) stage = TilingMath.StageNoChildWindow;
                else if (exited) stage = TilingMath.StageProcessExited;
                // Firefox remoting: the window lives under a
                // pre-existing process of the same exe.
                if (knownBefore != null && !string.IsNullOrEmpty(procName))
                {
                    try
                    {
                        foreach (var other in Process.GetProcessesByName(procName))
                        {
                            var pickOther = TilingMath.PickUnclaimed(TopLevelWindowsForPid(other.Id), claimed, knownBefore);
                            if (pickOther != IntPtr.Zero) return (pickOther, "");
                        }
                    }
                    catch { }
                    stage = TilingMath.StageNoNewWindowSameExe;
                }
            }
            catch { }
            if (DateTime.UtcNow >= deadline) return (IntPtr.Zero, stage);
            Thread.Sleep(ExternalWindowPollMs);
        }
    }

    // Restores a maximized/minimized window first (MoveWindow /
    // SetWindowPos on a maximized window has no visible effect),
    // then places it on its tile rect. Never throws.
    private static bool RestoreAndPlace(IntPtr hWnd, System.Drawing.Rectangle r)
        => RestoreAndPlace(hWnd, r, out _);

    // Same, but says WHY it failed: "" on success, else a
    // TilingMath place stage (restore-failed / place-failed). The
    // place is VERIFIED: after SetWindowPos the rect must actually
    // sit on the tile — a window still ~full-screen after placing
    // is not placed (that is the reported bug: full-screen instead
    // of mini tiled). A maximized window ignores SetWindowPos, so
    // on a bad rect it restores once more and places again before
    // giving up; the re-tile loop then retries it on the next pass.
    private static bool RestoreAndPlace(IntPtr hWnd, System.Drawing.Rectangle r, out string stage)
    {
        stage = "";
        try
        {
            var wp = new WINDOWPLACEMENT { length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (GetWindowPlacement(hWnd, ref wp) && (wp.showCmd == SW_SHOWMAXIMIZED || wp.showCmd == SW_SHOWMINIMIZED))
                ShowWindow(hWnd, SW_RESTORE);
            if (!SetWindowPos(hWnd, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, SWP_NOZORDER | SWP_SHOWWINDOW))
            {
                stage = TilingMath.StagePlaceFailed;
                return false;
            }
            if (RectLooksPlaced(hWnd, r)) return true;
            ShowWindow(hWnd, SW_RESTORE);
            if (!SetWindowPos(hWnd, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, SWP_NOZORDER | SWP_SHOWWINDOW))
            {
                stage = TilingMath.StagePlaceFailed;
                return false;
            }
            if (RectLooksPlaced(hWnd, r)) return true;
            stage = IsMaximizedOrMinimized(hWnd) ? TilingMath.StageRestoreFailed : TilingMath.StagePlaceFailed;
            return false;
        }
        catch { stage = TilingMath.StagePlaceFailed; return false; }
    }

    // True when the window still reports maximized/minimized.
    private static bool IsMaximizedOrMinimized(IntPtr hWnd)
    {
        try
        {
            var wp = new WINDOWPLACEMENT { length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>() };
            return GetWindowPlacement(hWnd, ref wp) && (wp.showCmd == SW_SHOWMAXIMIZED || wp.showCmd == SW_SHOWMINIMIZED);
        }
        catch { return false; }
    }

    // Current on-screen rect of a window (null when it is gone or
    // unreadable — the caller then just tries the move, which
    // fails gracefully). Never throws.
    private static System.Drawing.Rectangle? CurrentRect(IntPtr hWnd)
    {
        try
        {
            if (!GetWindowRect(hWnd, out var w)) return null;
            if (w.Right <= w.Left || w.Bottom <= w.Top) return null;
            return new System.Drawing.Rectangle(w.Left, w.Top, w.Right - w.Left, w.Bottom - w.Top);
        }
        catch { return null; }
    }

    // v0.25 (Item 5): should this pass move this window at all?
    // Asks TilingMath.DecideRetile against the per-batch memory:
    // placedRects (handle -> rect it was VERIFIED on) and
    // seenRects (handle -> rect it was last observed at without
    // being placed). A window the user dragged away comes back
    // UserMoved — leave it alone. Never throws.
    private static (TilingMath.RetileDecision Decision, System.Drawing.Rectangle? Current) DecidePlace(IntPtr hWnd, System.Drawing.Rectangle target, IDictionary<IntPtr, System.Drawing.Rectangle>? placedRects, IDictionary<IntPtr, System.Drawing.Rectangle>? seenRects)
    {
        var current = CurrentRect(hWnd);
        if (current == null) return (TilingMath.RetileDecision.Place, null);
        System.Drawing.Rectangle? lastPlaced = null;
        if (placedRects != null && placedRects.TryGetValue(hWnd, out var lp)) lastPlaced = lp;
        System.Drawing.Rectangle? lastSeen = null;
        if (seenRects != null && seenRects.TryGetValue(hWnd, out var ls)) lastSeen = ls;
        return (TilingMath.DecideRetile(current.Value, target, lastPlaced, lastSeen, TilingMath.PlaceTolerancePx), current);
    }

    // True when the window sits on (about) its tile rect. Two
    // checks, both required. (1) POSITION (v0.25, Item 5): the
    // window's top-left must sit within PlaceTolerancePx of the
    // tile's top-left. The old size-only check passed a window
    // that SetWindowPos never moved: every launched window is
    // already 360x780 from the launch flags, so a window still
    // sitting at the centred launch default, on top of its
    // sibling, counted as "placed" and the loop stopped with the
    // windows overlapping. (2) SIZE: the window must not still be
    // ~full-screen — a mini tile is at most about half the work
    // area, so a window wider or taller than its tile by a whole
    // margin is still full-screen, not placed.
    private static bool RectLooksPlaced(IntPtr hWnd, System.Drawing.Rectangle r)
    {
        try
        {
            if (!GetWindowRect(hWnd, out var w)) return false;
            var ww = w.Right - w.Left;
            var wh = w.Bottom - w.Top;
            if (ww <= 0 || wh <= 0) return false;
            if (!TilingMath.IsNearPosition(new System.Drawing.Rectangle(w.Left, w.Top, ww, wh), r, TilingMath.PlaceTolerancePx)) return false;
            const int slack = 64;
            return ww <= r.Width + slack && wh <= r.Height + slack;
        }
        catch { return false; }
    }

    // Moves one external process window to its rect. Returns false when
    // the process exited or has no window handle yet (slow cold start) —
    // the caller may retry later.
    private static bool TryMoveProcess(Process p, System.Drawing.Rectangle r)
    {
        try
        {
            if (p.HasExited) return false;
            p.Refresh();
            IntPtr h = p.MainWindowHandle;
            if (h == IntPtr.Zero)
            {
                // Give the window a moment to appear, then retry once.
                System.Threading.Thread.Sleep(600); p.Refresh(); h = p.MainWindowHandle;
            }
            if (h == IntPtr.Zero) return false;
            return MoveWindow(h, r.X, r.Y, r.Width, r.Height, true);
        }
        catch { return false; }
    }

    public (int Applied, int Failed) TileWindowHandles(IReadOnlyList<IntPtr> handles, int rows, int cols, int hSpace, int vSpace, int margin, int screenIndex)
    {
        var rects = ComputeRects(handles.Count, rows, cols, hSpace, vSpace, margin, screenIndex);
        int ok = 0, fail = 0;
        for (int i = 0; i < handles.Count && i < rects.Count; i++)
        {
            try
            {
                var r = rects[i];
                if (MoveWindow(handles[i], r.X, r.Y, r.Width, r.Height, true)) ok++; else fail++;
            }
            catch { fail++; }
        }
        return (ok, fail);
    }
}
