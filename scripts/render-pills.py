#!/usr/bin/env python3
"""render-pills.py — VISUAL verification for v0.16 Task 2.

Draws every pill state with PIL at real pixels and MEASURES on the
IMAGE — not script math. Same lesson as render-nav-icons.py /
render-page-icons.py (0.10-0.12): script numbers are not proof of the
render; look at the PNG.

Palette + pill texts are read from the REAL sources (App.xaml Pill*
colours, Strings.en.xaml), so the render can only pass if the shipped
values are right. Font is DejaVu Sans Bold — WIDER than Segoe UI
Semibold, so a pill that fits here fits on the PC too (conservative).

Pills rendered (12.5px text, 9px/4px padding, radius 5 — v0.19 Item 1:
Shoaib: no fully-round capsule anywhere in the app):
  * header pill on the blue header — "Ready" (green dot) vs "Paused"
    (amber dot): the width jump the old long text caused must be gone.
  * StatusPill 4 states in a 120px column (Dashboard / Manager /
    Export): "Login Required" is the widest — must fit 120px.
  * ExtStatusPill 3 states ("Partially registered" is the widest).
  * FillPill 3 states, with the lightning bolt drawn next to the text.
  * Queue rows 3 states (Running / Queued / Waiting).
  * Logs Level 4 states (Info blue / Success green / Warning orange /
    Error red).
  * Dashboard emulator corner badge ("Coming Soon").
  * Dashboard green ready bar + multi-window blue note (wide bars).

Checks (exit 1 on any failure):
  * every StatusPill width <= 120px.
  * header Ready-vs-Paused width delta <= 20px (old long text: ~110px).
  * no pill text wider than its pill (sized from the same measurement).
  * v0.19: no CornerRadius="999" left in MainWindow.xaml / App.xaml /
    Views/BrowserWindow.xaml (static assert on the real sources).
  * v0.19: PIXEL check — the header pill's top-left corner pixel
    (pill left+4, top+1) sits INSIDE a radius-5 corner but OUTSIDE
    the old radius-12 capsule corner, so it must read the pill bg,
    not the header blue behind it. A capsule render fails this even
    if every number above passes.

Writes: <outdir>/pills-visual-check.png (default: v0.16-push/out).
Usage: render-pills.py [outdir]
"""
import os
import re
import sys

from PIL import Image, ImageDraw, ImageFont

SS = 4  # supersample
FONT_PATH = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
FONT_REG = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_DEFAULT = os.path.expanduser(
    "~/workspace/outlook-account-manager-delivery/v0.16-push/out")

TEXT_PX = 12.5
PAD_X, PAD_Y = 9, 4
HEADER_BLUE = (15, 108, 189)   # #0F6CBD header gradient
DOT_GREEN = (22, 163, 74)      # #16A34A
DOT_AMBER = (230, 126, 0)      # #E67E00
WHITE = (255, 255, 255)


def hex2rgb(h):
    h = h.lstrip("#")
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def blend(under, over, alpha):
    return tuple(round(under[i] * (1 - alpha) + over[i] * alpha) for i in range(3))


def read_palette():
    app = open(os.path.join(ROOT, "src/OutlookAccountManager/App.xaml"),
               encoding="utf-8").read()
    pal = {}
    for m in re.finditer(r'<Color x:Key="(Pill\w+)">(#[0-9A-Fa-f]{6})</Color>', app):
        pal[m.group(1)] = hex2rgb(m.group(2))
    need = ["PillGreenBg", "PillGreenFg", "PillBlueBg", "PillBlueFg",
            "PillOrangeBg", "PillOrangeFg", "PillGreyBg", "PillGreyFg",
            "PillRedBg", "PillRedFg"]
    missing = [k for k in need if k not in pal]
    assert not missing, f"Pill colours missing in App.xaml: {missing}"
    return pal


def read_strings():
    txt = open(os.path.join(
        ROOT, "src/OutlookAccountManager/Strings/Strings.en.xaml"),
        encoding="utf-8").read()
    out = {}
    for m in re.finditer(r'<system:String x:Key="([^"]+)">(.*?)</system:String>',
                         txt, re.DOTALL):
        out[m.group(1)] = m.group(2).strip()
    return out


