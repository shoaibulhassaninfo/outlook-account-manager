#!/usr/bin/env python3
"""render-tiles.py — VISUAL + measurement verification for v0.18 Item 3
(Quick Access tiles).

Shoaib's 0.17 screenshot (Screenshot_2026-11-29_002521.png) showed:
  * subtitle clipped at the right edge ("(Chrome / Edge / Firefo...")
  * "Coming Soon" badge overlapping the phone icon
  * tiles looking top-heavy / sunk (content taller than the 112px tile
    once titles wrapped to 2 lines in ur/es/bn)
Fix: tiles 112 -> 148 tall, icons 30 -> 28, subtitles wrap, badge
in-flow below the subtitle, icons colourful (globe #0F6CBD,
desktop #16A34A, phone #E67E00, window #7C3AED).

This script measures the REAL i18n strings (all 4 languages, read
from Strings.*.xaml) against the REAL tile width (right column is a
fixed 340px in MainWindow.xaml, card padding 16, tile gap 5 ->
tile 148px, content 128px), at real pixels with PIL — same lesson
as render-nav-icons.py / render-tab-polish.py: script numbers are
not proof of the render; look at the PNG.

Fonts: DejaVu Sans Bold for titles (WIDER than Segoe UI SemiBold,
so a string that fits here fits on the PC too, conservative).
Bengali strings are measured with Noto Sans Bengali.

Checks (exit 1 on any FAIL):
  1. Every title/subtitle wraps to lines that fit the 128px content
     width, and the total content height (icon + gaps + wrapped lines
     + badge on the Emulator tile) fits the tile's content height
     (Height - vertical padding) in EVERY language.
  2. The badge is in-flow (no negative-margin overlay, no Grid
     overlay) so it cannot overlap the icon in any language.
  3. Icon fills are the four HTML palette colours, not one blue.
  4. Content is vertically centred: top band == bottom band
     (by construction the StackPanel is VerticalAlignment=Center;
     the script checks the computed slack is >= 0 and the tile is
     not more than ~30px emptier than the content).

Writes: <outdir>/tiles-visual-check.png — the 4 tiles drawn at 2x
for English and for the worst language (Urdu: 3-line title),
before-fix state (112px, clipped subtitle, overlaid badge) on the
left, fixed state on the right. Red = overflow, green = fits.
Usage: render-tiles.py [outdir]  (defaults to v0.18-push/out)
"""
import html as htmlmod
import os
import re
import sys

from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "src", "OutlookAccountManager")
OUT_DEFAULT = os.path.expanduser(
    "~/workspace/outlook-account-manager-delivery/v0.18-push/out")

DEJAVU = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
DEJAVU_B = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
NOTO_BN = "/usr/share/fonts/truetype/noto/NotoSansBengali-Regular.ttf"
NOTO_BN_B = "/usr/share/fonts/truetype/noto/NotoSansBengali-Bold.ttf"

LANGS = ["en", "ur", "bn", "es"]
TILES = [
    ("Installed", "Dash_QAInstalled", "Dash_QAInstalledSub", "GeoGlobe", "#0F6CBD", None),
    ("Builtin", "Dash_QABuiltin", "Dash_QABuiltinSub", "GeoDesktop", "#16A34A", None),
    ("Emulator", "Dash_QAEmulator", "Dash_QAEmulatorSub", "GeoPhone", "#E67E00", "Dash_QAEmulatorBadge"),
    ("Background", "Dash_QABackground", "Dash_QABackgroundSub", "GeoMinWindow", "#7C3AED", None),
]

_failures = []
_warnings = []


def check(name, ok, detail, warn_only=False):
    mark = "PASS" if ok else ("WARN" if warn_only else "FAIL")
    print(f"[{mark}] {name}: {detail}")
    if not ok and not warn_only:
        _failures.append(name)
    if not ok and warn_only:
        _warnings.append(name)


def has_bengali(s):
    return any("\u0980" <= c <= "\u09ff" for c in s)


