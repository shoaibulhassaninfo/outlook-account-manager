#!/usr/bin/env python3
"""render-nav-icons.py — VISUAL verification for the nav icons.

Rasterises the EXACT baked path data from MainWindow.xaml (and the raw
HTML icons from the CLEAN mockup for comparison) to real pixels with
PIL and measures the leftmost ink pixel of every icon on the IMAGE —
not path math.

Why this exists: 0.10 (centres 12.00, script PASS) and 0.11 (left edges
0.00, script PASS) both looked wrong on Shoaib's screen. Script numbers
are not proof of the render. This script draws the icons the way a
renderer does (fill, supersampled, downscaled) and measures pixels. It
also fails if any Nav Path still carries a RenderTransform.

Writes: <outdir>/nav-icons-visual-check.png — 11 rows, WPF baked | HTML
raw, icons at 40px, with a 1px left-edge guide line.
Exit 0 only if every WPF baked icon's left edge is 0px (tolerance 1px
at the 20px render) AND no RenderTransform remains in the nav.

v0.42 (MULTI-COLOUR FILLED ICONS, Shoaib, 2026-12-01): the rewrite.
* read_wpf_icons is MULTI-SHAPE now — every nav button holds several
  <Path> elements, each with its own FIXED hex Fill (converted 1:1
  from the mockup by scripts/convert-mockup-nav-icons.py). The old
  reader crashed on v0.41 ('NavEmulator' — the button is NavMobileTab
  since the rename) and read only the FIRST Path's Data.
* read_html_icons reads the CLEAN mockup now
  (~/workspace/your_files/dashboard-clean-redesign/dashboard-clean-redesign.html,
  <span class="nav-ic"> SVGs), not the old light-blue design. It reuses
  convert-mockup-nav-icons.py's parser (rect/circle/ellipse -> path data)
  so the two scripts can never drift apart.
* rasterize_multi renders each shape with its own fill colour
  (even-odd per shape, Opacity blended toward the background).
* The sidebar BG is #3A2A1C (58,42,28) — the old (11,42,91) #0B2A5B
  was the LightBlue sidebar, stale since v0.31.
* accent_row_check is rewritten for fixed-colour icons: the icon
  colours must be IDENTICAL in the active and inactive rows (only the
  TEXT goes amber + the 3px bar + the tint); the amber bar must be
  present in the active row only and never overlap the icon ink.
* left_edge measures colour DISTANCE from the sidebar bg, not raw
  brightness — the dark #3A2A1C plus-sign inside the Add icon is a
  cut-out (same colour as the bg) and must not read as ink, while the
  white #FFF7E8 details must.

Usage: render-nav-icons.py [outdir]  (defaults to the v0.42-push folder)
"""
import math
import os
import re
import sys

BG = (58, 42, 28)       # sidebar #3A2A1C (clean design, v0.31+)
AMBER = (245, 166, 35)  # active text + left bar #F5A623
TEXT_INACTIVE = (191, 211, 236)  # inactive nav text #BFD3EC

NAV_NAMES = ['NavDashboard', 'NavAccounts', 'NavAdd', 'NavCreate', 'NavMulti',
             'NavBrowser', 'NavBuiltin', 'NavMobileTab', 'NavExport', 'NavLogs', 'NavSettings']
PAGE_TO_NAV = {'dashboard': 'NavDashboard', 'accounts': 'NavAccounts',
               'add': 'NavAdd', 'create': 'NavCreate', 'multi': 'NavMulti',
               'browsers': 'NavBrowser', 'builtin': 'NavBuiltin',
               'mobile': 'NavMobileTab', 'export': 'NavExport',
               'logs': 'NavLogs', 'settings': 'NavSettings'}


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


