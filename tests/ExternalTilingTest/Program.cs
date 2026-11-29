// External-browser tiling test (v0.16 Task 7) — pure parts only.
//   1. LayoutForCount: the ONE layout — 2 -> 1x2, 3 -> 1x3, 4 -> 2x2,
//      5 -> 2x3, 6 -> 2x3 (same table the built-in path has used
//      since 0.08; no second layout system for external browsers).
//   2. ComputeRects: exact rects for a 1920x1040 work area, 5 rects
//      inside the area with no overlaps, 1 window = full area minus
//      margins, count 0 / rows 0 = empty, more windows than cells =
//      capped at the grid (no rect outside the layout).
//   3. PickUnclaimed: claimed + pre-batch windows are skipped, the
//      first free candidate wins, nothing left = IntPtr.Zero, and a
//      3-window batch with overlapping candidate lists still gets 3
//      DISTINCT windows (one window per tile, never twice).
//   4. (v0.17, Task 2) Re-tile policy: every 2 s, up to 60 s (30
//      attempts), only unplaced windows, stop early when placed —
//      simulated (slow window appears on pass 4, dead window spends
//      the budget); failure stages + DescribeMiss log lines.
//   5. (v0.21, Item 3; size v0.25, Item 5) Mobile portrait rects:
//      the creation batch tiles ONE row of phone-sized windows —
//      360x780 each on a 1920x1040 work area (counts 2-5 exact at
//      full size now), centred, never overlapping, never
//      off-screen; a small work area scales the tiles down by the
//      same ratio instead of overflowing.
//   6. (v0.25, Item 5) Manual-move respect: the re-tile loop must
//      NOT fight a window the user dragged — DecideRetile (pure)
//      says Place / AlreadyThere / UserMoved from the window's
//      current rect vs its assigned tile, with a tolerance.
// The Win32 half (EnumWindows wait+retry, SW_RESTORE, SetWindowPos,
// Toolhelp32 descendants) cannot run on Linux and is covered by
// scripts/check-external-tiling.ps1 instead. Exit 0 only if every
// case passes.
using System.Drawing;
using OutlookAccountManager.Services;

internal static class Program
{
    private static int _failures;

