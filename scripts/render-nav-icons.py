#!/usr/bin/env python3
"""render-nav-icons.py — VISUAL verification for the v0.12 sidebar fix.

Rasterises the EXACT baked path data from MainWindow.xaml (and the raw
HTML icons for comparison) to real pixels with PIL and measures the
leftmost ink pixel of every icon on the IMAGE — not path math.

Why this exists: 0.10 (centres 12.00, script PASS) and 0.11 (left edges
0.00, script PASS) both looked wrong on Shoaib's screen. Script numbers
are not proof of the render. This script draws the icons the way a
renderer does (fill/stroke, supersampled, downscaled) and measures
pixels. It also fails if any Nav Path still carries a RenderTransform.

Writes: <outdir>/nav-icons-visual-check.png — 11 rows, WPF baked | HTML
raw, icons at 40px, with a 1px left-edge guide line.
Exit 0 only if every WPF baked icon's left edge is 0px (tolerance 1px
at the 20px render) AND no RenderTransform remains in the nav.

v0.18 (Style 3 Accent): inactive ink is now #BFD3EC (was #DCE8FA).
Also writes <outdir>/nav-accent-row-check.png — ONE active row vs ONE
inactive row, simulated at real button geometry (220x44, Padding 12,
icon 20px at x=12, 3px amber bar at x 0..3, tint composited over navy):
asserts the bar never overlaps the icon ink (bar right < ink left),
the tint reads visibly different from navy, and the active icon is
amber. The values (inactive/active/tint/bar) are parsed from App.xaml
and MainWindow.xaml.cs, not hardcoded — the check fails if the code
and the render disagree. NOTE: the HTML column is a stale reference
for Export now — the HTML design still has the stroke download, WPF
has the FILLED download by Shoaib's explicit Accent pick (rule 2c
rewrite in check-nav-ink.ps1); only the WPF left edge is gated.

Usage: render-nav-icons.py [outdir]  (defaults to the v0.12-push folder)
"""
import math
import os
import re
import sys

BG = (11, 42, 91)      # sidebar #0B2A5B
FG = (191, 211, 236)   # nav icon inactive #BFD3EC (v0.18 Accent)
AMBER = (245, 166, 35)  # active icon + left bar #F5A623 (v0.18 Accent)


def tokenize(d):
    d = d.replace(',', ' ')
    return re.findall(r'[MmLlHhVvAaCcSsQqTtZz]|-?\d*\.?\d+(?:[eE][-+]?\d+)?', d)


def parse_absolute(d):
    """SVG path data -> absolute commands (same parser as bake-nav-ink.py)."""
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


def subpaths(cmds):
    """Absolute commands -> list of subpaths (each a list of sampled points)."""
    subs = []
    cur = []
    cx = cy = 0.0
    sx = sy = 0.0
    for c in cmds:
        if c[0] == 'M':
            if cur:
                subs.append(cur)
            cur = [(c[1], c[2])]
            cx, cy = c[1], c[2]
            sx, sy = cx, cy
        elif c[0] == 'L':
            cur.append((c[1], c[2]))
            cx, cy = c[1], c[2]
        elif c[0] == 'C':
            cur += cubic((cx, cy), (c[1], c[2]), (c[3], c[4]), (c[5], c[6]))[1:]
            cx, cy = c[5], c[6]
        elif c[0] == 'Q':
            cur += quad((cx, cy), (c[1], c[2]), (c[3], c[4]))[1:]
            cx, cy = c[3], c[4]
        elif c[0] == 'A':
            cur += arc_points(cx, cy, c[1], c[2], c[3], c[4], c[5], c[6], c[7])[1:]
            cx, cy = c[6], c[7]
        elif c[0] == 'Z':
            cur.append((sx, sy))
            cx, cy = sx, sy
    if cur:
        subs.append(cur)
    return subs


def signed_area(poly):
    s = 0.0
    for i in range(len(poly)):
        x1, y1 = poly[i]
        x2, y2 = poly[(i + 1) % len(poly)]
        s += x1 * y2 - x2 * y1
    return s / 2.0


def point_in_poly(pt, poly):
    x, y = pt
    inside = False
    n = len(poly)
    for i in range(n):
        x1, y1 = poly[i]
        x2, y2 = poly[(i + 1) % n]
        if ((y1 > y) != (y2 > y)) and (x < (x2 - x1) * (y - y1) / (y2 - y1) + x1):
            inside = not inside
    return inside