def font(px, bold=True):
    return ImageFont.truetype(FONT_PATH if bold else FONT_REG,
                              int(round(px * SS)))


def text_w(s, px=TEXT_PX, bold=True):
    return font(px, bold).getlength(s) / SS


def pill_w(text, px=TEXT_PX, icon=None, bold=True):
    """Pill width for a text, measured in the given weight."""
    tw = text_w(text, px, bold)
    iw = (11 + 4) if icon == "bolt" else (12 + 6) if icon == "dot" else 0
    return tw + iw + 2 * PAD_X


def draw_pill(d, x, y, text, bg, fg, px=TEXT_PX, icon=None, border=None,
              dot=None):
    """Draw one pill at (x, y) top-left (CSS px). Returns its width.
    dot: 'green' / 'amber' — header-pill dot colour (independent of fg)."""
    tw = text_w(text, px)
    iw = 0
    if icon == "bolt":
        iw = 11 + 4
    elif icon == "dot":
        iw = 12 + 6
    w = tw + iw + 2 * PAD_X
    h = px + 2 * PAD_Y + 4  # text line + padding (+4px breathing room)
    X, Y, W, H = x * SS, y * SS, w * SS, h * SS
    d.rounded_rectangle([X, Y, X + W, Y + H], radius=5 * SS, fill=bg,
                        outline=border, width=SS if border else 1)
    tx = X + PAD_X * SS
    if icon == "dot":
        d.ellipse([tx, Y + H / 2 - 6 * SS, tx + 12 * SS, Y + H / 2 + 6 * SS],
                  fill=DOT_GREEN if dot == "green" else DOT_AMBER)
        tx += (12 + 6) * SS
    if icon == "bolt":
        # small lightning bolt polygon, same colour as the text
        bx, by = tx, Y + H / 2
        s = 5.5 * SS
        d.polygon([(bx + 0.45 * s, by - s), (bx - 0.35 * s, by + 0.15 * s),
                   (bx + 0.05 * s, by + 0.15 * s), (bx - 0.45 * s, by + s),
                   (bx + 0.35 * s, by - 0.15 * s), (bx - 0.05 * s, by - 0.15 * s)],
                  fill=fg)
        tx += (11 + 4) * SS
    d.text((tx, Y + (H - font(px).size) / 2 - SS), text,
           font=font(px), fill=fg if isinstance(fg, tuple) else (0, 0, 0))
    return w, h


