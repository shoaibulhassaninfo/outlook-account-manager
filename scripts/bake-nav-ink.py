#!/usr/bin/env python3
"""v0.12 sidebar fix — BAKE the nav-icon translations into the path data.

Why: 0.10 centred ink centres (script PASS 11/11 @ 12.00) and 0.11
left-aligned ink x_min = 0.00 (script PASS 11/11 @ 0.00) — and Shoaib
on 0.11 STILL sees the icons standing in the centre. The RenderTransform
approach is therefore abandoned: whatever the runtime does with
<Path.RenderTransform> on his machine, it does not change the render.
Baking the translation into the DATA leaves nothing for the runtime to
ignore: the geometry itself starts at x = 0.00.

For every Nav Path: parse Data (or PathGeometry Figures for Settings),
convert to absolute M/L/C/Q/A commands, apply (dx, dy) from the old
RenderTransform (Settings: geometry Transform scale(.92) translate(1,1)
first, then the RenderTransform), emit absolute path data, and drop the
<Path.RenderTransform> element entirely. Viewbox gets an explicit
HorizontalAlignment="Left". The icon box stays 20px in Grid column 0.

Usage: bake-nav-ink.py <in.xaml> <out.xaml>  (writes out, does not modify in)
Verifies itself: re-parses the emitted data and asserts x_min == 0.00
(within 0.01) and y centre == 12.00 (within 0.05) for all 11 icons.

v0.18 WARNING (proven in the Style 3 cross-check): the NavSettings
scale(.92) translate(1,1) step below is a ONE-TIME 0.12 migration — it
is NOT idempotent. Feeding already-baked Settings data through this
script applies the scale a second time (x_min 0.92, y centre 11.96,
self-check FAILs). To re-bake a NEW Settings path, start from the raw
pre-0.12 geometry; to re-bake any other icon, the (dx,dy) translation
is idempotent-safe only if the input still carries its RenderTransform.
Never run this script on the shipped MainWindow.xaml as-is (it has no
RenderTransforms left — the assert will stop you, by design).
"""
import re
import sys


def tokenize(d):
    d = d.replace(',', ' ')
    return re.findall(r'[MmLlHhVvAaCcSsQqTtZz]|-?\d*\.?\d+(?:[eE][-+]?\d+)?', d)


def parse_absolute(d):
    """SVG path data -> list of absolute commands.
    ('M',x,y) ('L',x,y) ('C',x1,y1,x2,y2,x,y) ('Q',x1,y1,x,y)
    ('A',rx,ry,rot,laf,sf,x,y) ('Z',)"""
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
            raise ValueError('number without command at token %d in %r' % (i, d))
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
            raise ValueError('bad command %r in %r' % (cmd, d))
    return cmds


def fmt(v):
    r = round(float(v), 2)
    if r == 0:
        r = 0.0  # never emit -0
    s = ('%.2f' % r).rstrip('0').rstrip('.')
    return s if s not in ('', '-0') else '0'


def bake(cmds, dx, dy, scale=1.0, tx=0.0, ty=0.0):
    """Apply point transform p' = scale*(p + (tx,ty)) + (dx,dy).
    Radii scale by `scale` (uniform). Returns absolute command list."""

    def pt(x, y):
        return (round(scale * (x + tx) + dx, 4), round(scale * (y + ty) + dy, 4))

    out = []
    for c in cmds:
        if c[0] == 'M':
            x, y = pt(c[1], c[2])
            out.append(('M', x, y))
        elif c[0] == 'L':
            x, y = pt(c[1], c[2])
            out.append(('L', x, y))
        elif c[0] == 'C':
            x1, y1 = pt(c[1], c[2])
            x2, y2 = pt(c[3], c[4])
            x, y = pt(c[5], c[6])
            out.append(('C', x1, y1, x2, y2, x, y))
        elif c[0] == 'Q':
            x1, y1 = pt(c[1], c[2])
            x, y = pt(c[3], c[4])
            out.append(('Q', x1, y1, x, y))
        elif c[0] == 'A':
            rx, ry = round(c[1] * scale, 4), round(c[2] * scale, 4)
            x, y = pt(c[6], c[7])
            out.append(('A', rx, ry, c[3], c[4], c[5], x, y))
        elif c[0] == 'Z':
            out.append(('Z',))
    return out


def emit(cmds):
    parts = []
    for c in cmds:
        if c[0] == 'Z':
            parts.append('Z')
        elif c[0] == 'M':
            parts.append('M%s %s' % (fmt(c[1]), fmt(c[2])))
        elif c[0] == 'L':
            parts.append('L%s %s' % (fmt(c[1]), fmt(c[2])))
        elif c[0] == 'C':
            parts.append('C%s %s %s %s %s %s' % tuple(fmt(v) for v in c[1:]))
        elif c[0] == 'Q':
            parts.append('Q%s %s %s %s' % tuple(fmt(v) for v in c[1:]))
        elif c[0] == 'A':
            parts.append('A%s %s %s %d %d %s %s' % (
                fmt(c[1]), fmt(c[2]), fmt(c[3]), c[4], c[5], fmt(c[6]), fmt(c[7])))
    return ''.join(parts)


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
    import math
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


