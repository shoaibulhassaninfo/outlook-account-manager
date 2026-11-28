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
}