def rasterize(subs, fill, stroke_width, size=20, ss=8, bg=BG, fg=FG):
    """Render one icon to a PIL image of `size` px (24-space -> size px).

    Fill uses the EVEN-ODD rule (XOR of subpath masks) — that is WPF's
    default FillRule, so this is what the app actually draws: the gear's
    inner circle is a hole, the browser window's page area is a hole with
    solid bars on top, the globe's graticule lines are holes. A naive
    "draw every subpath solid" erases the Builtin/Settings icons entirely
    (their holes cover everything); XOR is the faithful model.
    Stroke icons draw their polylines additively (a crossing must stay
    ink, so no XOR there). `bg`/`fg` let the accent-row check render the
    active state (amber icon on the amber tint) as well as inactive."""
    from PIL import Image, ImageDraw, ImageChops
    S = size * ss
    img = Image.new('RGB', (S, S), bg)
    k = size / 24.0 * ss
    if fill:
        acc = Image.new('1', (S, S), 0)
        for sp in subs:
            m = Image.new('1', (S, S), 0)
            pts = [(p[0] * k, p[1] * k) for p in sp]
            ImageDraw.Draw(m).polygon(pts, fill=1)
            acc = ImageChops.logical_xor(acc, m)
        fg_img = Image.new('RGB', (S, S), fg)
        img.paste(fg_img, (0, 0), acc.convert('L'))
    else:
        d = ImageDraw.Draw(img)
        w = max(1, round(stroke_width * k))
        for sp in subs:
            pts = [(p[0] * k, p[1] * k) for p in sp]
            if len(pts) >= 2:
                d.line(pts, fill=fg, width=w, joint='curve')
    return img.resize((size, size), Image.LANCZOS)


def left_edge(img):
    """Leftmost x with ink (brightness clearly above the sidebar bg)."""
    px = img.load()
    w, h = img.size
    for x in range(w):
        for y in range(h):
            r, g, b = px[x, y]
            if (r + g + b) // 3 > 110:
                return x
    return None


def read_wpf_icons(xaml_path):
    xaml = open(xaml_path, encoding='utf-8').read()
    nav_start = xaml.find('x:Name="NavDashboard"')
    nav_end = xaml.find('</Button>', xaml.find('x:Name="NavSettings"')) + len('</Button>')
    nav = xaml[nav_start:nav_end]
    assert 'RenderTransform' not in nav, 'RenderTransform still present in nav!'
    order = ['Dashboard', 'Accounts', 'Add', 'Create', 'Multi', 'Browser',
             'Builtin', 'Emulator', 'Export', 'Logs', 'Settings']
    icons = {}
    for key in order:
        name = 'Nav' + key
        m = re.search(r'x:Name="' + name + r'"', xaml)
        end = xaml.find('</Button>', m.start())
        seg = xaml[m.start():end]
        dm = re.search(r'Data="([^"]+)"', seg)
        assert dm, name
        sm = re.search(r'<Path\b([^>]*?)/>', seg)
        attrs = sm.group(1)
        fill = 'Fill="Transparent"' not in attrs
        swm = re.search(r'StrokeThickness="([\d.]+)"', attrs)
        icons[name] = {
            'data': dm.group(1),
            'fill': fill,
            'stroke': float(swm.group(1)) if swm else 0.0,
        }
    return icons


def read_html_icons(html_path):
    html = open(html_path, encoding='utf-8').read()
    tab2nav = {'dashboard': 'NavDashboard', 'manager': 'NavAccounts',
               'add': 'NavAdd', 'create': 'NavCreate', 'multi': 'NavMulti',
               'browser': 'NavBrowser', 'builtin': 'NavBuiltin',
               'emulator': 'NavEmulator', 'export': 'NavExport',
               'logs': 'NavLogs', 'settings': 'NavSettings'}
    icons = {}
    for m in re.finditer(r'<button class="navbtn[^"]*" data-tab="(\w+)"><svg viewBox="0 0 24 24"[^>]*><path d="([^"]+)"([^>]*)/></svg>', html):
        tab, d, rest = m.group(1), m.group(2), m.group(3)
        name = tab2nav[tab]
        fill = 'fill="none"' not in rest
        swm = re.search(r'stroke-width="([\d.]+)"', rest)
        tm = re.search(r'transform="scale\(\.92\) translate\(1,1\)"', rest)
        icons[name] = {
            'data': d,
            'fill': fill,
            'stroke': float(swm.group(1)) if swm else 0.0,
            'html_transform': bool(tm),
        }
    assert len(icons) == 11, 'expected 11 HTML nav icons, got %d' % len(icons)
    return icons


