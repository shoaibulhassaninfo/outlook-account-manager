using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OutlookAccountManager.Services;

// Tiles windows on the real work area (taskbar-aware, never off-screen).
// 1 = full area, 2 = side-by-side, 3 = one row, 4 = 2x2, 6 = 3x2.
// Custom rows/columns/spacing/margins and screen selection are supported.
public sealed class WindowTilingService
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int w, int h, bool repaint);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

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

    public System.Drawing.Rectangle WorkArea(int screenIndex)
    {
        var screens = Screen.AllScreens;
        var s = (screenIndex >= 0 && screenIndex < screens.Length) ? screens[screenIndex] : Screen.PrimaryScreen!;
        return s.WorkingArea;
    }

    public List<System.Drawing.Rectangle> ComputeRects(int count, int rows, int cols, int hSpace, int vSpace, int margin, int screenIndex)
    {
        var area = WorkArea(screenIndex);
        var rects = new List<System.Drawing.Rectangle>();
        if (count <= 0 || rows <= 0 || cols <= 0) return rects;
        int usableW = area.Width - margin * 2 - hSpace * (cols - 1);
        int usableH = area.Height - margin * 2 - vSpace * (rows - 1);
        int w = Math.Max(200, usableW / cols);
        int h = Math.Max(150, usableH / rows);
        for (int i = 0; i < count; i++)
        {
            int r = i / cols, c = i % cols;
            if (r >= rows) break;
            rects.Add(new System.Drawing.Rectangle(
                area.X + margin + c * (w + hSpace),
                area.Y + margin + r * (h + vSpace), w, h));
        }
        return rects;
    }

    public (int Applied, int Failed) TileProcesses(IReadOnlyList<Process> procs, int rows, int cols, int hSpace, int vSpace, int margin, int screenIndex)
    {
        var rects = ComputeRects(procs.Count, rows, cols, hSpace, vSpace, margin, screenIndex);
        int ok = 0, fail = 0;
        for (int i = 0; i < procs.Count && i < rects.Count; i++)
        {
            try
            {
                var p = procs[i];
                if (p.HasExited) { fail++; continue; }
                p.Refresh();
                IntPtr h = p.MainWindowHandle;
                if (h == IntPtr.Zero)
                {
                    // Give the window a moment to appear, then retry once.
                    System.Threading.Thread.Sleep(600); p.Refresh(); h = p.MainWindowHandle;
                }
                if (h == IntPtr.Zero) { fail++; continue; }
                var r = rects[i];
                if (MoveWindow(h, r.X, r.Y, r.Width, r.Height, true)) ok++; else fail++;
            }
            catch { fail++; }
        }
        return (ok, fail);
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