_fonts = {}


def font_for(s, px, bold):
    key = (has_bengali(s), px, bold)
    if key not in _fonts:
        path = (NOTO_BN_B if bold else NOTO_BN) if has_bengali(s) else \
            (DEJAVU_B if bold else DEJAVU)
        _fonts[key] = ImageFont.truetype(path, px)
    return _fonts[key]


def text_w(s, px, bold=False):
    return font_for(s, px, bold).getlength(s)


def wrap_lines(s, px, bold, avail):
    """Greedy word wrap; returns the list of lines."""
    words = s.split(" ")
    lines = []
    cur = ""
    for wd in words:
        t = (cur + " " + wd).strip()
        if text_w(t, px, bold) <= avail or not cur:
            cur = t
        else:
            lines.append(cur)
            cur = wd
    if cur:
        lines.append(cur)
    return lines


def load_strings():
    out = {}
    for lang in LANGS:
        path = os.path.join(SRC, "Strings", f"Strings.{lang}.xaml")
        txt = open(path, encoding="utf-8").read()
        d = {}
        for m in re.finditer(r'x:Key="([A-Za-z0-9_]+)">([^<]*)<', txt):
            d[m.group(1)] = htmlmod.unescape(m.group(2))
        out[lang] = d
    return out


def read_xaml(rel):
    with open(os.path.join(SRC, rel), encoding="utf-8") as f:
        return f.read()