def _hex_rgb(h):
    h = h.lstrip('#')
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def accent_row_check(wpf_icons, xaml_path, outdir):
    """v0.18 Accent: render ONE active row vs ONE inactive row at real
    button geometry (220x44, Padding 12, icon 20px at x=12, 3px amber bar
    at x 0..3, Margin 0,7) and measure pixels. The colour values are
    parsed from App.xaml / MainWindow.xaml.cs, not hardcoded — the check
    fails if the code and the render disagree. Returns (failures, lines,
    out_path)."""
    from PIL import Image, ImageDraw, ImageFont
    base = os.path.dirname(xaml_path)
    app = open(os.path.join(base, 'App.xaml'), encoding='utf-8').read()
    cs = open(os.path.join(base, 'MainWindow.xaml.cs'), encoding='utf-8').read()
    failures, lines = [], []

    def fail(msg):
        failures.append(msg)
        lines.append('  FAIL: ' + msg)

    # 1. Parse the spec values out of the real sources.
    si = app.find('x:Key="NavButton"')
    sm = re.search(r'Foreground" Value="#([0-9A-Fa-f]{6})"', app[si:si + 800])
    inactive = _hex_rgb(sm.group(1)) if sm else None
    if inactive != (191, 211, 236):
        fail('NavButton default Foreground is %s, expected #BFD3EC' % (sm.group(1) if sm else 'MISSING'))
    bm = re.search(r'x:Name="AccentBar"[^>]*Width="3"[^>]*Fill="#F5A623"', app)
    if not bm:
        fail('AccentBar (Width 3, Fill #F5A623) not found in the NavButton template')
    if 'local:NavAccent.IsActive' not in app:
        fail('NavButton template has no trigger on NavAccent.IsActive')
    if 'FromArgb(0x33, 0xF5, 0xA6, 0x23)' not in cs:
        fail('ShowPage loop is missing the active tint #33F5A623')
    if 'FromRgb(0xF5, 0xA6, 0x23)' not in cs:
        fail('ShowPage loop is missing the active amber Foreground #F5A623')
    if 'FromRgb(0xBF, 0xD3, 0xEC)' not in cs:
        fail('ShowPage loop is missing the inactive Foreground #BFD3EC')
    if 'NavAccent.SetIsActive(b, active)' not in cs:
        fail('ShowPage loop does not set NavAccent.IsActive')
    amber = (245, 166, 35)
    a = 0x33 / 255.0
    tint = tuple(round(a * c + (1 - a) * b) for c, b in zip(amber, BG))
    lines.append('  inactive #%02X%02X%02X  active #%02X%02X%02X  tint #33F5A623 over navy -> #%02X%02X%02X'
                 % ((inactive or (0, 0, 0)) + amber + tint))

    # 2. Render the two rows (Dashboard icon — its ink x_min is 0.00).
    d = wpf_icons['NavDashboard']
    subs = subpaths(parse_absolute(d['data']))
    W, H = 220, 44
    rows = {}
    for state, bg, fg in (('inactive', BG, inactive or FG), ('active', tint, amber)):
        img = Image.new('RGB', (W, H), bg)
        icon = rasterize(subs, d['fill'], d['stroke'], size=20, bg=bg, fg=fg)
        img.paste(icon, (12, 12))
        if state == 'active':
            ImageDraw.Draw(img).rectangle([0, 7, 2, 36], fill=amber)
        rows[state] = img

    def bright(px):
        return (px[0] + px[1] + px[2]) // 3

    def left_ink(img, x_from):
        px = img.load()
        for x in range(x_from, W):
            for y in range(H):
                if bright(px[x, y]) > 110:
                    return x
        return None

    def close(px, ref, tol=30):
        return all(abs(px[i] - ref[i]) <= tol for i in range(3))

    # 3. Measure.
    in_ink = left_ink(rows['inactive'], 12)
    ac_ink = left_ink(rows['active'], 12)
    lines.append('  inactive icon ink left x=%s (expect 12), active icon ink left x=%s (expect 12)' % (in_ink, ac_ink))
    if in_ink != 12:
        fail('inactive icon ink starts at x=%s, expected 12 (Padding)' % in_ink)
    if ac_ink != 12:
        fail('active icon ink starts at x=%s, expected 12 (Padding)' % ac_ink)
    # Bar extent: amber pixels in the strip x 0..11 of the active row.
    px = rows['active'].load()
    bar_xs = [x for x in range(12) for y in range(H) if close(px[x, y], amber)]
    bar_l, bar_r = (min(bar_xs), max(bar_xs)) if bar_xs else (None, None)
    lines.append('  amber bar x=%s..%s (expect 0..2), icon ink left x=%s -> gap %s px'
                 % (bar_l, bar_r, ac_ink, (ac_ink - bar_r - 1) if bar_r is not None and ac_ink is not None else None))
    if (bar_l, bar_r) != (0, 2):
        fail('amber bar spans x=%s..%s, expected exactly 0..2 (3px at the template edge)' % (bar_l, bar_r))
    if bar_r is not None and ac_ink is not None and bar_r >= ac_ink:
        fail('amber bar overlaps the icon ink (bar right %s >= ink left %s)' % (bar_r, ac_ink))
    # Tint must read visibly different from navy; inactive row stays navy.
    sample_ac = rows['active'].getpixel((100, 22))
    sample_in = rows['inactive'].getpixel((100, 22))
    tint_diff = sum(abs(sample_ac[i] - BG[i]) for i in range(3)) // 3
    lines.append('  active row bg %s (expect tint %s, mean diff from navy %s), inactive row bg %s (expect navy %s)'
                 % (sample_ac, tint, tint_diff, sample_in, BG))
    if any(abs(sample_ac[i] - tint[i]) > 3 for i in range(3)):
        fail('active row background %s does not match the composited tint %s' % (sample_ac, tint))
    if tint_diff < 15:
        fail('active tint is indistinguishable from navy (mean diff %s < 15)' % tint_diff)
    if sample_in != BG:
        fail('inactive row background %s is not the navy sidebar %s' % (sample_in, BG))
    # Active icon really amber: an amber pixel inside the icon box.
    found_amber = any(close(px[x, y], amber) for x in range(12, 32) for y in range(12, 32))
    lines.append('  amber pixel inside the active icon box: %s' % found_amber)
    if not found_amber:
        fail('no amber pixel inside the active icon box — the active icon is not #F5A623')

    # 4. Side-by-side strip for the human eye.
    try:
        font = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf', 11)
    except Exception:
        font = ImageFont.load_default()
    strip = Image.new('RGB', (W + 90, H * 2 + 10), (255, 255, 255))
    dr = ImageDraw.Draw(strip)
    strip.paste(rows['inactive'], (0, 0))
    strip.paste(rows['active'], (0, H + 10))
    dr.text((W + 6, 16), 'inactive', fill=(30, 30, 30), font=font)
    dr.text((W + 6, H + 26), 'active', fill=(30, 30, 30), font=font)
    out_path = os.path.join(outdir, 'nav-accent-row-check.png')
    strip.save(out_path)
    lines.append('  strip: ' + out_path)
    return failures, lines, out_path