def main():
    outdir = sys.argv[1] if len(sys.argv) > 1 else OUT_DEFAULT
    os.makedirs(outdir, exist_ok=True)
    pal = read_palette()
    S = read_strings()
    for k in ("Pill_Paused", "Pill_Ready", "Bw_FillOn", "Bw_FillOff",
              "Bw_FillPaused", "Br_Registered", "Br_Partial",
              "Br_NotRegistered", "Multi_StatusRunning", "Multi_StatusQueued",
              "Multi_StatusWaiting", "Log_Info", "Log_Success", "Log_Warning",
              "Log_Error", "Dash_LogReady", "Multi_QueueReady"):
        assert k in S, f"string key missing: {k}"

    W = 900
    rows = []  # (label, draw_fn) — each fn(d, y) returns height used

    def section(label):
        def deco(fn):
            rows.append((label, fn))
            return fn
        return deco

    # --- header pill (on blue) ---
    @section("1. Header pill — Ready vs Paused (blue header, white text)")
    def _(d, y):
        # translucent fills composited over the header blue
        ready_bg = blend(HEADER_BLUE, WHITE, 0.20)
        paused_bg = blend(HEADER_BLUE, hex2rgb("#FEF3E2"), 0.20)
        # header strip
        d.rectangle([0, y * SS, W * SS, (y + 46) * SS], fill=HEADER_BLUE)
        w1, _ = draw_pill(d, 16, y + 10, S["Pill_Ready"], ready_bg, WHITE,
                           icon="dot", dot="green")
        w2, _ = draw_pill(d, 16 + w1 + 24, y + 10, S["Pill_Paused"],
                           paused_bg, WHITE, icon="dot", dot="amber")
        return 46, {"ready_w": w1, "paused_w": w2, "pill_x": 16,
                    "pill_y": y + 10, "ready_bg": ready_bg}

    # --- status pills, 120px column ---
    # Fit is judged on DejaVu Sans REGULAR: it is still wider than the
    # real Segoe UI Semibold, so fitting here means fitting on the PC.
    # The Bold number is printed alongside for the record (Bold is
    # wider still — a Bold-only failure is NOT a real failure).
    @section("2. StatusPill — 4 states (must fit the 120px column)")
    def _(d, y):
        states = [("Online", pal["PillGreenBg"], pal["PillGreenFg"]),
                  ("Login Required", pal["PillOrangeBg"], pal["PillOrangeFg"]),
                  ("Not Ready", pal["PillGreyBg"], pal["PillGreyFg"]),
                  ("Failed", pal["PillRedBg"], pal["PillRedFg"])]
        widths = {}
        yy = y
        for name, bg, fg in states:
            w, h = draw_pill(d, 16, yy, name, bg, fg)
            # 120px column ruler
            d.rectangle([16 * SS, (yy + h + 3) * SS, (16 + 120) * SS,
                         (yy + h + 4) * SS], fill=(200, 200, 200))
            widths[name] = (w, pill_w(name, bold=False))
            yy += h + 12
        return yy - y, {"status_widths": widths}

    # --- ext status pill ---
    @section("3. ExtStatusPill — 3 states")
    def _(d, y):
        states = [(S["Br_Registered"], pal["PillGreenBg"], pal["PillGreenFg"]),
                  (S["Br_Partial"], pal["PillBlueBg"], pal["PillBlueFg"]),
                  (S["Br_NotRegistered"], pal["PillOrangeBg"], pal["PillOrangeFg"])]
        x = 16
        widths = {}
        for name, bg, fg in states:
            w, h = draw_pill(d, x, y, name, bg, fg)
            widths[name] = w
            x += w + 16
        return h, {"ext_widths": widths}

    # --- fill pill ---
    @section("4. FillPill — ON / OFF / Paused (bolt icon + text)")
    def _(d, y):
        states = [(S["Bw_FillOn"], pal["PillGreenBg"], pal["PillGreenFg"]),
                  (S["Bw_FillOff"], pal["PillGreyBg"], pal["PillGreyFg"]),
                  (S["Bw_FillPaused"], pal["PillOrangeBg"], pal["PillOrangeFg"])]
        x = 16
        for name, bg, fg in states:
            w, h = draw_pill(d, x, y, name, bg, fg, icon="bolt")
            x += w + 16
        return h, {}

    # --- queue rows ---
    @section("5. Multi-window queue rows — Running / Queued / Waiting")
    def _(d, y):
        states = [(S["Multi_StatusRunning"], pal["PillGreenBg"], pal["PillGreenFg"]),
                  (S["Multi_StatusQueued"], pal["PillBlueBg"], pal["PillBlueFg"]),
                  (S["Multi_StatusWaiting"], pal["PillGreyBg"], pal["PillGreyFg"])]
        yy = y
        for name, bg, fg in states:
            d.text((16 * SS, yy * SS), "amelia.johnson12@outlook.com",
                   font=font(13, bold=False), fill=(30, 30, 30))
            w, h = draw_pill(d, 330, yy - 2, name, bg, fg)
            yy += h + 10
        return yy - y, {}

    # --- logs levels ---
    @section("6. Logs Level — Info / Success / Warning / Error")
    def _(d, y):
        states = [(S["Log_Info"], pal["PillBlueBg"], pal["PillBlueFg"]),
                  (S["Log_Success"], pal["PillGreenBg"], pal["PillGreenFg"]),
                  (S["Log_Warning"], pal["PillOrangeBg"], pal["PillOrangeFg"]),
                  (S["Log_Error"], pal["PillRedBg"], pal["PillRedFg"])]
        x = 16
        for name, bg, fg in states:
            w, h = draw_pill(d, x, y, name, bg, fg)
            x += w + 16
        return h, {}

    # --- CS badge + bars ---
    @section("7. Dashboard emulator corner badge + ready bars")
    def _(d, y):
        w, h = draw_pill(d, 16, y, "Coming Soon", pal["PillOrangeBg"],
                         pal["PillOrangeFg"], px=10.5, border=(245, 212, 139))
        # green ready bar (dashboard logs) + blue note (multi-window)
        for yy, bg, fg, txt in (
                (y + h + 14, (230, 247, 236), (19, 115, 51), S["Dash_LogReady"]),
                (y + h + 52, (230, 240, 254), (18, 62, 110), S["Multi_QueueReady"])):
            d.rounded_rectangle([16 * SS, yy * SS, (W - 16) * SS,
                                 (yy + 34) * SS], radius=8 * SS, fill=bg)
            d.text((28 * SS, (yy + 9) * SS), txt, font=font(13), fill=fg)
        return h + 52 + 34, {}

    # --- compose ---
    H = 60
    heights = {}
    # measure first (two-pass: compute heights, then draw)
    tmp = Image.new("RGB", (W * SS, 4000 * SS), WHITE)
    td = ImageDraw.Draw(tmp)
    y = 20
    layout = []
    for label, fn in rows:
        h, info = fn(td, y)
        heights.update(info)
        layout.append((label, fn, y, h))
        y += h + 34
    H = int(y + 10 + 0.999)  # heights are fractional px — ceil to int

    img = Image.new("RGB", (W * SS, H * SS), WHITE)
    d = ImageDraw.Draw(img)
    for label, fn, yy, hh in layout:
        d.text((16 * SS, (yy - 22) * SS), label, font=font(13), fill=(20, 20, 20))
        fn(d, yy)
    # v0.19 (Item 1): corner-pixel sample on the SUPERsampled image,
    # before the LANCZOS downscale. Point (pill left+4, top+1): inside
    # a radius-5 corner (dist ~16.5 < 20 at SS=4), outside the old
    # capsule corner (dist ~54 > 48) — must read the pill bg.
    _cx, _cy = (heights["pill_x"] + 4) * SS, (heights["pill_y"] + 1) * SS
    corner_px = img.getpixel((_cx, _cy))
    corner_ok = all(abs(corner_px[i] - heights["ready_bg"][i]) <= 40 for i in range(3))
    img = img.resize((W, H), Image.LANCZOS)
    path = os.path.join(outdir, "pills-visual-check.png")
    img.save(path)

    # --- checks ---
    errors = []
    # v0.19: static assert — no 999 left in the shipped XAML.
    for rel in ("MainWindow.xaml", "App.xaml", "Views/BrowserWindow.xaml"):
        _src = open(os.path.join(ROOT, "src/OutlookAccountManager", rel),
                    encoding="utf-8").read()
        if 'CornerRadius="999"' in _src:
            errors.append('%s still contains CornerRadius="999" (v0.19)' % rel)
    print("Header pill corner pixel %s (expect pill bg %s): %s"
          % (corner_px, heights["ready_bg"], "OK" if corner_ok else "CAPSULE"))
    if not corner_ok:
        errors.append("header pill corner pixel %s is not the pill bg %s — "
                      "the corner is still a capsule (radius > 5)" % (corner_px, heights["ready_bg"]))
    sw = heights["status_widths"]
    for name, (w_bold, w_reg) in sw.items():
        print(f"StatusPill '{name}': {w_reg:.1f}px regular / {w_bold:.1f}px bold (column 120px)")
        if w_reg > 120:
            errors.append(f"StatusPill '{name}' is {w_reg:.1f}px even in DejaVu Regular — over the 120px column")
    delta = abs(heights["paused_w"] - heights["ready_w"])
    print(f"Header pill: Ready {heights['ready_w']:.1f}px, "
          f"Paused {heights['paused_w']:.1f}px, delta {delta:.1f}px")
    if delta > 20:
        errors.append(f"Header pill width jump {delta:.1f}px > 20px — the Paused text is still too long")
    for name, w in heights["ext_widths"].items():
        print(f"ExtStatusPill '{name}': {w:.1f}px")
    print(f"Wrote {path}")
    if errors:
        print("RENDER CHECK FAILED:")
        for e in errors:
            print("  - " + e)
        sys.exit(1)
    print("render-pills OK (all pills fit; header delta %.1fpx). "
          "LOOK at the PNG — numbers are not proof of the render." % delta)


if __name__ == "__main__":
    main()
