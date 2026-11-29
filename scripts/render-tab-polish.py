#!/usr/bin/env python3
"""render-tab-polish.py — VISUAL + measurement verification for v0.17 Task 4.

Full-tab polish: measures the REAL i18n strings (all 4 languages, read
from Strings.*.xaml) against the REAL fixed widths in the XAML, at real
pixels with PIL — not script math on English only. Same lesson as
render-nav-icons.py / render-pills.py (0.10-0.16): script numbers are
not proof of the render; look at the PNG.

Fonts: DejaVu Sans (Bold for SemiBold/Bold — WIDER than Segoe UI
SemiBold, so a string that fits here fits on the PC too, conservative).
Bengali strings are measured with Noto Sans Bengali (DejaVu has no
Bengali glyphs; Noto also carries Latin, so mixed strings measure whole).

Checks (exit 1 on any FAIL):
  1. Nav labels (14.5 SemiBold) fit the 153px text column — OR every
     nav TextBlock carries TextTrimming="CharacterEllipsis" (the fix:
     Spanish "Administrador de cuentas" is ~210px, it can never fit).
  2. Dashboard row "Open" button text fits the Action column
     (110px -> 120px after the fix: text avail 48 -> 58).
  3. Dashboard 3 bottom buttons fit at 1440 / 1366 window widths
     (980 is reported only: the row is inherently tight there).
  4. Dashboard accounts title fits beside the 280px search box
     at 1440 / 1366 (980 reported only).
  5. Manager Filter / Sort / Browser combo items fit their combo
     widths — OR the item is an explicit TextBlock with
     TextTrimming="CharacterEllipsis".
  6. Logs filter + date combo items fit (same ellipsis rule).
  7. UpdateWindow buttons fit their fixed Width — OR use MinWidth
     (the fix: Bengali Upd_Now needs ~150px, Width 140 clips it).
  8. BrowserWindow Pause / Resume buttons fit — OR use MinWidth.
  9. Settings Data-card (130px) and About (120px) labels fit —
     OR carry TextWrapping="Wrap" (Spanish "Entradas de registro
     (hoy)" is ~170px, it can never fit 130px on one line).
 10. Settings tab pills: longest label fits one line at 1440
     (980 reported only: wrap is by design there).
 11. AppDialog Dlg_* button texts fit the 110px buttons.

Writes: <outdir>/tab-polish-visual-check.png — the worst cases drawn
at real pixels inside their available-width boxes (red = overflow,
green = fits), before-fix state on the left, fixed state on the right.
Usage: render-tab-polish.py [outdir]  (defaults to v0.17-push/out)
"""
import html as htmlmod
import os
import re
import sys

from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "src", "OutlookAccountManager")
OUT_DEFAULT = os.path.expanduser(
    "~/workspace/outlook-account-manager-delivery/v0.17-push/out")

DEJAVU = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
DEJAVU_B = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
NOTO_BN = "/usr/share/fonts/truetype/noto/NotoSansBengali-Regular.ttf"
NOTO_BN_B = "/usr/share/fonts/truetype/noto/NotoSansBengali-Bold.ttf"

LANGS = ["en", "ur", "bn", "es"]
LANG_NAME = {"en": "English", "ur": "Roman Urdu", "bn": "Bengali", "es": "Spanish"}
RED = (209, 52, 56)
GREEN = (22, 163, 74)
INK = (23, 35, 59)
MUTED = (91, 107, 132)
BOX = (15, 108, 189)
BG = (255, 255, 255)

_fonts = {}


def has_bengali(s):
    return any("\u0980" <= ch <= "\u09ff" for ch in s)


def font_for(s, px, bold):
    key = (has_bengali(s), px, bold)
    if key not in _fonts:
        if has_bengali(s):
            path = NOTO_BN_B if bold else NOTO_BN
        else:
            path = DEJAVU_B if bold else DEJAVU
        _fonts[key] = ImageFont.truetype(path, px)
    return _fonts[key]


