using System;
using System.Collections.Generic;
using System.Drawing;

namespace OutlookAccountManager.Services;

// Pure tiling math (v0.16, Task 7) — no Win32, no WinForms, no WPF:
// the layout + rect math + window-claim picking, testable on Linux
// (tests/ExternalTilingTest links THIS file only — no copies).
// WindowTilingService is the Win32 shell around it (work area,
// window handles, MoveWindow / SetWindowPos) and delegates
// LayoutForCount + ComputeRects here, so there is exactly ONE layout
// system: 2 -> 1x2, 3 -> 1x3, 4 -> 2x2, 5 -> 2x3, never a second one.
public static class TilingMath
{
    public record Layout(int Rows, int Cols);
    public static Layout LayoutForCount(int n) => n switch
    {
        1 => new(1, 1), 2 => new(1, 2), 3 => new(1, 3),
        4 => new(2, 2), 6 => new(2, 3),
        _ => GridFor(n)
    };
    private static Layout GridFor(int n)
    {
        var cols = (int)Math.Ceiling(Math.Sqrt(n));
        var rows = (int)Math.Ceiling((double)n / cols);
        return new(rows, cols);
    }

    // Tile rects inside an explicit work area (taskbar-aware: the
    // caller passes Screen.WorkingArea). Pure: the same rects for a
    // built-in window, a CDP browser or an Extension browser.
    public static List<Rectangle> ComputeRects(int count, int rows, int cols, int hSpace, int vSpace, int margin, Rectangle area)
    {
        var rects = new List<Rectangle>();
        if (count <= 0 || rows <= 0 || cols <= 0) return rects;
        int usableW = area.Width - margin * 2 - hSpace * (cols - 1);
        int usableH = area.Height - margin * 2 - vSpace * (rows - 1);
        int w = Math.Max(200, usableW / cols);
        int h = Math.Max(150, usableH / rows);
        for (int i = 0; i < count; i++)
        {
            int r = i / cols, c = i % cols;
            if (r >= rows) break;
            rects.Add(new Rectangle(
                area.X + margin + c * (w + hSpace),
                area.Y + margin + r * (h + vSpace), w, h));
        }
        return rects;
    }

    // First candidate nobody has claimed yet and that did not exist
    // before the batch (knownBefore) — IntPtr.Zero when none is left.
    // Pure, so the batch's "one window per tile, never twice" rule is
    // unit-tested, not just hoped for.
    public static IntPtr PickUnclaimed(IReadOnlyList<IntPtr> candidates, HashSet<IntPtr> claimed, IReadOnlySet<IntPtr>? knownBefore)
    {
        foreach (var h in candidates)
        {
            if (h == IntPtr.Zero) continue;
            if (claimed.Contains(h)) continue;
            if (knownBefore != null && knownBefore.Contains(h)) continue;
            return h;
        }
        return IntPtr.Zero;
    }

    // --- Bulk re-tile policy (v0.17, Task 2) -------------------------
    // One TileMixed pass + one 4 s retry is NOT enough: a cold/slow
    // browser can take longer than that to show a window, and a
    // window that never appears leaves the batch full-screen. So the
    // batch re-tiles every RetileIntervalSeconds until every window
    // is placed or RetileWindowSeconds have passed — bounded, never
    // forever (MaxRetileAttempts = window / interval). Pure, so the
    // loop's stop conditions are unit-tested, not just hoped for.
    public const int RetileIntervalSeconds = 2;
    public const int RetileWindowSeconds = 60;
    public const int MaxRetileAttempts = RetileWindowSeconds / RetileIntervalSeconds;

    // Keep re-tiling while a window is still unplaced AND the
    // attempt budget is not spent. attemptsMade counts passes
    // already made (first pass = 1).
    public static bool ShouldKeepRetiling(int placed, int total, int attemptsMade)
        => placed < total && attemptsMade < MaxRetileAttempts;

    // --- Window-find / place failure stages (v0.17, Task 2) ---------
    // The finder / placer reports WHERE it died, so a missed window
    // is logged with its cause instead of silently skipped:
    // process-exited (launch record gone, no children, no fallback),
    // no-window-for-pid (own process has no top-level window yet),
    // no-child-window (launcher handed off, but no child window),
    // no-new-window-same-exe (a running browser absorbed the launch
    // — the new window never appeared under a new handle),
    // restore-failed (window stayed maximized/minimized),
    // place-failed (SetWindowPos ran but the rect did not move).
    public const string StageProcessExited = "process-exited";
    public const string StageNoWindowForPid = "no-window-for-pid";
    public const string StageNoChildWindow = "no-child-window";
    public const string StageNoNewWindowSameExe = "no-new-window-same-exe";
    public const string StageRestoreFailed = "restore-failed";
    public const string StagePlaceFailed = "place-failed";
    // Catch-all for an attempt that died somewhere unexpected
    // (the finder / placer never throw, so this is unreachable in
    // practice — it only says "the attempt died", never why).
    public const string StageUnknown = "unknown";

    // Plain-English cause for a stage (log lines, never a secret).
    public static string StageText(string stage) => stage switch
    {
        StageProcessExited => "the launch process exited and no browser window was found",
        StageNoWindowForPid => "the launched process has no top-level window yet",
        StageNoChildWindow => "no window in the launcher's child processes",
        StageNoNewWindowSameExe => "no NEW window of the same browser appeared (a running browser may have absorbed the launch)",
        StageRestoreFailed => "the window stayed maximized/minimized and would not restore",
        StagePlaceFailed => "the window would not move to its tile rect",
        _ => "window not found"
    };

    // One loggable line for a missed window: who it was (browser +
    // account, e.g. "Chrome alice@outlook.com", or "Built-in ...")
    // + pid when known + cause + stage tag.
    public static string DescribeMiss(string who, int pid, string stage)
        => (pid > 0 ? who + " (pid " + pid + ")" : who) + ": " + StageText(stage) + " [" + stage + "]";
}
