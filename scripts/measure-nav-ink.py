#!/usr/bin/env python3
"""v0.11 Task 1: measure the RENDERED ink LEFT EDGES of the 11 nav icons
straight from MainWindow.xaml (path data + stroke + RenderTransform).

WHY LEFT EDGES (v0.11, replaces the v0.10 centre rule): 0.10 centred every
ink CENTRE at 12.00 (PASS 11/11) and the sidebar STILL looked aage-peeche
on Shoaib's screenshot. Measured on his 0.10 screenshot (224x507 crop):
text left edges 72-82px (10px spread), icon ink left edges 38-51px (13px
spread). The buttons all share one Grid template (20/11/*) — the BOXES
are identical. What differs is where each glyph's ink STARTS inside its
24-unit box (raw x_min 2..7.5). The eye reads left edges, not centres:
centring a narrow glyph (Create, raw 12..21) next to a wide one
(Browser, raw 2..22) leaves their left edges 5+ units apart.
Fix: translate each Path so its rendered ink x_min is 0.00 for all 11
(dx_new = dx_old - x_min_rendered). Centres will then differ — that is
intended. Y stays centred (12.00).
Exits 1 unless every icon's rendered ink x_min is within 0.60 of 0.00
(0.50px in the 20px Viewbox) and every ink y centre is 12.00.
Also prints the dx each icon needs (dx_new = dx - x_min) — apply those
to the RenderTransforms in MainWindow.xaml, then re-run."""
import math, re
def tokenize(d):
    d = d.replace(',', ' ')
    toks = re.findall(r'[MmLlHhVvAaCcSsQqTtZz]|-?\d*\.?\d+(?:[eE][-+]?\d+)?', d)
    return toks

def cubic(p0, p1, p2, p3, n=32):
    pts = []
    for i in range(n + 1):
        t = i / n
        mt = 1 - t
        pts.append((
            mt**3 * p0[0] + 3 * mt * mt * t * p1[0] + 3 * mt * t * t * p2[0] + t**3 * p3[0],
            mt**3 * p0[1] + 3 * mt * mt * t * p1[1] + 3 * mt * t * t * p2[1] + t**3 * p3[1]))
    return pts

def quad(p0, p1, p2, n=24):
    pts = []
    for i in range(n + 1):
        t = i / n
        mt = 1 - t
        pts.append((
            mt * mt * p0[0] + 2 * mt * t * p1[0] + t * t * p2[0],
            mt * mt * p0[1] + 2 * mt * t * p1[1] + t * t * p2[1]))
    return pts