def text_w(s, px, bold=False):
    return font_for(s, px, bold).getlength(s)


def load_strings():
    out = {}
    for lang in LANGS:
        p = os.path.join(SRC, "Strings", f"Strings.{lang}.xaml")
        raw = open(p, encoding="utf-8").read()
        d = {}
        for m in re.finditer(
                r'x:Key="([^"]+)">([^<]*)</system:String>', raw):
            d[m.group(1)] = htmlmod.unescape(m.group(2))
        out[lang] = d
    return out


STR = load_strings()


def worst(key, px, bold=False):
    """(worst_lang, worst_text, worst_width) across the 4 languages."""
    best = None
    for lang in LANGS:
        s = STR[lang].get(key, "")
        w = text_w(s, px, bold)
        if best is None or w > best[2]:
            best = (lang, s, w)
    return best


def read_xaml(rel):
    return open(os.path.join(SRC, rel), encoding="utf-8").read()


MW = read_xaml("MainWindow.xaml")
UPD = read_xaml("Views/UpdateWindow.xaml")
BW = read_xaml("Views/BrowserWindow.xaml")
APP = read_xaml("App.xaml")

failures = []
warnings = []
rows = []  # (label, status, detail) for the console + PNG


def check(name, ok, detail, warn_only=False):
    rows.append((name, "PASS" if ok else ("WARN" if warn_only else "FAIL"), detail))
    if not ok and not warn_only:
        failures.append(f"{name}: {detail}")
    elif not ok:
        warnings.append(f"{name}: {detail}")


# ---------- 1. Nav labels ----------
nav_keys = ["Nav_Dashboard", "Nav_Manager", "Nav_Add", "Nav_Create",
            "Nav_Multi", "Nav_Browser", "Nav_Builtin", "Nav_Emulator",
            "Nav_Export", "Nav_Logs", "Nav_Settings"]
NAV_AVAIL = 153  # sidebar 228 - margins 20 - padding 24 - icon 20 - gap 11
nav_trim = len(re.findall(r'<TextBlock Grid\.Column="2"[^>]*TextTrimming="CharacterEllipsis"',
                          MW))
nav_worst = max((worst(k, 14, True) for k in nav_keys), key=lambda t: t[2])
check("nav-labels",
      nav_worst[2] <= NAV_AVAIL or nav_trim >= 11,
      f"worst '{nav_worst[1]}' ({LANG_NAME[nav_worst[0]]}) "
      f"{nav_worst[2]:.0f}px vs {NAV_AVAIL}px; "
      f"ellipsis on {nav_trim}/11 nav TextBlocks")

# ---------- 2. Dashboard row Open button ----------
m = re.search(r'<DataGridTemplateColumn Header="\{DynamicResource Dash_ColAction\}" Width="(\d+)"',
              MW)
action_w = int(m.group(1)) if m else 110
open_avail = action_w - 34 - 4 - 24  # chevron btn + gap + Open padding 12*2
lang, txt, w = worst("Dash_RowOpen", 13, True)
check("dash-row-open",
      w <= open_avail,
      f"'{txt}' ({LANG_NAME[lang]}) {w:.0f}px vs {open_avail}px "
      f"(Action column {action_w}px)")

# ---------- 3. Dashboard 3 bottom buttons ----------
def dash_btn_avail(win_w):
    content = win_w - 228 - 32          # sidebar + ScrollViewer padding
    left = content - 340 - 14           # Quick Access column + gap
    inner = left - 32                    # card padding
    # Horizontal padding actually on the three buttons (default Button
    # style is 14,0; the row sets 12,0 — read it, don't assume it).
    pads = []
    for pat in (r'DashOpenSelectedBtn_Click', r'DashAddBtn_Click',
                r'DashCreateBtn_Click'):
        m = re.search(r'<Button[^>]*' + pat + r'[^>]*>', MW)
        pm = re.search(r'Padding="(\d+),0"', m.group(0)) if m else None
        pads.append(int(pm.group(1)) if pm else 14)
    pad = max(pads) * 2
    return (inner - 10) / 3 - pad - 22   # 3 buttons, margins, padding, icon+gap


