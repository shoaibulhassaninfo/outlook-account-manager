#!/usr/bin/env python3
"""v0.12: measure the RENDERED ink bounds of the 11 nav icons straight
from MainWindow.xaml — BAKED path data, NO RenderTransform.

Rule (v0.12, replaces the 0.10/0.11 transform rules): every icon's baked
ink x_min is 0.00 and every ink y centre is 12.00 in 24-space (the
translations are baked into the Data itself by scripts/bake-nav-ink.py;
no <Path.RenderTransform> may remain in the nav — RenderTransform
twice "passed" here yet the icons still stood centred on Shoaib's PC,
so transforms are banned for nav icons). The VISUAL proof is
scripts/render-nav-icons.py, which rasterises the same data to pixels;
this script is the fast geometry check that runs in the gate.

Exits 1 unless: 11 icons found, no RenderTransform in the nav,
every x_min is 0.00 (+/-0.05) and every y centre is 12.00 (+/-0.05).
Re-run after ANY nav icon change (bake first, then measure, then render).

v0.18 (Style 3 Accent): shapes restyled (grid / single user / user-plus /
sparkle / monitor / FILLED download / list) but the geometry rule is
unchanged — every icon still fills (Export included: the old stroke
Export is gone, so no StrokeThickness is read for it any more).

v0.42 (filled multi-colour icons, Shoaib's pick): every icon is now
SEVERAL <Path> shapes with FIXED hex fills (mockup colours) instead of
one Path bound to Foreground — this script unions ALL Data="..." in a
button. Also fixes the stale 'Emulator' name: the button is NavMobileTab
since the Mobile Tab rename, and the old name crashed this script on
v0.41 (AttributeError, never run in the gate — check-nav-ink.ps1 only
checks the tooling files exist).
"""
import math
import re
import sys


def tokenize(d):
    d = d.replace(',', ' ')
    return re.findall(r'[MmLlHhVvAaCcSsQqTtZz]|-?\d*\.?\d+(?:[eE][-+]?\d+)?', d)