    private static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name);
        if (!ok) _failures++;
    }

    private static int Main()
    {
        // --- 1. LayoutForCount: the one layout table ---
        Check(TilingMath.LayoutForCount(1) == new TilingMath.Layout(1, 1), "Layout 1 -> 1x1 (single stays full-window)");
        Check(TilingMath.LayoutForCount(2) == new TilingMath.Layout(1, 2), "Layout 2 -> 1x2");
        Check(TilingMath.LayoutForCount(3) == new TilingMath.Layout(1, 3), "Layout 3 -> 1x3");
        Check(TilingMath.LayoutForCount(4) == new TilingMath.Layout(2, 2), "Layout 4 -> 2x2");
        Check(TilingMath.LayoutForCount(5) == new TilingMath.Layout(2, 3), "Layout 5 -> 2x3");
        Check(TilingMath.LayoutForCount(6) == new TilingMath.Layout(2, 3), "Layout 6 -> 2x3");
        Check(TilingMath.LayoutForCount(7) == new TilingMath.Layout(3, 3), "Layout 7 -> 3x3 (grid fallback)");
        Check(TilingMath.LayoutForCount(12) == new TilingMath.Layout(3, 4), "Layout 12 -> 3x4 (grid fallback)");

        // --- 2. ComputeRects: exact rects on a 1920x1040 work area ---
        var area = new Rectangle(0, 0, 1920, 1040);
        var two = TilingMath.ComputeRects(2, 1, 2, 8, 8, 8, area);
        Check(two.Count == 2, "2 windows -> 2 rects");
        Check(two[0] == new Rectangle(8, 8, 948, 1024), "2 windows rect 0 = (8,8,948,1024)");
        Check(two[1] == new Rectangle(964, 8, 948, 1024), "2 windows rect 1 = (964,8,948,1024)");

        var five = TilingMath.ComputeRects(5, 2, 3, 8, 8, 8, area);
        Check(five.Count == 5, "5 windows -> 5 rects");
        Check(five[0] == new Rectangle(8, 8, 629, 508), "5 windows rect 0 = (8,8,629,508)");
        Check(five[4] == new Rectangle(645, 524, 629, 508), "5 windows rect 4 = (645,524,629,508)");
        var inside = true;
        foreach (var r in five) if (!area.Contains(r)) inside = false;
        Check(inside, "5 rects all inside the work area (taskbar-aware, never off-screen)");
        var overlap = false;
        for (var i = 0; i < five.Count; i++)
            for (var j = i + 1; j < five.Count; j++)
                if (five[i].IntersectsWith(five[j])) overlap = true;
        Check(!overlap, "5 rects never overlap (one tile per window)");

        var one = TilingMath.ComputeRects(1, 1, 1, 8, 8, 8, area);
        Check(one.Count == 1 && one[0] == new Rectangle(8, 8, 1904, 1024), "1 window = full work area minus margins");
        Check(TilingMath.ComputeRects(0, 1, 2, 8, 8, 8, area).Count == 0, "count 0 -> no rects");
        Check(TilingMath.ComputeRects(3, 0, 3, 8, 8, 8, area).Count == 0, "rows 0 -> no rects");
        var capped = TilingMath.ComputeRects(7, 2, 3, 8, 8, 8, area);
        Check(capped.Count == 6, "7 windows in a 2x3 grid -> capped at 6 rects (no rect outside the layout)");

        // --- 3. PickUnclaimed: one window per tile, never twice ---
        var a = new IntPtr(0xA);
        var b = new IntPtr(0xB);
        var c = new IntPtr(0xC);
        var claimed = new HashSet<IntPtr> { a };
        var knownBefore = new HashSet<IntPtr> { b };
        Check(TilingMath.PickUnclaimed(new[] { a, b, c }, claimed, knownBefore) == c, "Pick skips claimed + pre-batch, takes first free");
        Check(TilingMath.PickUnclaimed(new[] { a, c }, claimed, null) == c, "Pick with no snapshot skips claimed only");
        Check(TilingMath.PickUnclaimed(new[] { a, b }, claimed, knownBefore) == IntPtr.Zero, "Pick returns Zero when nothing is left");
        Check(TilingMath.PickUnclaimed(Array.Empty<IntPtr>(), claimed, knownBefore) == IntPtr.Zero, "Pick on empty candidates = Zero");
        Check(TilingMath.PickUnclaimed(new[] { IntPtr.Zero, c }, claimed, knownBefore) == c, "Pick skips a Zero handle");
        Check(TilingMath.PickUnclaimed(new[] { b, c }, new HashSet<IntPtr>(), knownBefore) == c, "Pick skips a pre-batch window even when unclaimed");

        // Batch simulation: 3 launches, overlapping candidate lists
        // (two launches share one process, e.g. Firefox remoting) —
        // each still gets its OWN distinct window.
        var w1 = new IntPtr(0x101);
        var w2 = new IntPtr(0x102);
        var w3 = new IntPtr(0x103);
        var batchClaimed = new HashSet<IntPtr>();
        var p1 = TilingMath.PickUnclaimed(new[] { w1, w2 }, batchClaimed, null);
        batchClaimed.Add(p1);
        var p2 = TilingMath.PickUnclaimed(new[] { w1, w2, w3 }, batchClaimed, null);
        batchClaimed.Add(p2);
        var p3 = TilingMath.PickUnclaimed(new[] { w1, w2, w3 }, batchClaimed, null);
        batchClaimed.Add(p3);
        Check(p1 == w1 && p2 == w2 && p3 == w3, "Batch of 3 with overlapping candidates -> 3 distinct windows");
        Check(batchClaimed.Count == 3, "Batch claimed set holds 3 distinct handles");

        // --- 4. Re-tile policy (v0.17, Task 2): one pass + one 4 s
        // retry was not enough for a slow/cold window — the batch
        // re-tiles every 2 s for up to 60 s, only the windows still
        // unplaced, stopping early when all are placed. Simulate
        // the loop's stop conditions (the Win32 passes themselves
        // run on the PC; the policy deciding them is pure).
        Check(TilingMath.RetileIntervalSeconds == 2, "Re-tile every 2 s");
        Check(TilingMath.RetileWindowSeconds == 60, "Re-tile budget 60 s");
        Check(TilingMath.MaxRetileAttempts == 30, "Max attempts 30 (= 60 s / 2 s)");
        Check(TilingMath.MaxRetileAttempts == TilingMath.RetileWindowSeconds / TilingMath.RetileIntervalSeconds, "Attempt budget matches window / interval");

        // Slow window: appears on pass 4 — the loop keeps going
        // until then and stops at 4, placed, not at 30.
        var slowAttempts = 0;
        var slowPlaced = 0;
        while (TilingMath.ShouldKeepRetiling(slowPlaced, 2, slowAttempts))
        {
            slowAttempts++;
            if (slowAttempts >= 4) slowPlaced = 2; // window finally appeared
        }
        Check(slowAttempts == 4 && slowPlaced == 2, "Slow window (appears on pass 4) -> loop stops at pass 4, all placed");

        // Never appears: the loop spends the whole budget, then
        // stops — bounded, never forever — with the window missed.
        var deadAttempts = 0;
        var deadPlaced = 0;
        while (TilingMath.ShouldKeepRetiling(deadPlaced, 2, deadAttempts)) deadAttempts++;
        Check(deadAttempts == 30 && deadPlaced == 0, "Window never appears -> loop stops after 30 attempts, still missed");

        // Already placed on the first pass: no re-tile at all.
        Check(!TilingMath.ShouldKeepRetiling(2, 2, 1), "All placed after pass 1 -> no re-tile");
        Check(!TilingMath.ShouldKeepRetiling(1, 2, 30), "Budget spent -> no re-tile even with a window missing");
        Check(TilingMath.ShouldKeepRetiling(1, 2, 29), "One attempt left -> one more re-tile");

        // Failure stages: distinct tags, plain-English cause each.
        Check(TilingMath.StageNoNewWindowSameExe == "no-new-window-same-exe", "Stage tag no-new-window-same-exe");
        Check(TilingMath.StageNoChildWindow == "no-child-window", "Stage tag no-child-window");
        Check(TilingMath.StageNoWindowForPid == "no-window-for-pid", "Stage tag no-window-for-pid");
        Check(TilingMath.StageProcessExited == "process-exited", "Stage tag process-exited");
        Check(TilingMath.StageRestoreFailed == "restore-failed", "Stage tag restore-failed");
        Check(TilingMath.StagePlaceFailed == "place-failed", "Stage tag place-failed");
        Check(TilingMath.StageText(TilingMath.StageNoNewWindowSameExe).Contains("running browser"), "Stage text explains the absorbed launch");
        Check(TilingMath.StageText(TilingMath.StageRestoreFailed).Contains("maximized"), "Stage text explains the stuck maximized window");
        Check(TilingMath.StageText("bogus-stage") == "window not found", "Unknown stage -> generic 'window not found'");
        Check(TilingMath.DescribeMiss("Chrome alice@outlook.com", 1234, TilingMath.StageNoNewWindowSameExe)
            == "Chrome alice@outlook.com (pid 1234): no NEW window of the same browser appeared (a running browser may have absorbed the launch) [no-new-window-same-exe]",
            "DescribeMiss formats browser + account + pid + cause + stage");
        Check(TilingMath.DescribeMiss("Built-in bob@outlook.com", 0, TilingMath.StageRestoreFailed)
            == "Built-in bob@outlook.com: the window stayed maximized/minimized and would not restore [restore-failed]",
            "DescribeMiss omits the pid when there is none (built-in)");

        // --- 5. Mobile portrait rects (v0.21, Item 3; size v0.25,
        // Item 5): one row of phone-sized windows for the creation
        // batch. 1920x1040 work area, margin 8, spacing 8 —
        // counts 2-5 land exact 360x780 tiles, centred; the row
        // fits five full-size tiles now (360 wide, not 390).
        Check(TilingMath.MobileWidth == 360, "Mobile portrait width is 360");
        Check(TilingMath.MobileHeight == 780, "Mobile portrait height is 780");

        var mob2 = TilingMath.ComputeMobileRects(2, 8, 8, 8, area);
        Check(mob2.Count == 2, "Mobile: 2 windows -> 2 rects");
        Check(mob2[0] == new Rectangle(596, 130, 360, 780), "Mobile 2 rect 0 = (596,130,360,780)");
        Check(mob2[1] == new Rectangle(964, 130, 360, 780), "Mobile 2 rect 1 = (964,130,360,780)");
        Check(!mob2[0].IntersectsWith(mob2[1]), "Mobile: 2-window rects do not intersect (the 0.24 overlap)");

        var mob3 = TilingMath.ComputeMobileRects(3, 8, 8, 8, area);
        Check(mob3.Count == 3, "Mobile: 3 windows -> 3 rects");
        Check(mob3[0] == new Rectangle(412, 130, 360, 780), "Mobile 3 rect 0 = (412,130,360,780)");
        Check(mob3[2] == new Rectangle(1148, 130, 360, 780), "Mobile 3 rect 2 = (1148,130,360,780)");

        var mob4 = TilingMath.ComputeMobileRects(4, 8, 8, 8, area);
        Check(mob4.Count == 4, "Mobile: 4 windows -> 4 rects");
        Check(mob4[0] == new Rectangle(228, 130, 360, 780), "Mobile 4 rect 0 = (228,130,360,780)");
        Check(mob4[3] == new Rectangle(1332, 130, 360, 780), "Mobile 4 rect 3 = (1332,130,360,780)");

        var mob5 = TilingMath.ComputeMobileRects(5, 8, 8, 8, area);
        Check(mob5.Count == 5, "Mobile: 5 windows -> 5 rects");
        Check(mob5[0] == new Rectangle(44, 130, 360, 780), "Mobile 5 rect 0 = (44,130,360,780) — full size, row fits");
        Check(mob5[4] == new Rectangle(1516, 130, 360, 780), "Mobile 5 rect 4 = (1516,130,360,780)");

        var mob1 = TilingMath.ComputeMobileRects(1, 8, 8, 8, area);
        Check(mob1.Count == 1 && mob1[0] == new Rectangle(780, 130, 360, 780), "Mobile: 1 window = centred 360x780");
        Check(TilingMath.ComputeMobileRects(0, 8, 8, 8, area).Count == 0, "Mobile: count 0 -> no rects");

        // Generic properties for every batch size: inside the work
        // area, never overlapping, portrait ratio kept (within 1px
        // of height), never wider/taller than 360x780.
        foreach (var n in new[] { 2, 3, 4, 5 })
        {
            var rs = TilingMath.ComputeMobileRects(n, 8, 8, 8, area);
            var okInside = true;
            foreach (var r in rs) if (!area.Contains(r)) okInside = false;
            Check(okInside, $"Mobile: {n} rects all inside the work area");
            var okOverlap = false;
            for (var i = 0; i < rs.Count; i++)
                for (var j = i + 1; j < rs.Count; j++)
                    if (rs[i].IntersectsWith(rs[j])) okOverlap = true;
            Check(!okOverlap, $"Mobile: {n} rects never overlap");
            var okRatio = true;
            foreach (var r in rs)
                if (Math.Abs(r.Height * 360 - r.Width * 780) > 360) okRatio = false;
            Check(okRatio, $"Mobile: {n} rects keep the 360:780 portrait ratio");
            var okCap = true;
            foreach (var r in rs) if (r.Width > 360 || r.Height > 780) okCap = false;
            Check(okCap, $"Mobile: {n} rects never exceed 360x780");
        }

        // Small work area (800x600): the tiles scale DOWN by the
        // same ratio instead of overflowing the screen.
        var smallArea = new Rectangle(0, 0, 800, 600);
        var mobSmall = TilingMath.ComputeMobileRects(2, 8, 8, 8, smallArea);
        Check(mobSmall.Count == 2, "Mobile small area: 2 windows -> 2 rects");
        Check(mobSmall[0] == new Rectangle(126, 8, 270, 584), "Mobile small 2 rect 0 = (126,8,270,584) — scaled down, ratio kept");
        Check(mobSmall[1] == new Rectangle(404, 8, 270, 584), "Mobile small 2 rect 1 = (404,8,270,584)");
        var smallInside = true;
        foreach (var r in mobSmall) if (!smallArea.Contains(r)) smallInside = false;
        Check(smallInside, "Mobile small area: rects inside the work area, never off-screen");

        // --- 6. Manual-move respect (v0.25, Item 5): the re-tile
        // loop must NOT fight a window the user dragged. The
        // decision is pure (TilingMath.DecideRetile) — the Win32
        // half (reading the current rect, moving) is pinned by
        // scripts/check-external-tiling.ps1 instead.
        Check(TilingMath.PlaceTolerancePx == 24, "Re-tile tolerance is 24 px");
        var tile0 = new Rectangle(596, 130, 360, 780);   // 2-window tile 0
        var tile1 = new Rectangle(964, 130, 360, 780);   // 2-window tile 1
        var launchDefault = new Rectangle(780, 98, 360, 780); // centred launch spot
        // IsNearPosition: position only, tolerance inclusive.
        Check(TilingMath.IsNearPosition(new Rectangle(596, 130, 360, 780), tile0, 24), "IsNearPosition: exact tile = near");
        Check(TilingMath.IsNearPosition(new Rectangle(620, 154, 360, 780), tile0, 24), "IsNearPosition: 24 px off = near (tolerance inclusive)");
        Check(!TilingMath.IsNearPosition(new Rectangle(621, 130, 360, 780), tile0, 24), "IsNearPosition: 25 px off in X = not near");
        Check(!TilingMath.IsNearPosition(new Rectangle(596, 155, 360, 780), tile0, 24), "IsNearPosition: 25 px off in Y = not near");
        Check(TilingMath.IsNearPosition(new Rectangle(596, 130, 500, 900), tile0, 24), "IsNearPosition: size ignored — same top-left = near (browser min-size clamp)");
        // DecideRetile: first sighting -> Place (the loop's job).
        Check(TilingMath.DecideRetile(launchDefault, tile0, null, null, 24) == TilingMath.RetileDecision.Place, "Decide: never seen -> Place (first placement)");
        // Placed before, still on its tile -> AlreadyThere (no move).
        Check(TilingMath.DecideRetile(tile0, tile0, tile0, null, 24) == TilingMath.RetileDecision.AlreadyThere, "Decide: placed + still on tile -> AlreadyThere, no move");
        Check(TilingMath.DecideRetile(new Rectangle(600, 140, 360, 780), tile0, tile0, null, 24) == TilingMath.RetileDecision.AlreadyThere, "Decide: placed + a few px off (frame/DPI) -> AlreadyThere, no move");
        // Placed before, user dragged it away -> UserMoved (leave alone).
        Check(TilingMath.DecideRetile(new Rectangle(100, 100, 360, 780), tile0, tile0, null, 24) == TilingMath.RetileDecision.UserMoved, "Decide: placed + dragged to (100,100) -> UserMoved, leave alone");
        Check(TilingMath.DecideRetile(tile1, tile0, tile0, null, 24) == TilingMath.RetileDecision.UserMoved, "Decide: placed on tile 0, now sitting on tile 1 -> UserMoved (the 0.24 steal/fight)");
        // Seen but never placed, still where last seen -> Place (retry the stuck window).
        Check(TilingMath.DecideRetile(launchDefault, tile0, null, launchDefault, 24) == TilingMath.RetileDecision.Place, "Decide: seen at launch default, still there -> Place (retry)");
        // Seen but never placed, moved since last seen -> UserMoved (the user arranged it).
        Check(TilingMath.DecideRetile(new Rectangle(100, 100, 360, 780), tile0, null, launchDefault, 24) == TilingMath.RetileDecision.UserMoved, "Decide: seen at launch default, now at (100,100) -> UserMoved, leave alone");
        // The 0.24 live case, end to end in pure form: window 1
        // verified on tile 0, window 2 still at the centred launch
        // default — the loop must place window 2 on tile 1 and
        // must NOT touch window 1 again.
        Check(TilingMath.DecideRetile(tile0, tile0, tile0, null, 24) == TilingMath.RetileDecision.AlreadyThere, "Live case: window 1 on tile 0 stays put");
        Check(TilingMath.DecideRetile(launchDefault, tile1, null, null, 24) == TilingMath.RetileDecision.Place, "Live case: window 2 at launch default gets tile 1");
        Check(launchDefault.IntersectsWith(tile0) && launchDefault.IntersectsWith(tile1), "Live case: the centred launch default overlaps BOTH tiles — why an unplaced window looks stacked");

        Console.WriteLine(_failures == 0 ? "ExternalTilingTest: ALL PASS" : $"ExternalTilingTest: {_failures} FAILURE(S)");
        return _failures == 0 ? 0 : 1;
    }
}