for win_w in (1440, 1366):
    avail = dash_btn_avail(win_w)
    for key in ("Dash_BtnOpenSelected", "Nav_Add", "Dash_BtnCreate"):
        lang, txt, w = worst(key, 13, True)
        check(f"dash-btn-{win_w}-{key}",
              w <= avail,
              f"'{txt}' ({LANG_NAME[lang]}) {w:.0f}px vs {avail:.0f}px")
avail980 = dash_btn_avail(980)
lang, txt, w = worst("Dash_BtnOpenSelected", 13, True)
check("dash-btn-980", w <= avail980,
      f"'{txt}' ({LANG_NAME[lang]}) {w:.0f}px vs {avail980:.0f}px "
      f"at MinWidth 980 — row is inherently tight there",
      warn_only=True)

# ---------- 4. Dashboard accounts title vs search ----------
def dash_title_avail(win_w):
    content = win_w - 228 - 32
    left = content - 340 - 14
    return left - 32 - 280  # card padding + fixed 280px search box


for win_w in (1440, 1366):
    avail = dash_title_avail(win_w)
    lang, txt, w = worst("Dash_AccountsTitle", 16, True)
    check(f"dash-title-{win_w}", w <= avail,
          f"'{txt}' ({LANG_NAME[lang]}) {w:.0f}px vs {avail:.0f}px")
avail980 = dash_title_avail(980)
lang, txt, w = worst("Dash_AccountsTitle", 16, True)
check("dash-title-980", w <= avail980,
      f"'{txt}' ({LANG_NAME[lang]}) {w:.0f}px vs {avail980:.0f}px "
      f"at MinWidth 980 — title ellipsizes by design (TextTrimming set)",
      warn_only=True)

# ---------- 5/6. Combo items ----------
def combo_item_ok(xaml, combo_name, combo_width, keys, icon=False):
    """A combo's items fit, or every overflowing item is an explicit
    TextBlock with TextTrimming (then the dropdown shows an ellipsis,
    never a hard clip). Returns (ok, detail)."""
    avail = combo_width - 48 - (19 if icon else 0)  # template margins + icon
    worst_over = None
    for key in keys:
        lang, txt, w = worst(key, 13)
        if w > avail and (worst_over is None or w > worst_over[2]):
            worst_over = (lang, txt, w, key)
    if worst_over is None:
        return True, f"all fit in {avail:.0f}px"
    # Is that item ellipsised in the XAML?
    key = worst_over[3]
    pat = re.compile(r'<TextBlock[^>]*Text="\{DynamicResource ' + key +
                     r'\}"[^>]*TextTrimming="CharacterEllipsis"')
    if pat.search(xaml):
        return True, (f"'{worst_over[1]}' ({LANG_NAME[worst_over[0]]}) "
                      f"{worst_over[2]:.0f}px vs {avail:.0f}px — ellipsised")
    return False, (f"'{worst_over[1]}' ({LANG_NAME[worst_over[0]]}) "
                    f"{worst_over[2]:.0f}px vs {avail:.0f}px — HARD CLIP")


def combo_width(name, default):
    m = re.search(r'<ComboBox x:Name="' + name + r'" Width="(\d+)"', MW)
    return int(m.group(1)) if m else default


ok, d = combo_item_ok(MW, "FilterCombo", combo_width("FilterCombo", 150),
                      ["Mgr_FilterAll", "Mgr_FilterOnline",
                       "Mgr_FilterLogin", "Mgr_FilterNotReady"])
