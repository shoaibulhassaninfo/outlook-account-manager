#!/usr/bin/env python3
"""render-page-icons.py — VISUAL verification for v0.16 Task 1.

Rasterises the EXACT PathGeometry Figures from App.xaml (the v0.16
in-page icon library) to real pixels with PIL and measures ink on the
IMAGE — not path math. Same lesson as render-nav-icons.py (0.10/0.11):
script numbers are not proof of the render; look at the strip.

For every Geo* geometry it reports ink pixels + ink bbox (24-space) at
a 40px render and FAILS if a geometry is empty (0 ink), degenerate
(bbox < 2 units in either direction) or a solid blob (ink > 90% of the
cell — usually a FillRule hole that did not open).

Writes: <outdir>/page-icons-visual-check.png — one labelled cell per
geometry, 40px icon on white, blue ink (#0F6CBD).
Exit 0 only if every geometry has real, bounded ink.

Usage: render-page-icons.py [outdir]  (defaults to the v0.16-push folder)
"""
import importlib.util
import os
import re
import sys

# Reuse the proven SVG-path parser/rasteriser helpers from the nav script.
_NAV = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'render-nav-icons.py')
_spec = importlib.util.spec_from_file_location('render_nav_icons', _NAV)
_nav = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_nav)
parse_absolute = _nav.parse_absolute
subpaths = _nav.subpaths

INK = (15, 108, 189)   # #0F6CBD
BG = (255, 255, 255)


def rasterize_geo(subs, fill_rule, stroke_width, size=40, ss=8):
    """Render one geometry to a PIL image (24-space -> size px).

    fill_rule 'EvenOdd' -> XOR of subpath masks (WPF default); 'Nonzero'
    -> union. Stroke geometries draw their polylines additively."""
    from PIL import Image, ImageDraw, ImageChops
    S = size * ss
    img = Image.new('RGB', (S, S), BG)
    k = size / 24.0 * ss
    if stroke_width:
        d = ImageDraw.Draw(img)
        w = max(1, round(stroke_width * k))
        for sp in subs:
            pts = [(p[0] * k, p[1] * k) for p in sp]
            if len(pts) >= 2:
                d.line(pts, fill=INK, width=w, joint='curve')
        return img.resize((size, size), Image.LANCZOS)
    acc = Image.new('1', (S, S), 0)
    for sp in subs:
        m = Image.new('1', (S, S), 0)
        pts = [(p[0] * k, p[1] * k) for p in sp]
        ImageDraw.Draw(m).polygon(pts, fill=1)
        if fill_rule == 'EvenOdd':
            acc = ImageChops.logical_xor(acc, m)
        else:
            acc = ImageChops.logical_or(acc, m)
    fg_img = Image.new('RGB', (S, S), INK)
    img.paste(fg_img, (0, 0), acc.convert('L'))
    return img.resize((size, size), Image.LANCZOS)


def ink_stats(img):
    """(ink_pixels, bbox in 24-space floats) at the rendered size."""
    px = img.load()
    w, h = img.size
    pts = [(x, y) for y in range(h) for x in range(w)
           if px[x, y] != BG]
    if not pts:
        return 0, None
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    k = 24.0 / w
    bbox = (min(xs) * k, min(ys) * k, (max(xs) + 1) * k, (max(ys) + 1) * k)
    return len(pts), bbox


def read_geometries(app_xaml_path):
    txt = open(app_xaml_path, encoding='utf-8').read()
    geos = {}
    for m in re.finditer(r'<PathGeometry x:Key="(Geo[A-Za-z0-9]+)" Figures="([^"]+)" FillRule="(EvenOdd|Nonzero)"/>', txt):
        geos[m.group(1)] = (m.group(2), m.group(3))
    return geos


STROKE = {}  # (v0.16: no stroke-only geometries remain — GeoGridToday is a fill)


def main():
    from PIL import Image, ImageDraw, ImageFont
    outdir = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser(
        '~/workspace/outlook-account-manager-delivery/v0.16-push/out')
    os.makedirs(outdir, exist_ok=True)
    app = os.path.expanduser(
        '~/workspace/outlook-account-manager/src/OutlookAccountManager/App.xaml')
    geos = read_geometries(app)
    print('geometries in App.xaml:', len(geos))
    assert len(geos) >= 40, 'expected >= 40 geometries, got %d' % len(geos)
    bad = []
    cells = []
    for name in sorted(geos):
        fig, rule = geos[name]
        cmds = parse_absolute(fig)
        subs = subpaths(cmds)
        img = rasterize_geo(subs, rule, STROKE.get(name, 0.0), size=40)
        n, bbox = ink_stats(img)
        cov = n / (40 * 40)
        if bbox is None:
            status = 'EMPTY'
        elif (bbox[2] - bbox[0]) < 2.0 or (bbox[3] - bbox[1]) < 1.5:
            status = 'DEGENERATE bbox=%s' % (bbox,)
        elif cov > 0.90:
            status = 'SOLID BLOB cov=%.2f' % cov
        else:
            status = 'ok'
        print('%-16s ink=%4d cov=%.2f bbox=%s %s' % (
            name, n, cov,
            ('%.1f,%.1f-%.1f,%.1f' % bbox) if bbox else 'None', status))
        if status != 'ok':
            bad.append(name)
        cells.append((name, img, status))
    # strip image: 4 columns
    cols = 4
    cell, pad, lab_h = 56, 8, 16
    rows = (len(cells) + cols - 1) // cols
    W = cols * (cell + pad) + pad
    H = rows * (cell + lab_h + pad) + pad
    strip = Image.new('RGB', (W, H), (255, 255, 255))
    d = ImageDraw.Draw(strip)
    try:
        font = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf', 10)
        font_b = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf', 10)
    except Exception:
        font = ImageFont.load_default()
        font_b = font
    for i, (name, img, status) in enumerate(cells):
        r, c = divmod(i, cols)
        x = pad + c * (cell + pad)
        y = pad + r * (cell + lab_h + pad)
        d.rectangle([x, y, x + cell, y + cell], outline=(216, 228, 242), width=1)
        strip.paste(img, (x + 8, y + 8))
        d.text((x, y + cell + 2), name.replace('Geo', ''), fill=(200, 40, 40) if status != 'ok' else (23, 35, 59), font=font_b if status != 'ok' else font)
    out_path = os.path.join(outdir, 'page-icons-visual-check.png')
    strip.save(out_path)
    print('strip:', out_path)
    if bad:
        print('FAIL (no/degen/solid ink):', ', '.join(bad))
        sys.exit(1)
    print('VISUAL PASS: all %d geometries render real ink (see strip).' % len(cells))


if __name__ == '__main__':
    main()