def main():
    outdir = sys.argv[1] if len(sys.argv) > 1 else OUT_DEFAULT
    os.makedirs(outdir, exist_ok=True)
    strings = load_strings()
    mw = read_xaml("MainWindow.xaml")
    app = read_xaml("App.xaml")

    # ---- tile geometry from the XAML -------------------------------
    m = re.search(r'<ColumnDefinition Width="(\d+)"', mw[mw.find("Accounts table + Quick Access"):])
    col_w = int(m.group(1)) if m else 340
    card_pad = int(re.search(
        r'<Style x:Key="CardBorderStyle".*?Padding" Value="(\d+)"',
        app, re.S).group(1))
    tile_h_m = re.findall(r'Style="\{StaticResource TileButton\}" Height="(\d+)"', mw)
    tile_h = int(tile_h_m[0]) if tile_h_m else 0
    check("tiles uniform height", len(set(tile_h_m)) == 1 and tile_h > 0,
          f"heights={tile_h_m}")
    qa_start = mw.find("UniformGrid Columns=\"2\"")
    qa_grid = mw[qa_start:mw.find("</UniformGrid>", qa_start)]
    icon_m = re.findall(
        r'Data="\{StaticResource (Geo\w+)\}" Fill="(#[0-9A-Fa-f]{6})" Width="(\d+)" Height="(\d+)"',
        qa_grid)
    tile_w = (col_w - 7 - 2 * card_pad - 5) // 2
    content_w = tile_w - 20  # TileButton Padding 10 left+right
    tile_pad_v = 24          # TileButton Padding 10,12 -> 12 top+bottom
    content_h = tile_h - tile_pad_v
    print(f"tile: {tile_w}x{tile_h}px, content {content_w}x{content_h}px "
          f"(right column {col_w}, card padding {card_pad})")

    # ---- check 3: icon fills ---------------------------------------
    want_fill = {t[3]: t[4] for t in TILES}
    got_fill = {}
    for geo, fill, w, h in icon_m:
        got_fill[geo] = fill
    for geo, want in want_fill.items():
        check(f"icon {geo} colour", got_fill.get(geo, "").upper() == want.upper(),
              f"Fill={got_fill.get(geo)} want {want}")
    check("icons not all one blue",
          len(set(v.upper() for v in got_fill.values() if v)) >= 3,
          f"fills={sorted(set(got_fill.values()))}")
    icon_px = int(icon_m[0][2]) if icon_m else 0
    check("icon size 28", icon_px == 28, f"icon {icon_px}px")

    # ---- check 2: badge in-flow ------------------------------------
    qa = qa_grid
    check("badge not overlaid (no negative margin)",
          "-8,-6,0" not in qa and 'Margin="0,-' not in qa,
          "no negative-margin badge in the tile grid")
    check("badge in-flow below subtitle",
          bool(re.search(r'Dash_QAEmulatorSub.*?Dash_QAEmulatorBadge', qa, re.S))
          and "HorizontalAlignment=\"Center\"" in qa[qa.find("Dash_QAEmulatorBadge") - 400:],
          "badge Border follows the subtitle inside the same StackPanel")

    # ---- check 1: wrap + vertical fit, every language --------------
    title_px, sub_px = 14, 12  # 13.5 -> 14 conservative, 12
    title_lh, sub_lh = 17.6, 15.6
    worst = {}  # (tile, lang) -> content height
    for name, tk, sk, _geo, _fill, bk in TILES:
        for lang in LANGS:
            title = strings[lang][tk]
            sub = strings[lang][sk]
            t_lines = wrap_lines(title, title_px, True, content_w)
            s_lines = wrap_lines(sub, sub_px, False, content_w)
            h = icon_px + 6 + len(t_lines) * title_lh + len(s_lines) * sub_lh
            if bk:
                badge = strings[lang][bk]
                h += 8 + 18  # badge margin-top + badge height
            worst[(name, lang)] = (h, len(t_lines), len(s_lines))
            check(f"tile {name} [{lang}] fits vertically",
                  h <= content_h,
                  f"content {h:.0f}px <= {content_h}px "
                  f"(title {len(t_lines)} lines, sub {len(s_lines)} lines)")
    # centring slack: the emptiest tile must not look hollow. The
    # limit is 40px: the 148px height is driven by the ur/es 3-line
    # worst case, so a 1-line-title tile (bn Background) legitimately
    # has ~19px even bands top and bottom — even, not sunk.
    for name, _tk, _sk, _g, _f, _b in TILES:
        hs = [worst[(name, l)][0] for l in LANGS]
        slack = content_h - max(hs)
        check(f"tile {name} centring slack",
              0 <= slack <= 40,
              f"worst content {max(hs):.0f}px, slack {slack:.0f}px "
              f"(even bands top/bottom)")

    # ---- draw the visual -------------------------------------------
    scale = 2
    tw, th = tile_w * scale, tile_h * scale
    gap = 10 * scale
    label_h = 26 * scale
    cols = 4  # en, ur, bn, es worst-per-tile rows? draw per language
    langs_draw = ["en", "ur"]
    col_w_px = 2 * tw + gap  # one 2x2 grid column
    img_w = 2 * col_w_px + gap + 20 * scale  # before | after
    section_h = label_h + 2 * (148 * scale + gap) + 10 * scale
    img_h = 2 * section_h + 10 * scale
    img = Image.new("RGB", (img_w, img_h), "#EAF2FB")
    d = ImageDraw.Draw(img)
    f_label = ImageFont.truetype(DEJAVU_B, 12 * scale)
    f_title = ImageFont.truetype(DEJAVU_B, 14 * scale)
    f_sub = ImageFont.truetype(DEJAVU, 12 * scale)
    f_badge = ImageFont.truetype(DEJAVU_B, 11 * scale)

    # Draw each tile fully (before on the left, after on the right)
    # for en and for ur (the worst language).
    def draw_full(x0, y0, lang, before):
        h_here = 112 if before else tile_h
        for i, (name, tk, sk, _geo, fill, bk) in enumerate(TILES):
            tx = x0 + (i % 2) * (tw + gap)
            ty = y0 + (i // 2) * (h_here * scale + gap)
            d.rounded_rectangle([tx, ty, tx + tw, ty + h_here * scale],
                                radius=11 * scale, fill="#FBFDFF",
                                outline="#D9E2EC", width=scale)
            cx = tx + tw // 2
            title = strings[lang][tk]
            sub = strings[lang][sk]
            if before:
                icon = 30
                t_lines = wrap_lines(title, 14, True, content_w)
                s_text = sub  # NoWrap: one clipped line
                total = icon + 8 + len(t_lines) * 17.6 + 15.6
                top = ty + 14 * scale
                d.ellipse([cx - 15 * scale, top, cx + 15 * scale,
                           top + 30 * scale], fill="#0F6CBD")
                yy = top + (30 + 8) * scale
                for ln in t_lines:
                    d.text((cx, yy), ln, font=f_title, fill="#33465E",
                           anchor="ma")
                    yy += int(17.6 * scale)
                # clipped subtitle: draw only what fits, red marker
                sw = text_w(s_text, 12, False)
                d.text((cx, yy), s_text, font=f_sub, fill="#5B6B7F",
                       anchor="ma")
                if sw > content_w:
                    d.rectangle([tx + tw - 8 * scale, yy,
                                 tx + tw, yy + 12 * scale], fill="#DC2626")
                if bk:
                    # overlaid badge, top-right, overlapping the icon
                    bw = int(text_w(strings[lang][bk], 11, True)) + 16 * scale
                    bx0 = tx + tw - 6 * scale - bw
                    by0 = ty + 6 * scale
                    d.rounded_rectangle([bx0, by0, bx0 + bw, by0 + 18 * scale],
                                        radius=9 * scale, fill="#FEF3E2",
                                        outline="#F5D48B", width=scale)
                    d.text(((bx0 + bw // 2), by0 + 9 * scale),
                           strings[lang][bk], font=f_badge,
                           fill="#B45309", anchor="mm")
                continue
            # fixed layout
            t_lines = wrap_lines(title, 14, True, content_w)
            s_lines = wrap_lines(sub, 12, False, content_w)
            total = 28 + 6 + len(t_lines) * 17.6 + len(s_lines) * 15.6
            if bk:
                total += 8 + 18
            top = ty + int((h_here - 24 - total) / 2 + 12) * scale
            d.ellipse([cx - 14 * scale, top, cx + 14 * scale,
                       top + 28 * scale], fill=fill)
            yy = top + (28 + 6) * scale
            for ln in t_lines:
                d.text((cx, yy), ln, font=f_title, fill="#33465E", anchor="ma")
                yy += int(17.6 * scale)
            for ln in s_lines:
                d.text((cx, yy), ln, font=f_sub, fill="#5B6B7F", anchor="ma")
                yy += int(15.6 * scale)
            if bk:
                yy += 8 * scale
                bw = int(text_w(strings[lang][bk], 11, True)) + 16 * scale
                d.rounded_rectangle([cx - bw // 2, yy, cx + bw // 2,
                                     yy + 18 * scale], radius=9 * scale,
                                    fill="#FEF3E2", outline="#F5D48B",
                                    width=scale)
                d.text((cx, yy + 9 * scale), strings[lang][bk],
                       font=f_badge, fill="#B45309", anchor="mm")

    y = 10 * scale
    for lang in langs_draw:
        d.text((10 * scale, y), f"{lang.upper()} — BEFORE (112px)",
               font=f_label, fill="#33465E")
        d.text((10 * scale + col_w_px + gap, y), f"{lang.upper()} — AFTER (148px)",
               font=f_label, fill="#33465E")
        y += label_h
        draw_full(10 * scale, y, lang, before=True)
        draw_full(10 * scale + col_w_px + gap, y, lang, before=False)
        y += 2 * (148 * scale + gap) + 10 * scale
    png = os.path.join(outdir, "tiles-visual-check.png")
    img.save(png)
    print(f"wrote {png} ({img.size[0]}x{img.size[1]})")

    if _failures:
        print(f"\nFAIL: {len(_failures)} check(s) failed: {', '.join(_failures)}")
        return 1
    if _warnings:
        print(f"\nWARN: {len(_warnings)} warning(s): {', '.join(_warnings)}")
    print("\nOK: all tile checks passed")
    return 0


if __name__ == "__main__":
    sys.exit(main())