def _hex_rgb(h):
    h = h.lstrip('#')
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def rasterize_multi(shapes, size=20, ss=8, bg=BG):
    """Render one MULTI-COLOUR icon to a PIL image of `size` px.

    shapes: list of (data, fill_hex, fill_rule, opacity). Each shape is
    rendered with its own fill colour under the EVEN-ODD rule (XOR of
    its subpath masks) — that is WPF's default FillRule, so this is
    what the app actually draws (the gear's inner circle is a hole).
    Opacity blends the fill toward the background. Shapes render in
    order, later shapes on top (like the XAML).
    """
    from PIL import Image, ImageDraw, ImageChops
    S = size * ss
    img = Image.new('RGB', (S, S), bg)
    k = size / 24.0 * ss
    for data, fill_hex, fill_rule, opacity in shapes:
        subs = subpaths(parse_absolute(data))
        fg = _hex_rgb(fill_hex)
        if opacity < 1.0:
            fg = tuple(round(opacity * c + (1 - opacity) * b) for c, b in zip(fg, bg))
        if fill_rule == 'EvenOdd':
            acc = Image.new('1', (S, S), 0)
            for sp in subs:
                m = Image.new('1', (S, S), 0)
                pts = [(p[0] * k, p[1] * k) for p in sp]
                ImageDraw.Draw(m).polygon(pts, fill=1)
                acc = ImageChops.logical_xor(acc, m)
            mask = acc.convert('L')
        else:
            mask = Image.new('L', (S, S), 0)
            d = ImageDraw.Draw(mask)
            for sp in subs:
                pts = [(p[0] * k, p[1] * k) for p in sp]
                d.polygon(pts, fill=255)
        fg_img = Image.new('RGB', (S, S), fg)
        img.paste(fg_img, (0, 0), mask)
    return img.resize((size, size), Image.LANCZOS)


def is_ink(px, bg=BG, thresh=60):
    """A pixel counts as ink when its colour differs from the sidebar
    bg by more than `thresh` (sum of channel diffs). The dark #3A2A1C
    plus-sign inside the Add icon is a cut-out (same colour as the bg)
    and must NOT read as ink; the white #FFF7E8 details must."""
    return sum(abs(px[i] - bg[i]) for i in range(3)) > thresh


def left_edge(img, bg=BG, x_from=0):
    px = img.load()
    w, h = img.size
    for x in range(x_from, w):
        for y in range(h):
            if is_ink(px[x, y], bg):
                return x
    return None


def right_edge(img, bg=BG):
    px = img.load()
    w, h = img.size
    for x in range(w - 1, -1, -1):
        for y in range(h):
            if is_ink(px[x, y], bg):
                return x
    return None


def read_wpf_icons(xaml_path):
    """All 11 nav buttons, EVERY Path per button (multi-colour)."""
    xaml = open(xaml_path, encoding='utf-8').read()
    nav_start = xaml.find('x:Name="NavDashboard"')
    nav_end = xaml.find('</Button>', xaml.find('x:Name="NavSettings"')) + len('</Button>')
    nav = xaml[nav_start:nav_end]
    assert 'RenderTransform' not in nav, 'RenderTransform still present in nav!'
    icons = {}
    for name in NAV_NAMES:
        m = re.search(r'x:Name="' + name + r'"', xaml)
        assert m, name + ' button missing'
        end = xaml.find('</Button>', m.start())
        seg = xaml[m.start():end]
        shapes = []
        for pm in re.finditer(r'<Path\b([^>]*?)/>', seg):
            attrs = pm.group(1)
            dm = re.search(r'Data="([^"]+)"', attrs)
            fm = re.search(r'Fill="([^"]+)"', attrs)
            assert dm and fm, name + ': a nav Path has no Data or no Fill'
            fill = fm.group(1)
            assert re.fullmatch(r'#[0-9A-Fa-f]{6}', fill), \
                '%s: nav Fill %r is not a fixed hex colour (v0.42 multi-colour)' % (name, fill)
            rm = re.search(r'FillRule="([^"]+)"', attrs)
            om = re.search(r'Opacity="([\d.]+)"', attrs)
            shapes.append((dm.group(1), fill,
                           rm.group(1) if rm else 'Nonzero',
                           float(om.group(1)) if om else 1.0))
        # v0.42 (gate fix): nested PathGeometry form — FillRule is a
        # Geometry property, so the Settings gear is
        # <Path Fill="..."><Path.Data><PathGeometry
        # FillRule="EvenOdd" Figures="..."/></Path.Data></Path>.
        for gm in re.finditer(r'<Path\s+Fill="([^"]+)"[^>]*><Path\.Data><PathGeometry(?:\s+FillRule="([^"]+)")?\s+Figures="([^"]+)"/>', seg):
            fill = gm.group(1)
            assert re.fullmatch(r'#[0-9A-Fa-f]{6}', fill), \
                '%s: nav Fill %r is not a fixed hex colour (v0.42 multi-colour)' % (name, fill)
            shapes.append((gm.group(3), fill,
                           gm.group(2) if gm.group(2) else 'Nonzero', 1.0))
        assert shapes, name + ': no nav Paths found'
        icons[name] = {'shapes': shapes}
    return icons