check("mgr-filter-combo", ok, d)
ok, d = combo_item_ok(MW, "SortCombo", combo_width("SortCombo", 150),
                      ["Mgr_SortName", "Mgr_SortLogin", "Mgr_SortStatus",
                       "Mgr_SortAdded"])
check("mgr-sort-combo", ok, d)
ok, d = combo_item_ok(MW, "ManagerBrowserCombo",
                      combo_width("ManagerBrowserCombo", 140),
                      ["Mgr_BrowserAll", "Mgr_BrowserBuiltin",
                       "Mgr_BrowserEmu"])
check("mgr-browser-combo", ok, d)
ok, d = combo_item_ok(MW, "LogFilterCombo", combo_width("LogFilterCombo", 170),
                      ["Log_FilterAll", "Log_FilterSuccess", "Log_FilterInfo",
                       "Log_FilterWarn", "Log_FilterError",
                       "Log_FilterCreate", "Log_FilterExports"], icon=True)
check("log-filter-combo", ok, d)
ok, d = combo_item_ok(MW, "LogDateCombo", combo_width("LogDateCombo", 140),
                      ["Log_DateToday", "Log_DateYesterday", "Log_DateWeek",
                       "Log_DateAll"])
check("log-date-combo", ok, d)

# ---------- 7. UpdateWindow buttons ----------
def btn_ok(xaml, name, key, px=13):
    m = re.search(r'<Button x:Name="' + name + r'"[^>]*?(?:Width|MinWidth)="(\d+)"',
                  xaml)
    if not m:
        return False, f"{name}: no Width/MinWidth found"
    is_min = 'MinWidth="' + m.group(1) + '"' in \
        re.search(r'<Button x:Name="' + name + r'"[^>]*?/?>', xaml).group(0)
    w = int(m.group(1))
    lang, txt, tw = worst(key, px, True)
    avail = w - 28
    if is_min:
        return True, (f"MinWidth {w}px — '{txt}' ({LANG_NAME[lang]}) "
                      f"{tw:.0f}px grows the button, never clips")
    return tw <= avail, (f"'{txt}' ({LANG_NAME[lang]}) {tw:.0f}px vs "
                         f"{avail:.0f}px (Width {w}px)")


for name, key in (("CancelBtn", "Upd_Cancel"), ("LaterBtn", "Upd_Later"),
                  ("PrimaryBtn", "Upd_Now")):
    ok, d = btn_ok(UPD, name, key)
    check(f"upd-{name}", ok, d)

# ---------- 8. BrowserWindow Pause / Resume ----------
for name, key in (("FillPauseBtn", "Bw_Pause"), ("FillResumeBtn", "Bw_Resume")):
    ok, d = btn_ok(BW, name, key)
    check(f"bw-{name}", ok, d)

# ---------- 9. Settings Data / About labels ----------
def labels_ok(keys, width, wrap_marker):
    worst_over = None
    for key in keys:
        lang, txt, w = worst(key, 13)
        if w > width and (worst_over is None or w > worst_over[2]):
            worst_over = (lang, txt, w, key)
    if worst_over is None:
        return True, f"all fit in {width}px"
    # wrapped? (each label key appears once in MainWindow.xaml)
    key = worst_over[3]
    pat = re.compile(r'<TextBlock[^>]*Text="\{DynamicResource ' + key +
                     r'\}"[^>]*TextWrapping="Wrap"')
    pat2 = re.compile(r'<TextBlock[^>]*TextWrapping="Wrap"[^>]*Text="\{DynamicResource '
                      + key + r'\}"')
    if pat.search(MW) or pat2.search(MW):
        return True, (f"'{worst_over[1]}' ({LANG_NAME[worst_over[0]]}) "
                      f"{worst_over[2]:.0f}px vs {width}px — wraps")
    return False, (f"'{worst_over[1]}' ({LANG_NAME[worst_over[0]]}) "
                    f"{worst_over[2]:.0f}px vs {width}px — OVERFLOWS into value")


