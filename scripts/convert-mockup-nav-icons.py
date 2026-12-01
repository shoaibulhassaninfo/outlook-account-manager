#!/usr/bin/env python3
"""v0.42 — convert the approved clean-design mockup's sidebar icons into
the live tool's WPF nav icons.

The mockup (dashboard-clean-redesign.html) draws each nav icon as several
coloured SVG shapes (rect / circle / path); the live tool renders each
shape as a <Path> with a FIXED hex Fill (multi-colour, NOT bound to the
button Foreground — the icons stay colourful in every state and every
Appearance theme, exactly as the mockup shows).

Rules kept from the v0.12 nav saga (script numbers are not proof of the
render — but the geometry rule still holds, and render-nav-icons.py is
the visual proof):
  * every shape becomes Path Data (rect/circle -> arcs), so the existing
    measure/render/bake tooling keeps working on Data="..." only;
  * the UNION ink of each icon is baked so x_min = 0.00 and y centre =
    12.00 in 24-space (bake-nav-ink.py's bake/emit do the translation);
  * NO RenderTransform anywhere in the nav; Viewbox stays
    HorizontalAlignment="Left".

Usage: python3 scripts/convert-mockup-nav-icons.py
  Reads the mockup + src/OutlookAccountManager/MainWindow.xaml, rewrites
  ONLY the <Canvas> contents of the 11 Nav buttons (backup to /tmp),
  prints the baked bounds table, exits 1 unless every icon measures
  x_min 0.00 and y centre 12.00.
"""
import importlib.util
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOCKUP = os.path.expanduser(
    "~/workspace/your_files/dashboard-clean-redesign/dashboard-clean-redesign.html")
XAML = os.path.join(ROOT, "src", "OutlookAccountManager", "MainWindow.xaml")
SCRIPTS = os.path.join(ROOT, "scripts")