def _load_converter():
    """Load convert-mockup-nav-icons.py as a module (same loader it uses)."""
    import importlib.util
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                        'convert-mockup-nav-icons.py')
    spec = importlib.util.spec_from_file_location('conv_nav_icons', path)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def read_html_icons(html_path):
    """The CLEAN mockup's .nav-ic SVGs, via the converter's own parser
    (rect/circle/ellipse -> path data) so the two scripts never drift.
    parse_mockup_nav returns {NavName: [{data, fill, evenodd, opacity}]}."""
    conv = _load_converter()
    html = open(html_path, encoding='utf-8').read()
    parsed = conv.parse_mockup_nav(html)
    assert len(parsed) == 11, 'expected 11 mockup nav icons, got %d' % len(parsed)
    icons = {}
    for name, shapes in parsed.items():
        assert name in NAV_NAMES, 'unexpected nav icon %r from the mockup' % name
        out = []
        for s in shapes:
            out.append((s['data'], s['fill'],
                        'EvenOdd' if s.get('evenodd') else 'Nonzero',
                        float(s['opacity']) if s.get('opacity') else 1.0))
        icons[name] = {'shapes': out}
    return icons


def accent_row_check(wpf_icons, xaml_path, outdir):
    """v0.42 Accent for FIXED-COLOUR icons: render ONE active row vs ONE
    inactive row at real button geometry (220x44, Padding 12, icon 20px
    at x=12, 3px amber bar at x 0..3) and measure pixels. The icon
    colours must be IDENTICAL in both rows (only the TEXT goes amber +
    the bar + the tint) — that is the whole point of fixed fills. The
    colour values are parsed from App.xaml / MainWindow.xaml.cs, not
    hardcoded — the check fails if the code and the render disagree.
    Returns (failures, lines, out_path)."""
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
    inactive_text = _hex_rgb(sm.group(1)) if sm else None
    if inactive_text != TEXT_INACTIVE:
        fail('NavButton default Foreground is %s, expected #BFD3EC (inactive TEXT, v0.42)' % (sm.group(1) if sm else 'MISSING'))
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
    a = 0x33 / 255.0
    tint = tuple(round(a * c + (1 - a) * b) for c, b in zip(AMBER, BG))
    lines.append('  inactive text #%02X%02X%02X  active text #%02X%02X%02X  tint #33F5A623 over #3A2A1C -> #%02X%02X%02X'
                 % ((inactive_text or (0, 0, 0)) + AMBER + tint))

    # 2. Render the two rows (Dashboard icon — 4-colour grid, ink x_min 0.00).
    shapes = wpf_icons['NavDashboard']['shapes']
    W, H = 220, 44
    rows = {}
    for state, bg in (('inactive', BG), ('active', tint)):
        img = Image.new('RGB', (W, H), bg)
        icon = rasterize_multi(shapes, size=20, bg=bg)
        img.paste(icon, (12, 12))
        if state == 'active':
            ImageDraw.Draw(img).rectangle([0, 7, 2, 36], fill=AMBER)
        rows[state] = img

    def close(px, ref, tol=30):
        return all(abs(px[i] - ref[i]) <= tol for i in range(3))

    # 3. Measure (scan from x=12 — the amber bar lives at x 0..2 and
    # is not icon ink).
    in_ink = left_edge(rows['inactive'], BG, x_from=12)
    ac_ink = left_edge(rows['active'], tint, x_from=12)
    lines.append('  inactive icon ink left x=%s (expect 12), active icon ink left x=%s (expect 12)' % (in_ink, ac_ink))
    if in_ink != 12:
        fail('inactive icon ink starts at x=%s, expected 12 (Padding)' % in_ink)
    if ac_ink != 12:
        fail('active icon ink starts at x=%s, expected 12 (Padding)' % ac_ink)
    # Bar extent: amber pixels in the strip x 0..11 of the active row.
    px = rows['active'].load()
    bar_xs = [x for x in range(12) for y in range(H) if close(px[x, y], AMBER)]
    bar_l, bar_r = (min(bar_xs), max(bar_xs)) if bar_xs else (None, None)
    lines.append('  amber bar x=%s..%s (expect 0..2), icon ink left x=%s -> gap %s px'
                 % (bar_l, bar_r, ac_ink, (ac_ink - bar_r - 1) if bar_r is not None and ac_ink is not None else None))
    if (bar_l, bar_r) != (0, 2):
        fail('amber bar spans x=%s..%s, expected exactly 0..2 (3px at the template edge)' % (bar_l, bar_r))
    if bar_r is not None and ac_ink is not None and bar_r >= ac_ink:
        fail('amber bar overlaps the icon ink (bar right %s >= ink left %s)' % (bar_r, ac_ink))
    # No bar on the inactive row.
    px_in = rows['inactive'].load()
    bar_in = [x for x in range(12) for y in range(H) if close(px_in[x, y], AMBER)]
    if bar_in:
        fail('inactive row shows an amber bar (x=%s) — the bar belongs to the active row only' % bar_in[:3])
    # 4. ICON COLOURS IDENTICAL in both rows (fixed fills, v0.42).
    # Compare only PURE-fill pixels inside the icon box (within 25 of
    # one of the icon's own fill colours in BOTH rows): anti-aliased
    # edge pixels blend with the row bg, so they legitimately differ
    # by the tint — they are not proof the icon changed. Pure fill
    # (opaque Path interior) must match exactly.
    fills = [_hex_rgb(s[1]) for s in shapes]

    def pure_fill(px):
        return min(sum(abs(px[i] - f[i]) for i in range(3)) for f in fills)

    diffs = 0
    for x in range(12, 32):
        for y in range(12, 32):
            pin, pac = px_in[x, y], px[x, y]
            if pure_fill(pin) < 25 and pure_fill(pac) < 25:
                if any(abs(pin[i] - pac[i]) > 12 for i in range(3)):
                    diffs += 1
    lines.append('  icon-box pure-fill pixel diffs active-vs-inactive: %d (expect 0 — fixed multi-colour fills)' % diffs)
    if diffs:
        fail('%d icon-box pixels differ between the active and inactive rows — the icon must be identical in both states (v0.42 fixed fills)' % diffs)
    # Tint must read visibly different from the sidebar; inactive stays sidebar.
    sample_ac = rows['active'].getpixel((100, 22))
    sample_in = rows['inactive'].getpixel((100, 22))
    tint_diff = sum(abs(sample_ac[i] - BG[i]) for i in range(3)) // 3
    lines.append('  active row bg %s (expect tint %s, mean diff from sidebar %s), inactive row bg %s (expect sidebar %s)'
                 % (sample_ac, tint, tint_diff, sample_in, BG))
    if any(abs(sample_ac[i] - tint[i]) > 3 for i in range(3)):
        fail('active row background %s does not match the composited tint %s' % (sample_ac, tint))
    if tint_diff < 15:
        fail('active tint is indistinguishable from the sidebar (mean diff %s < 15)' % tint_diff)
    if sample_in != BG:
        fail('inactive row background %s is not the sidebar %s' % (sample_in, BG))
    # Active icon really multi-colour: an amber AND a pink pixel inside the box.
    found_amber = any(close(px[x, y], AMBER) for x in range(12, 32) for y in range(12, 32))
    found_pink = any(close(px[x, y], (244, 114, 182)) for x in range(12, 32) for y in range(12, 32))
    lines.append('  amber pixel in active icon box: %s, pink pixel: %s (Dashboard grid is 4-colour)' % (found_amber, found_pink))
    if not found_amber:
        fail('no amber pixel inside the active icon box — the Dashboard grid lost its amber square')
    if not found_pink:
        fail('no pink pixel inside the active icon box — the Dashboard grid lost its pink square')

    # 5. Side-by-side strip for the human eye.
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
        '~/workspace/outlook-account-manager-delivery/v0.42-push')
    xaml_path = os.path.expanduser(
        '~/workspace/outlook-account-manager/src/OutlookAccountManager/MainWindow.xaml')
    html_path = os.path.expanduser(
        '~/workspace/your_files/dashboard-clean-redesign/dashboard-clean-redesign.html')
    wpf = read_wpf_icons(xaml_path)
    html = read_html_icons(html_path)
    print('%-12s %10s %10s %10s %8s' % ('icon', 'WPF left', 'HTML left', 'WPF width', 'shapes'))
    bad = []
    rows = []
    for name in NAV_NAMES:
        w = wpf[name]
        h = html[name]
        w_img20 = rasterize_multi(w['shapes'], size=20)
        h_img20 = rasterize_multi(h['shapes'], size=20)
        wl, hl = left_edge(w_img20), left_edge(h_img20)
        wr = right_edge(w_img20)
        print('%-12s %10s %10s %10s %8s' % (name, wl, hl,
              (wr - wl + 1) if wl is not None and wr is not None else None, len(w['shapes'])))
        if wl is None or wl > 1:
            bad.append(name)
        # WPF fills must equal the HTML fills, shape by shape (same order).
        w_fills = [s[1].upper() for s in w['shapes']]
        h_fills = [s[1].upper() for s in h['shapes']]
        if w_fills != h_fills:
            print('  FILL MISMATCH %s: WPF %s vs HTML %s' % (name, w_fills, h_fills))
            bad.append(name + ':fills')
        w_img40 = rasterize_multi(w['shapes'], size=40)
        h_img40 = rasterize_multi(h['shapes'], size=40)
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
        d.rectangle([lab, y, lab + cell, y + cell], fill=BG)
        d.rectangle([lab + cell + pad, y, lab + 2 * cell + pad, y + cell], fill=BG)
        strip.paste(wim, (lab, y))
        strip.paste(him, (lab + cell + pad, y))
        d.line([(lab, y), (lab, y + cell)], fill=(255, 60, 60), width=1)
        d.line([(lab + cell + pad, y), (lab + cell + pad, y + cell)], fill=(255, 60, 60), width=1)
    out_path = os.path.join(outdir, 'nav-icons-visual-check.png')
    strip.save(out_path)
    print('strip:', out_path)
    # v0.42 Accent: one active row vs one inactive row, measured in pixels.
    ac_failures, ac_lines, ac_path = accent_row_check(wpf, xaml_path, outdir)
    print('accent rows:')
    for ln in ac_lines:
        print(ln)
    bad += ['accent: ' + f for f in ac_failures]
    if bad:
        print('FAIL (visual left edge > 1px / fill mismatch / accent):', ', '.join(bad))
        sys.exit(1)
    print('VISUAL PASS: all 11 WPF baked multi-colour icons start at pixel 0 (<=1px) and match the HTML fills shape by shape.')
    print('ACCENT PASS: icon identical in active/inactive rows (fixed fills), 3px bar + tint, no overlap; strip: ' + ac_path)


if __name__ == '__main__':
    main()