ok, d = labels_ok(["Set_DataAccounts", "Set_DataLogs", "Set_DataFolder",
                   "Set_DataExt"], 130, "Data")
check("set-data-labels", ok, d)
ok, d = labels_ok(["Set_AboutVersion", "Set_AboutDesign", "Set_AboutPurpose",
                   "Set_AboutUpdate"], 120, "About")
check("set-about-labels", ok, d)

# ---------- 10. Settings tab pills ----------
# Card inner at 1440: content 1180 - card padding 32 = 1148; 5 columns,
# button Margin 3,0 + Padding 14,8 -> text avail ~195.
pill_avail_1440 = (1180 - 32) / 5 - 6 - 28
worst_pill = max((worst(k, 13, True) for k in
                  ["Set_TabGeneral", "Set_TabBrowser", "Set_TabEmulator",
                   "Set_TabExport", "Set_TabAbout"]), key=lambda t: t[2])
check("set-tab-pills-1440", worst_pill[2] <= pill_avail_1440,
      f"'{worst_pill[1]}' ({LANG_NAME[worst_pill[0]]}) "
      f"{worst_pill[2]:.0f}px vs {pill_avail_1440:.0f}px (one line)")
pill_avail_980 = (720 - 32) / 5 - 6 - 28
check("set-tab-pills-980", worst_pill[2] <= pill_avail_980,
      f"'{worst_pill[1]}' {worst_pill[2]:.0f}px vs {pill_avail_980:.0f}px "
      f"at MinWidth 980 — wraps to 2 lines by design (TextWrapping set)",
      warn_only=True)

# ---------- 11. AppDialog buttons ----------
for key in ("Dlg_OK", "Dlg_Cancel", "Dlg_Yes", "Dlg_No"):
    lang, txt, w = worst(key, 13, True)
    check(f"dlg-{key}", w <= 110 - 28,
          f"'{txt}' ({LANG_NAME[lang]}) {w:.0f}px vs 82px")


# ---------- PNG: worst cases at real pixels ----------
def ellipsize(s, px, bold, avail):
    f = font_for(s, px, bold)
    if f.getlength(s) <= avail:
        return s
    ell = "…"
    lo, hi = 0, len(s)
    while lo < hi:
        mid = (lo + hi + 1) // 2
        if f.getlength(s[:mid] + ell) <= avail:
            lo = mid
        else:
            hi = mid - 1
    return s[:lo] + ell


def draw_case(draw, y, title, text, px, bold, avail, fixed_width,
              use_ellipsis, use_minwidth, wrap=False):
    """Draw one case: box of the available width, text inside.
    fixed_width: the button/box outer width (None = avail box only).
    Returns the next y."""
    draw.text((10, y), title, fill=MUTED,
              font=ImageFont.truetype(DEJAVU, 13))
    y += 20
    box_w = fixed_width if fixed_width else avail
    if use_minwidth and fixed_width:
        # MinWidth: the button GROWS to fit the text, so the effective
        # available width grows with it (button width - padding 28).
        need = text_w(text, px, bold) + 28
        box_w = max(fixed_width, need)
        avail = box_w - 28
    if wrap:
        f = font_for(text, px, bold)
        words, lines, cur = text.split(" "), [], ""
        for wd in words:
            trial = (cur + " " + wd).strip()
            if f.getlength(trial) <= avail or not cur:
                cur = trial
            else:
                lines.append(cur)
                cur = wd
        lines.append(cur)
        box_h = 8 + len(lines) * 18 + 8
        draw.rectangle([10, y, 10 + box_w, y + box_h], outline=BOX, width=1)
        for i, ln in enumerate(lines):
            draw.text((10 + 14, y + 8 + i * 18), ln, fill=INK, font=f)
        draw.text((560, y + 8), "OK", fill=GREEN,
                  font=ImageFont.truetype(DEJAVU_B, 13))
        return y + box_h + 14
    draw.rectangle([10, y, 10 + box_w, y + 34], outline=BOX, width=1)
    if use_ellipsis:
        shown = ellipsize(text, px, bold, avail)
    else:
        shown = text
    f = font_for(shown, px, bold)
    tw = f.getlength(shown)
    overflow = tw > avail and not use_ellipsis
    draw.text((10 + 14, y + 8), shown, fill=RED if overflow else INK, font=f)
    if overflow:
        draw.line([10 + avail, y, 10 + avail, y + 34], fill=RED, width=2)
    status_x = 560
    draw.text((status_x, y + 8), "OVERFLOW" if overflow else "OK",
              fill=RED if overflow else GREEN,
              font=ImageFont.truetype(DEJAVU_B, 13))
    return y + 62