def parse_absolute(d):
    toks = tokenize(d)
    cmds = []
    i = 0
    cx = cy = 0.0
    sx = sy = 0.0
    cmd = None
    prev_cubic = None
    prev_quad = None

    def num():
        nonlocal i
        v = float(toks[i])
        i += 1
        return v

    while i < len(toks):
        if re.match(r'[MmLlHhVvAaCcSsQqTtZz]', toks[i]):
            cmd = toks[i]
            i += 1
            if cmd in 'Zz':
                cmds.append(('Z',))
                cx, cy = sx, sy
                prev_cubic = prev_quad = None
                cmd = None
                continue
        if cmd is None:
            raise ValueError('number without command')
        if cmd == 'M':
            x, y = num(), num()
            cx, cy = x, y
            sx, sy = x, y
            cmds.append(('M', x, y))
            prev_cubic = prev_quad = None
            cmd = 'L'
        elif cmd == 'm':
            x, y = num(), num()
            x += cx
            y += cy
            cx, cy = x, y
            sx, sy = x, y
            cmds.append(('M', x, y))
            prev_cubic = prev_quad = None
            cmd = 'l'
        elif cmd == 'L':
            x, y = num(), num()
            cx, cy = x, y
            cmds.append(('L', x, y))
        elif cmd == 'l':
            x, y = num(), num()
            x += cx
            y += cy
            cx, cy = x, y
            cmds.append(('L', x, y))
        elif cmd == 'H':
            x = num()
            cx = x
            cmds.append(('L', x, cy))
        elif cmd == 'h':
            x = num()
            cx += x
            cmds.append(('L', cx, cy))
        elif cmd == 'V':
            y = num()
            cy = y
            cmds.append(('L', cx, y))
        elif cmd == 'v':
            y = num()
            cy += y
            cmds.append(('L', cx, cy))
        elif cmd == 'C':
            x1, y1, x2, y2, x, y = num(), num(), num(), num(), num(), num()
            cmds.append(('C', x1, y1, x2, y2, x, y))
            prev_cubic = (x2, y2)
            prev_quad = None
            cx, cy = x, y
        elif cmd == 'c':
            x1, y1, x2, y2, x, y = num(), num(), num(), num(), num(), num()
            x1 += cx
            y1 += cy
            x2 += cx
            y2 += cy
            x += cx
            y += cy
            cmds.append(('C', x1, y1, x2, y2, x, y))
            prev_cubic = (x2, y2)
            prev_quad = None
            cx, cy = x, y
        elif cmd == 'S':
            x2, y2, x, y = num(), num(), num(), num()
            if prev_cubic is not None:
                x1, y1 = 2 * cx - prev_cubic[0], 2 * cy - prev_cubic[1]
            else:
                x1, y1 = cx, cy
            cmds.append(('C', x1, y1, x2, y2, x, y))
            prev_cubic = (x2, y2)
            prev_quad = None
            cx, cy = x, y
        elif cmd == 's':
            x2, y2, x, y = num(), num(), num(), num()
            x2 += cx
            y2 += cy
            x += cx
            y += cy
            if prev_cubic is not None:
                x1, y1 = 2 * cx - prev_cubic[0], 2 * cy - prev_cubic[1]
            else:
                x1, y1 = cx, cy
            cmds.append(('C', x1, y1, x2, y2, x, y))
            prev_cubic = (x2, y2)
            prev_quad = None
            cx, cy = x, y
        elif cmd == 'Q':
            x1, y1, x, y = num(), num(), num(), num()
            cmds.append(('Q', x1, y1, x, y))
            prev_quad = (x1, y1)
            prev_cubic = None
            cx, cy = x, y
        elif cmd == 'q':
            x1, y1, x, y = num(), num(), num(), num()
            x1 += cx
            y1 += cy
            x += cx
            y += cy
            cmds.append(('Q', x1, y1, x, y))
            prev_quad = (x1, y1)
            prev_cubic = None
            cx, cy = x, y
        elif cmd == 'T':
            x, y = num(), num()
            if prev_quad is not None:
                x1, y1 = 2 * cx - prev_quad[0], 2 * cy - prev_quad[1]
            else:
                x1, y1 = cx, cy
            cmds.append(('Q', x1, y1, x, y))
            prev_quad = (x1, y1)
            prev_cubic = None
            cx, cy = x, y
        elif cmd == 't':
            x, y = num(), num()
            x += cx
            y += cy
            if prev_quad is not None:
                x1, y1 = 2 * cx - prev_quad[0], 2 * cy - prev_quad[1]
            else:
                x1, y1 = cx, cy
            cmds.append(('Q', x1, y1, x, y))
            prev_quad = (x1, y1)
            prev_cubic = None
            cx, cy = x, y
        elif cmd == 'A':
            rx, ry, rot, laf, sf, x, y = num(), num(), num(), int(num()), int(num()), num(), num()
            cmds.append(('A', rx, ry, rot, laf, sf, x, y))
            prev_cubic = prev_quad = None
            cx, cy = x, y
        elif cmd == 'a':
            rx, ry, rot, laf, sf, x, y = num(), num(), num(), int(num()), int(num()), num(), num()
            x += cx
            y += cy
            cmds.append(('A', rx, ry, rot, laf, sf, x, y))
            prev_cubic = prev_quad = None
            cx, cy = x, y
        else:
            raise ValueError('bad command %r' % cmd)
    return cmds


def cubic(p0, p1, p2, p3, n=32):
    pts = []
    for i in range(n + 1):
        t = i / n
        mt = 1 - t
        pts.append((
            mt ** 3 * p0[0] + 3 * mt * mt * t * p1[0] + 3 * mt * t * t * p2[0] + t ** 3 * p3[0],
            mt ** 3 * p0[1] + 3 * mt * mt * t * p1[1] + 3 * mt * t * t * p2[1] + t ** 3 * p3[1]))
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
        s = math.sqrt(lam)
        rx *= s
        ry *= s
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
    if not sweep and dt > 0:
        dt -= 2 * math.pi
    if sweep and dt < 0:
        dt += 2 * math.pi
    pts = []
    for i in range(n + 1):
        t = t1 + dt * i / n
        ct, st = math.cos(t), math.sin(t)
        pts.append((cx + rx * ct * cosphi - ry * st * sinphi,
                    cy + rx * ct * sinphi + ry * st * cosphi))
    return pts