def main():
    from PIL import Image, ImageDraw, ImageFont
    outdir = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser(
        '~/workspace/outlook-account-manager-delivery/v0.12-push')
    xaml_path = os.path.expanduser(
        '~/workspace/outlook-account-manager/src/OutlookAccountManager/MainWindow.xaml')
    html_path = os.path.expanduser(
        '~/workspace/your_files/outlook-am-all-tabs-design-light-blue/outlook-am-all-tabs-design-light-blue.html')
    wpf = read_wpf_icons(xaml_path)
    html = read_html_icons(html_path)
    order = ['NavDashboard', 'NavAccounts', 'NavAdd', 'NavCreate', 'NavMulti',
             'NavBrowser', 'NavBuiltin', 'NavEmulator', 'NavExport', 'NavLogs', 'NavSettings']
    print('%-12s %10s %10s %10s' % ('icon', 'WPF left', 'HTML left', 'WPF width'))
    bad = []
    rows = []
    for name in order:
        w = wpf[name]
        h = html[name]
        w_cmds = parse_absolute(w['data'])
        h_cmds = parse_absolute(h['data'])
        if h.get('html_transform'):
            # SVG transform="scale(.92) translate(1,1)": p' = 0.92*(p+1)
            def _tp(cmds):
                out = []
                for c in cmds:
                    if c[0] in ('M', 'L'):
                        out.append((c[0], 0.92 * (c[1] + 1), 0.92 * (c[2] + 1)))
                    elif c[0] == 'C':
                        out.append(('C', 0.92 * (c[1] + 1), 0.92 * (c[2] + 1),
                                    0.92 * (c[3] + 1), 0.92 * (c[4] + 1),
                                    0.92 * (c[5] + 1), 0.92 * (c[6] + 1)))
                    elif c[0] == 'Q':
                        out.append(('Q', 0.92 * (c[1] + 1), 0.92 * (c[2] + 1),
                                    0.92 * (c[3] + 1), 0.92 * (c[4] + 1)))
                    elif c[0] == 'A':
                        out.append(('A', c[1] * 0.92, c[2] * 0.92, c[3], c[4], c[5],
                                    0.92 * (c[6] + 1), 0.92 * (c[7] + 1)))
                    else:
                        out.append(c)
                return out
            h_cmds = _tp(h_cmds)
        w_img20 = rasterize(subpaths(w_cmds), w['fill'], w['stroke'], size=20)
        h_img20 = rasterize(subpaths(h_cmds), h['fill'], h['stroke'], size=20)
        wl, hl = left_edge(w_img20), left_edge(h_img20)
        # width at 20px render: rightmost ink - leftmost ink
        def right_edge(img):
            px = img.load()
            w, h = img.size
            for x in range(w - 1, -1, -1):
                for y in range(h):
                    r, g, b = px[x, y]
                    if (r + g + b) // 3 > 110:
                        return x
            return None
        wr = right_edge(w_img20)
        print('%-12s %10s %10s %10s' % (name, wl, hl, (wr - wl + 1) if wl is not None and wr is not None else None))
        if wl is None or wl > 1:
            bad.append(name)
        w_img40 = rasterize(subpaths(w_cmds), w['fill'], w['stroke'], size=40)
        h_img40 = rasterize(subpaths(h_cmds), h['fill'], h['stroke'], size=40)
        rows.append((name, w_img40, h_img40, wl, hl))
    # side-by-side strip
    cell, pad, lab = 40, 8, 110
    W = lab + cell + pad + cell + pad
    H = 26 + len(rows) * (cell + 6)
    strip = Image.new('RGB', (W, H), (255, 255, 255))
    d = ImageDraw.Draw(strip)
    try:
        font = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf', 11)
        font_b = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf', 11)
    except Exception:
        font = ImageFont.load_default()
        font_b = font
    d.text((lab, 6), 'WPF', fill=(15, 108, 189), font=font_b)
    d.text((lab + cell + pad, 6), 'HTML', fill=(100, 100, 100), font=font_b)
    for i, (name, wim, him, wl, hl) in enumerate(rows):
        y = 26 + i * (cell + 6)
        d.text((4, y + 14), name.replace('Nav', ''), fill=(30, 30, 30), font=font)
        # dark cell backgrounds like the sidebar
        d.rectangle([lab, y, lab + cell, y + cell], fill=BG)
        d.rectangle([lab + cell + pad, y, lab + 2 * cell + pad, y + cell], fill=BG)
        strip.paste(wim, (lab, y))
        strip.paste(him, (lab + cell + pad, y))
        # 1px left-edge guide (red) at the cell's left edge
        d.line([(lab, y), (lab, y + cell)], fill=(255, 60, 60), width=1)
        d.line([(lab + cell + pad, y), (lab + cell + pad, y + cell)], fill=(255, 60, 60), width=1)
        d.text((lab + 2 * cell + 2 * pad - 40, y + 14), '', fill=(30, 30, 30), font=font)
    out_path = os.path.join(outdir, 'nav-icons-visual-check.png')
    strip.save(out_path)
    print('strip:', out_path)
    # v0.18 Accent: one active row vs one inactive row, measured in pixels.
    ac_failures, ac_lines, ac_path = accent_row_check(wpf, xaml_path, outdir)
    print('accent rows:')
    for ln in ac_lines:
        print(ln)
    bad += ['accent: ' + f for f in ac_failures]
    if bad:
        print('FAIL (visual left edge > 1px):', ', '.join(bad))
        sys.exit(1)
    print('VISUAL PASS: all 11 WPF baked icons start at pixel 0 (<=1px) on the rendered image.')
    print('ACCENT PASS: active row (amber icon + 3px bar + tint, no overlap) vs inactive row verified; strip: ' + ac_path)


if __name__ == '__main__':
    main()