def build_png(outdir):
    nav_trimmed = nav_trim >= 11
    upd_min = 'MinWidth="' in UPD.split("PrimaryBtn")[1][:120]
    sort_ellipsised = bool(re.search(
        r'<TextBlock[^>]*Text="\{DynamicResource Mgr_SortLogin\}"[^>]*'
        r'TextTrimming="CharacterEllipsis"', MW))
    data_wrapped = bool(re.search(
        r'<TextBlock[^>]*Text="\{DynamicResource Set_DataLogs\}"[^>]*'
        r'TextWrapping="Wrap"', MW))
    cases = []
    # (title, text, px, bold, avail, fixed_width, ellipsis, minwidth)
    lang, txt, _ = worst("Nav_Manager", 14, True)
    cases.append((f"Nav label — {LANG_NAME[lang]} (avail 153px)", txt, 14,
                  True, NAV_AVAIL, None, nav_trimmed, False))
    lang, txt, _ = worst("Mgr_SortLogin", 13)
    cases.append((f"Manager Sort combo — {LANG_NAME[lang]} (avail 102px)",
                  txt, 13, False, 102, None, sort_ellipsised, False))
    lang, txt, _ = worst("Upd_Now", 13, True)
    cases.append((f"Update Now button — {LANG_NAME[lang]} (Width/MinWidth 140px)",
                  txt, 13, True, 112, 140, False, upd_min))
    lang, txt, _ = worst("Set_DataLogs", 13)
    cases.append((f"Settings Data label — {LANG_NAME[lang]} (col 130px, "
                  f"{'wraps' if data_wrapped else 'no wrap'})",
                  txt, 13, False, 130, None, False, False, data_wrapped))
    lang, txt, _ = worst("Dash_RowOpen", 13, True)
    cases.append((f"Dashboard Open button — {LANG_NAME[lang]} "
                  f"(Action col {action_w}px, avail {open_avail}px)",
                  txt, 13, True, open_avail, open_avail + 24, False, False))

    h = 24 + len(cases) * 62 + 16
    img = Image.new("RGB", (900, h), BG)
    d = ImageDraw.Draw(img)
    d.text((10, 0), "Tab polish — worst cases at real pixels "
           "(red line = available width, red text = overflow)",
           fill=INK, font=ImageFont.truetype(DEJAVU_B, 14))
    y = 28
    for c in cases:
        y = draw_case(d, y, *c)
    os.makedirs(outdir, exist_ok=True)
    p = os.path.join(outdir, "tab-polish-visual-check.png")
    img.save(p)
    return p


def main():
    outdir = sys.argv[1] if len(sys.argv) > 1 else OUT_DEFAULT
    png = build_png(outdir)
    print(f"PNG: {png}")
    for name, status, detail in rows:
        print(f"[{status}] {name}: {detail}")
    if warnings:
        print(f"\n{len(warnings)} warning(s) (980px edge, by design):")
        for w in warnings:
            print(f"  - {w}")
    if failures:
        print(f"\nFAIL: {len(failures)} check(s) failed")
        return 1
    print("\nrender-tab-polish OK — every tab-polish check passes "
          "(see the PNG for the rendered worst cases).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