def load_mod(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


MEASURE = load_mod("measure_nav_ink", os.path.join(SCRIPTS, "measure-nav-ink.py"))
BAKE = load_mod("bake_nav_ink", os.path.join(SCRIPTS, "bake-nav-ink.py"))

PAGE2NAV = {"dashboard": "NavDashboard", "accounts": "NavAccounts",
            "add": "NavAdd", "create": "NavCreate", "multi": "NavMulti",
            "browsers": "NavBrowser", "builtin": "NavBuiltin",
            "mobile": "NavMobileTab", "export": "NavExport",
            "logs": "NavLogs", "settings": "NavSettings"}


def norm_hex(h):
    h = h.strip().lstrip("#")
    if len(h) == 3:
        h = "".join(c * 2 for c in h)
    return "#" + h.upper()


def attrs(tag):
    return dict(re.findall(r'([\w-]+)="([^"]*)"', tag))


def rect_data(a):
    x, y = float(a["x"]), float(a["y"])
    w, h = float(a["width"]), float(a["height"])
    rx = float(a.get("rx", "0") or 0)
    if rx <= 0:
        return "M%s %sH%sV%sH%sZ" % (BAKE.fmt(x), BAKE.fmt(y), BAKE.fmt(x + w),
                                     BAKE.fmt(y + h), BAKE.fmt(x))
    r = min(rx, w / 2, h / 2)
    return ("M%s %sH%sA%s %s 0 0 1 %s %sV%sA%s %s 0 0 1 %s %sH%sA%s %s 0 0 1 %s %sV%sA%s %s 0 0 1 %s %sZ"
            % (BAKE.fmt(x + r), BAKE.fmt(y), BAKE.fmt(x + w - r),
               BAKE.fmt(r), BAKE.fmt(r), BAKE.fmt(x + w), BAKE.fmt(y + r),
               BAKE.fmt(y + h - r), BAKE.fmt(r), BAKE.fmt(r), BAKE.fmt(x + w - r), BAKE.fmt(y + h),
               BAKE.fmt(x + r), BAKE.fmt(r), BAKE.fmt(r), BAKE.fmt(x), BAKE.fmt(y + h - r),
               BAKE.fmt(y + r), BAKE.fmt(r), BAKE.fmt(r), BAKE.fmt(x + r), BAKE.fmt(y)))


def ellipse_data(a):
    cx, cy = float(a["cx"]), float(a["cy"])
    rx = float(a.get("rx", a.get("r", "0")))
    ry = float(a.get("ry", a.get("r", "0")))
    return ("M%s %sA%s %s 0 1 0 %s %sA%s %s 0 1 0 %s %sZ"
            % (BAKE.fmt(cx - rx), BAKE.fmt(cy), BAKE.fmt(rx), BAKE.fmt(ry),
               BAKE.fmt(cx + rx), BAKE.fmt(cy), BAKE.fmt(rx), BAKE.fmt(ry),
               BAKE.fmt(cx - rx), BAKE.fmt(cy)))


def parse_mockup_nav(html):
    icons = {}
    for m in re.finditer(r'<button[^>]*data-page="(\w+)"[^>]*>\s*'
                         r'<span class="nav-ic"><svg[^>]*>(.*?)</svg></span>',
                         html, re.S):
        page, inner = m.group(1), m.group(2)
        shapes = []
        for sm in re.finditer(r'<(rect|circle|ellipse|path)\b([^>]*?)/?>', inner):
            kind, atxt = sm.group(1), sm.group(2)
            a = attrs(atxt)
            if kind == "rect":
                d = rect_data(a)
            elif kind in ("circle", "ellipse"):
                d = ellipse_data(a)
            else:
                d = a["d"]
            shapes.append({"data": d, "fill": norm_hex(a.get("fill", "#000000")),
                           "evenodd": a.get("fill-rule") == "evenodd",
                           "opacity": a.get("opacity")})
        icons[PAGE2NAV[page]] = shapes
    assert len(icons) == 11, "expected 11 mockup nav icons, got %d" % len(icons)
    return icons


def main():
    html = open(MOCKUP, encoding="utf-8").read()
    icons = parse_mockup_nav(html)
    xaml = open(XAML, encoding="utf-8").read()
    open("/tmp/MainWindow.xaml.v041.bak", "w", encoding="utf-8").write(xaml)
    print("%-12s %6s %6s %6s %6s" % ("icon", "x_min", "x_max", "y_min", "y_max"))
    bad = []
    for name, shapes in icons.items():
        # Union ink bounds, then bake so x_min=0.00, y centre=12.00.
        x0 = y0 = 1e9
        x1 = y1 = -1e9
        for s in shapes:
            bx0, bx1, by0, by1 = MEASURE.bounds(MEASURE.parse_absolute(s["data"]))
            x0, x1, y0, y1 = min(x0, bx0), max(x1, bx1), min(y0, by0), max(y1, by1)
        dx, dy = -x0, 12.0 - (y0 + y1) / 2
        paths = []
        for s in shapes:
            baked = BAKE.bake(MEASURE.parse_absolute(s["data"]), dx, dy)
            data = BAKE.emit(baked)
            if s["evenodd"]:
                # FillRule is a GEOMETRY property, not a Path property:
                # <Path FillRule="EvenOdd"> does not compile (MC3072).
                # EvenOdd shapes go in a nested PathGeometry instead.
                el = '<Path Fill="%s"><Path.Data><PathGeometry FillRule="EvenOdd" Figures="%s"/></Path.Data></Path>' % (s["fill"], data)
                if s["opacity"]:
                    # Opacity lives on the outer Path for evenodd shapes.
                    el = el.replace('<Path Fill=', '<Path Opacity="%s" Fill=' % s["opacity"], 1)
            else:
                el = '<Path Data="%s" Fill="%s"' % (data, s["fill"])
                if s["opacity"]:
                    el += ' Opacity="%s"' % s["opacity"]
                el += "/>"
            paths.append(el)
        # Verify the baked union.
        vx0 = vy0 = 1e9
        vx1 = vy1 = -1e9
        for s in shapes:
            baked = BAKE.bake(MEASURE.parse_absolute(s["data"]), dx, dy)
            bx0, bx1, by0, by1 = MEASURE.bounds(baked)
            vx0, vx1, vy0, vy1 = min(vx0, bx0), max(vx1, bx1), min(vy0, by0), max(vy1, by1)
        print("%-12s %6.2f %6.2f %6.2f %6.2f   (dx %+.2f, dy %+.2f, %d shapes)"
              % (name, vx0, vx1, vy0, vy1, dx, dy, len(shapes)))
        if abs(vx0) > 0.05 or abs((vy0 + vy1) / 2 - 12) > 0.05:
            bad.append(name)
        # Splice into the nav button's Canvas (first Canvas in the button).
        m = re.search(r'x:Name="' + name + r'"', xaml)
        assert m, name
        end = xaml.find("</Button>", m.start())
        seg = xaml[m.start():end]
        cm = re.search(r'(<Canvas Width="24" Height="24">)(.*?)(</Canvas>)', seg, re.S)
        assert cm, name + " canvas"
        new_seg = seg[:cm.start()] + cm.group(1) + "".join(paths) + cm.group(3) + seg[cm.end():]
        assert "RenderTransform" not in new_seg, name
        xaml = xaml[:m.start()] + new_seg + xaml[end:]
    if bad:
        print("FAIL (bounds):", ", ".join(bad))
        sys.exit(1)
    open(XAML, "w", encoding="utf-8").write(xaml)
    print("CONVERT OK: 11 multi-colour nav icons baked (x_min 0.00, y centre 12.00); backup /tmp/MainWindow.xaml.v041.bak")


if __name__ == "__main__":
    main()