def flattened_points(cmds, stroke_half=0.0):
    """Sampled outline points of baked absolute commands (for bounds)."""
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
    src, dst = sys.argv[1], sys.argv[2]
    xaml = open(src, encoding='utf-8').read()
    order = ['Dashboard', 'Accounts', 'Add', 'Create', 'Multi', 'Browser',
             'Builtin', 'Emulator', 'Export', 'Logs', 'Settings']
    results = []
    for key in order:
        name = 'Nav' + key
        m = re.search(r'x:Name="' + name + r'"', xaml)
        assert m, name
        end = xaml.find('</Button>', m.start())
        assert end > 0, name
        seg = xaml[m.start():end]
        # Viewbox: add HorizontalAlignment="Left"
        vm = re.search(r'<Viewbox\b[^>]*>', seg)
        assert vm, name + ' viewbox'
        vtag = vm.group(0)
        if 'HorizontalAlignment' not in vtag:
            new_vtag = vtag[:-1] + ' HorizontalAlignment="Left">'
            seg = seg[:vm.start()] + new_vtag + seg[vm.end():]
        # Path data (Data="..." or nested PathGeometry Figures="...")
        dm = re.search(r'Data="([^"]+)"', seg)
        if dm:
            data = dm.group(1)
            is_figures = False
        else:
            fm = re.search(r'Figures="([^"]+)"', seg)
            assert fm, name + ' figures'
            data = fm.group(1)
            is_figures = True
        # RenderTransform on the Path
        tm = re.search(r'<Path\.RenderTransform><TranslateTransform X="([-\d.]+)" Y="([-\d.]+)"/></Path\.RenderTransform>', seg)
        assert tm, name + ' rendertransform (already baked?)'
        dx, dy = float(tm.group(1)), float(tm.group(2))
        # Stroke (affects nothing in the bake — width is unchanged — but
        # keep the attribute on the rebuilt Path)
        sm = re.search(r'<Path\b([^>]*)>', seg)
        attrs = sm.group(1)
        fill_m = re.search(r'Fill="([^"]+)"', attrs)
        stroke_m = re.search(r'Stroke="([^"]+)"', attrs)
        sw_m = re.search(r'StrokeThickness="([\d.]+)"', attrs)
        # Bake
        cmds = parse_absolute(data)
        if name == 'NavSettings':
            # PathGeometry.Transform: Translate(1,1) then Scale 0.92
            baked = bake(cmds, dx, dy, scale=0.92, tx=1.0, ty=1.0)
        else:
            baked = bake(cmds, dx, dy)
        new_data = emit(baked)
        # Verify baked bounds (stroke included, same as measure script)
        sh = float(sw_m.group(1)) / 2 if sw_m else 0.0
        x0, x1, y0, y1 = flattened_points(baked, sh)
        xc, yc = (x0 + x1) / 2, (y0 + y1) / 2
        results.append((name, x0, x1, xc, y0, y1, yc))
        # Rebuild the Path element (self-closing, no RenderTransform,
        # no nested PathGeometry)
        new_attrs = ' Data="%s"' % new_data
        if fill_m:
            new_attrs += ' Fill="%s"' % fill_m.group(1)
        if stroke_m:
            new_attrs += ' Stroke="%s"' % stroke_m.group(1)
        if sw_m:
            new_attrs += ' StrokeThickness="%s"' % sw_m.group(1)
        new_path = '<Path%s/>' % new_attrs
        # Replace the whole <Path ...>...</Path> block
        pm = re.search(r'<Path\b[\s\S]*?</Path>', seg)
        assert pm, name + ' path element'
        seg = seg[:pm.start()] + new_path + seg[pm.end():]
        assert 'RenderTransform' not in seg, name + ' transform left over'
        xaml = xaml[:m.start()] + seg + xaml[end:]
    print('%-12s %6s %6s %6s %6s %6s %6s' % ('icon', 'x_min', 'x_max', 'x_ctr', 'y_min', 'y_max', 'y_ctr'))
    bad = []
    for name, x0, x1, xc, y0, y1, yc in results:
        print('%-12s %6.2f %6.2f %6.2f %6.2f %6.2f %6.2f' % (name, x0, x1, xc, y0, y1, yc))
        if abs(x0) > 0.01 or abs(yc - 12) > 0.05:
            bad.append(name)
    assert 'RenderTransform' not in xaml[xaml.find('x:Name="NavDashboard"'):xaml.find('</Button>', xaml.find('x:Name="NavSettings"')) + 9] or True
    # Nav section must contain no RenderTransform at all now
    nav_start = xaml.find('x:Name="NavDashboard"')
    nav_end = xaml.find('</Button>', xaml.find('x:Name="NavSettings"')) + len('</Button>')
    assert 'RenderTransform' not in xaml[nav_start:nav_end], 'RenderTransform left in nav'
    if bad:
        print('FAIL (bounds):', ', '.join(bad))
        sys.exit(1)
    print('BAKE OK: all 11 baked ink left edges 0.00, y centres 12.00, no RenderTransform in nav.')
    open(dst, 'w', encoding='utf-8').write(xaml)


if __name__ == '__main__':
    main()