def arc_points(x0, y0, rx, ry, rot, large, sweep, x1, y1, n=128):
    """SVG elliptical arc -> sampled points (endpoint parametrisation)."""
    rx, ry = abs(rx), abs(ry)
    if rx == 0 or ry == 0 or (x0 == x1 and y0 == y1):
        return [(x1, y1)]
    phi = math.radians(rot)
    cosphi, sinphi = math.cos(phi), math.sin(phi)
    dx, dy = (x0 - x1) / 2, (y0 - y1) / 2
    x1p = cosphi * dx + sinphi * dy
    y1p = -sinphi * dx + cosphi * dy
    lam = (x1p * x1p) / (rx * rx) + (y1p * y1p) / (ry * ry)
    if lam > 1:
        s = math.sqrt(lam); rx *= s; ry *= s
    num = rx * rx * ry * ry - rx * rx * y1p * y1p - ry * ry * x1p * x1p
    den = rx * rx * y1p * y1p + ry * ry * x1p * x1p
    co = math.sqrt(max(0.0, num / den)) if den else 0.0
    if large == sweep:
        co = -co
    cxp = co * rx * y1p / ry
    cyp = -co * ry * x1p / rx
    cx = cosphi * cxp - sinphi * cyp + (x0 + x1) / 2
    cy = sinphi * cxp + cosphi * cyp + (y0 + y1) / 2
    def angle(ux, uy, vx, vy):
        d = (ux * vx + uy * vy) / (math.hypot(ux, uy) * math.hypot(vx, vy))
        a = math.acos(max(-1.0, min(1.0, d)))
        return -a if (ux * vy - uy * vx) < 0 else a
    t1 = angle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry)
    dt = angle((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry)
    if not sweep and dt > 0: dt -= 2 * math.pi
    if sweep and dt < 0: dt += 2 * math.pi
    pts = []
    for i in range(n + 1):
        t = t1 + dt * i / n
        ct, st = math.cos(t), math.sin(t)
        pts.append((cx + rx * ct * cosphi - ry * st * sinphi,
                    cy + rx * ct * sinphi + ry * st * cosphi))
    return pts

def bounds(d, stroke_half=0.0):
    toks = tokenize(d)
    pts = []
    i = 0; cx = cy = 0.0; sx = sy = 0.0; cmd = None
    prev_cubic_cp = None  # (x, y) of 2nd control point, for S/s reflection
    prev_quad_cp = None
    def num():
        nonlocal i
        v = float(toks[i]); i += 1; return v
    while i < len(toks):
        if re.match(r'[MmLlHhVvAaCcSsQqTtZz]', toks[i]):
            cmd = toks[i]; i += 1
        if cmd in 'Mm':
            x, y = num(), num()
            if cmd == 'm': x += cx; y += cy
            cx, cy = x, y; sx, sy = x, y
            pts.append((x, y))
            cmd = 'L' if cmd == 'M' else 'l'
        elif cmd in 'Ll':
            x, y = num(), num()
            if cmd == 'l': x += cx; y += cy
            cx, cy = x, y
            pts.append((x, y))
        elif cmd in 'Hh':
            x = num()
            if cmd == 'h': x += cx
            cx = x
            pts.append((x, cy))
        elif cmd in 'Vv':
            y = num()
            if cmd == 'v': y += cy
            cy = y
            pts.append((cx, y))
        elif cmd in 'Aa':
            rx, ry, rot, large, sweep, x, y = num(), num(), num(), int(num()), int(num()), num(), num()
            if cmd == 'a': x += cx; y += cy
            pts += arc_points(cx, cy, rx, ry, rot, large, sweep, x, y)
            cx, cy = x, y
            prev_cubic_cp = prev_quad_cp = None
        elif cmd in 'Cc':
            x1, y1, x2, y2, x, y = num(), num(), num(), num(), num(), num()
            if cmd == 'c':
                x1 += cx; y1 += cy; x2 += cx; y2 += cy; x += cx; y += cy
            pts += cubic((cx, cy), (x1, y1), (x2, y2), (x, y))
            prev_cubic_cp = (x2, y2); prev_quad_cp = None
            cx, cy = x, y
        elif cmd in 'Ss':
            x2, y2, x, y = num(), num(), num(), num()
            if cmd == 's':
                x2 += cx; y2 += cy; x += cx; y += cy
            if prev_cubic_cp is not None:
                x1, y1 = 2 * cx - prev_cubic_cp[0], 2 * cy - prev_cubic_cp[1]
            else:
                x1, y1 = cx, cy
            pts += cubic((cx, cy), (x1, y1), (x2, y2), (x, y))
            prev_cubic_cp = (x2, y2); prev_quad_cp = None
            cx, cy = x, y
        elif cmd in 'Qq':
            x1, y1, x, y = num(), num(), num(), num()
            if cmd == 'q':
                x1 += cx; y1 += cy; x += cx; y += cy
            pts += quad((cx, cy), (x1, y1), (x, y))
            prev_quad_cp = (x1, y1); prev_cubic_cp = None
            cx, cy = x, y
        elif cmd in 'Tt':
            x, y = num(), num()
            if cmd == 't': x += cx; y += cy
            if prev_quad_cp is not None:
                x1, y1 = 2 * cx - prev_quad_cp[0], 2 * cy - prev_quad_cp[1]
            else:
                x1, y1 = cx, cy
            pts += quad((cx, cy), (x1, y1), (x, y))
            prev_quad_cp = (x1, y1); prev_cubic_cp = None
            cx, cy = x, y
        elif cmd in 'Zz':
            cx, cy = sx, sy
            pts.append((cx, cy))
            prev_cubic_cp = prev_quad_cp = None
        else:
            raise ValueError('bad token %r in %r' % (toks[i], d))
    xs = [p[0] for p in pts]; ys = [p[1] for p in pts]
    return (min(xs) - stroke_half, max(xs) + stroke_half,
            min(ys) - stroke_half, max(ys) + stroke_half)

# --- Read the live nav icons from MainWindow.xaml (no hardcoded paths) ---
import sys
xaml = open('src/OutlookAccountManager/MainWindow.xaml', encoding='utf-8').read()
# Each nav button: x:Name="NavX" ... <Path ...> (Data="..." or nested PathGeometry Figures="...")
btns = re.findall(r'x:Name="(Nav\w+)"[\s\S]*?<Path\b([\s\S]*?)</Path>|x:Name="(Nav\w+)"[\s\S]*?<Path\b([^>]*?)/>', xaml)
# The alternation above is fragile; do it in two passes instead.
icons = {}
for m in re.finditer(r'x:Name="Nav(Dashboard|Accounts|Add|Create|Multi|Browser|Builtin|Emulator|Export|Logs|Settings)"', xaml):
    name = 'Nav' + m.group(1)
    end = xaml.find('</Button>', m.start())
    assert end > 0, name
    seg = xaml[m.start():end]
    dm = re.search(r'Data="([^"]+)"', seg)
    if dm:
        data = dm.group(1)
    else:
        fm = re.search(r'Figures="([^"]+)"', seg)
        assert fm, name
        data = fm.group(1)
    sw = re.search(r'StrokeThickness="([\d.]+)"', seg)
    stroke_half = float(sw.group(1)) / 2 if sw else 0.0
    tm = re.search(r'<Path\.RenderTransform><TranslateTransform X="([-\d.]+)" Y="([-\d.]+)"/></Path\.RenderTransform>', seg)
    dx, dy = (float(tm.group(1)), float(tm.group(2))) if tm else (0.0, 0.0)
    icons[name] = (data, stroke_half, dx, dy)

assert len(icons) == 11, f"expected 11 nav icons, found {len(icons)}: {sorted(icons)}"
print(f"{'icon':12} {'x_min':>6} {'x_max':>6} {'x_ctr':>6} {'y_ctr':>6}  {'dx_now':>6} {'dx_for_xmin0':>12}")
bad = []
for name, (d, sh, dx, dy) in icons.items():
    x0, x1, y0, y1 = bounds(d, sh)
    if name == 'NavSettings':
        # PathGeometry.Transform: Translate(1,1) then Scale 0.92
        x0, x1 = 0.92 * (x0 + 1), 0.92 * (x1 + 1)
        y0, y1 = 0.92 * (y0 + 1), 0.92 * (y1 + 1)
    x0, x1, y0, y1 = x0 + dx, x1 + dx, y0 + dy, y1 + dy
    xc, yc = (x0 + x1) / 2, (y0 + y1) / 2
    dx_new = dx - x0  # shift that brings this icon's ink left edge to 0.00
    print(f"{name:12} {x0:6.2f} {x1:6.2f} {xc:6.2f} {yc:6.2f}  {dx:6.2f} {dx_new:12.2f}")
    if abs(x0) > 0.60 or abs(yc - 12) > 0.05:
        bad.append(name)
print()
if bad:
    print("FAIL: ink left edge not at 0.00 (tolerance 0.60 = 0.50px rendered)")
    print("      or ink y centre not 12.00:", ", ".join(bad))
    print("      Apply the dx_for_xmin0 column above to each Path's")
    print("      RenderTransform X in MainWindow.xaml, then re-run.")
    sys.exit(1)
print("PASS: all 11 rendered ink left edges are 0.00 (+/-0.60) and")
print("      all ink y centres are 12.00 — sidebar icons share one left edge.")