def bounds(cmds, stroke_half=0.0):
    pts = []
    cx = cy = 0.0
    sx = sy = 0.0
    for c in cmds:
        if c[0] == 'M':
            cx, cy = c[1], c[2]
            sx, sy = cx, cy
            pts.append((cx, cy))
        elif c[0] == 'L':
            cx, cy = c[1], c[2]
            pts.append((cx, cy))
        elif c[0] == 'C':
            pts += cubic((cx, cy), (c[1], c[2]), (c[3], c[4]), (c[5], c[6]))
            cx, cy = c[5], c[6]
        elif c[0] == 'Q':
            pts += quad((cx, cy), (c[1], c[2]), (c[3], c[4]))
            cx, cy = c[3], c[4]
        elif c[0] == 'A':
            pts += arc_points(cx, cy, c[1], c[2], c[3], c[4], c[5], c[6], c[7])
            cx, cy = c[6], c[7]
        elif c[0] == 'Z':
            cx, cy = sx, sy
            pts.append((cx, cy))
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    return (min(xs) - stroke_half, max(xs) + stroke_half,
            min(ys) - stroke_half, max(ys) + stroke_half)


def main():
    xaml = open('src/OutlookAccountManager/MainWindow.xaml', encoding='utf-8').read()
    nav_start = xaml.find('x:Name="NavDashboard"')
    nav_end = xaml.find('</Button>', xaml.find('x:Name="NavSettings"')) + len('</Button>')
    nav = xaml[nav_start:nav_end]
    nav_nocomments = re.sub(r'<!--[\s\S]*?-->', '', nav)
    if 'RenderTransform' in nav_nocomments:
        print('FAIL: RenderTransform still present in nav — bake it into the path data (scripts/bake-nav-ink.py).')
        sys.exit(1)
    order = ['Dashboard', 'Accounts', 'Add', 'Create', 'Multi', 'Browser',
             'Builtin', 'MobileTab', 'Export', 'Logs', 'Settings']
    icons = {}
    for key in order:
        name = 'Nav' + key
        m = re.search(r'x:Name="' + name + r'"', xaml)
        end = xaml.find('</Button>', m.start())
        seg = xaml[m.start():end]
        # v0.42: several <Path> shapes per icon — union ALL of them.
        # v0.42 (gate fix): the Settings gear carries its geometry in
        # a nested PathGeometry Figures="..." (FillRule is a Geometry
        # property, not a Path property — a Path FillRule="EvenOdd"
        # does not compile, MC3072). Figures counts as geometry.
        datas = re.findall(r'Data="([^"]+)"', seg) + re.findall(r'Figures="([^"]+)"', seg)
        assert datas, name
        sw = re.search(r'StrokeThickness="([\d.]+)"', seg)
        stroke_half = float(sw.group(1)) / 2 if sw else 0.0
        icons[name] = (datas, stroke_half)
    assert len(icons) == 11, 'expected 11 nav icons, found %d' % len(icons)
    print('%-12s %6s %6s %6s %6s %6s %6s' % ('icon', 'x_min', 'x_max', 'x_ctr', 'y_min', 'y_max', 'y_ctr'))
    bad = []
    for name, (datas, sh) in icons.items():
        x0 = y0 = 1e9
        x1 = y1 = -1e9
        for d in datas:
            bx0, bx1, by0, by1 = bounds(parse_absolute(d), sh)
            x0, x1, y0, y1 = min(x0, bx0), max(x1, bx1), min(y0, by0), max(y1, by1)
        xc, yc = (x0 + x1) / 2, (y0 + y1) / 2
        print('%-12s %6.2f %6.2f %6.2f %6.2f %6.2f %6.2f' % (name, x0, x1, xc, y0, y1, yc))
        if abs(x0) > 0.05 or abs(yc - 12) > 0.05:
            bad.append(name)
    print()
    if bad:
        print('FAIL: baked ink not left-aligned (target x_min 0.00, y centre 12.00):', ', '.join(bad))
        sys.exit(1)
    print('PASS: all 11 baked ink left edges are 0.00 and y centres 12.00; no RenderTransform in nav.')


if __name__ == '__main__':
    main()
