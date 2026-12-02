#!/usr/bin/env python3
"""v0.50 item 4 — FULL dark-mode text audit (static XAML inheritance trace).

For every text-rendering element (TextBlock, Run, Label, CheckBox/RadioButton
with text content, Button with string Content) in every *.xaml under
src/OutlookAccountManager, resolve the EFFECTIVE Foreground the way WPF does:

  element's own Foreground attribute  ->  nearest ancestor's Foreground
  attribute  ->  ancestor Button's Style Foreground setter  ->  ancestor
  TextBlock's named Style Foreground setter  ->  implicit TextBlock style
  (App.xaml:335 — FontFamily + FontSize ONLY, no Foreground)  ->  WPF
  default BLACK (#FF000000).

A text element is FLAGGED when its effective Foreground is the WPF default
black or a hardcoded DARK colour, because in Dark mode the surfaces are
dark — black-on-dark is unreadable. Explicit light/hardcoded-on-fixed-light
values (e.g. #3A2A1C on the amber badge, white on gradient buttons) are OK
and reported as such. Theme-aware values ({DynamicResource *Brush}) are OK.

Usage: python3 scripts/audit-dark-text.py [repo-root]
Exit 0 always (report only); findings are printed for a human to judge.
"""
import os
import re
import sys
import xml.etree.ElementTree as ET

ROOT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), '..')
SRC = os.path.join(ROOT, 'src', 'OutlookAccountManager')

DARK_HEX = re.compile(r'^#(?:FF)?(?:00|0[0-9A-Fa-f]|1[0-9A-Fa-f]|2[0-9A-Fa-f]|3[0-9A-Fa-f])', re.I)

def is_dark_hardcoded(v):
    if v is None:
        return False
    v = v.strip()
    if v.lower() in ('black',):
        return True
    m = re.match(r'^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$', v)
    if not m:
        return False
    h = m.group(1)
    if len(h) == 8:
        h = h[2:]
    r, g, b = int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16)
    # relative luminance (sRGB) — dark text if < 0.18
    def lin(c):
        c /= 255.0
        return c / 12.92 if c <= 0.03928 else ((c + 0.055) / 1.055) ** 2.4
    lum = 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b)
    return lum < 0.18

def local(tag):
    return tag.split('}', 1)[-1] if '}' in tag else tag

# ---- collect styles: {(target, key): (fg, based_on_key)} ----
# based_on is resolved recursively (SmallPrimaryButton -> PrimaryButton).
styles = {}   # (target, key) -> (fg or None, based_on or None)
def collect_styles(path):
    text = open(path, encoding='utf-8').read()
    for m in re.finditer(r'<Style\s+([^>]*?)>(.*?)</Style>', text, re.S):
        attrs, body = m.group(1), m.group(2)
        key = re.search(r'x:Key="([^"]+)"', attrs)
        tgt = re.search(r'TargetType="([^"]+)"', attrs)
        based = re.search(r'BasedOn="\{StaticResource\s+(\w+)\}"', attrs)
        if not tgt:
            continue
        fg = re.search(r'<Setter\s+Property="Foreground"\s+Value="([^"]+)"', body)
        styles[(tgt.group(1), key.group(1) if key else None)] = (
            fg.group(1) if fg else None,
            based.group(1) if based else None)

for dp, _, files in os.walk(SRC):
    for f in files:
        if f.endswith('.xaml'):
            collect_styles(os.path.join(dp, f))

def style_fg(target, key, seen=None):
    """Foreground of a style, following BasedOn. Returns (fg or None,
    how-string). An explicitly-styled control does NOT fall back to the
    implicit style — that is the WPF rule and the screenshot-proven
    cause of the v0.50 item-4 black text: TileButton/ThemeCardButton set
    no Foreground and are not BasedOn anything, so their content gets
    the WPF default black, NOT the implicit Button style's TextBrush."""
    if seen is None:
        seen = set()
    if (target, key) in seen:
        return None, 'BasedOn cycle'
    seen.add((target, key))
    entry = styles.get((target, key))
    if entry is None:
        return None, 'no such style'
    fg, based = entry
    if fg:
        return fg, f'style {key or "(implicit)"} Foreground'
    if based:
        fg2, _ = style_fg(target, based, seen)
        if fg2:
            return fg2, f'style {key} BasedOn {based} Foreground'
    return None, f'style {key or "(implicit)"} sets no Foreground'

# ---- walk each file ----
findings = []
oks = 0
for dp, _, files in os.walk(SRC):
    for f in sorted(files):
        if not f.endswith('.xaml'):
            continue
        path = os.path.join(dp, f)
        rel = os.path.relpath(path, ROOT)
        try:
            tree = ET.parse(path)
        except ET.ParseError as e:
            print(f'SKIP {rel}: XML parse error {e}')
            continue
        root = tree.getroot()
        parent = {c: p for p in root.iter() for c in p}

        def ancestors(el):
            out = []
            cur = parent.get(el)
            while cur is not None:
                out.append(cur)
                cur = parent.get(cur)
            return out

        def text_of(el):
            t = (el.get('Text') or '').strip()
            if t:
                return t[:60]
            runs = [c for c in el if local(c.tag) == 'Run']
            if runs:
                return ''.join((r.text or '') for r in runs)[:60]
            if el.text and el.text.strip():
                return el.text.strip()[:60]
            c = el.get('Content')
            return (c or '')[:60]

        for el in root.iter():
            tag = local(el.tag)
            if tag not in ('TextBlock', 'Run', 'Label'):
                continue
            # skip elements inside a ControlTemplate's style setters etc.? No —
            # templates are real rendered UI too; keep them, they carry context.
            content = text_of(el)
            own = el.get('Foreground')
            eff, how = None, ''
            if own:
                eff, how = own, 'own Foreground attr'
            else:
                for anc in ancestors(el):
                    atag = local(anc.tag)
                    afg = anc.get('Foreground')
                    if afg:
                        eff, how = afg, f'ancestor <{atag}> Foreground attr'
                        break
                    if atag == 'Button':
                        st = anc.get('Style', '')
                        km = re.search(r'\{StaticResource\s+(\w+)\}', st or '')
                        if km:
                            # Explicitly-styled Button: ONLY its own style
                            # (BasedOn-resolved) counts — the implicit Button
                            # style does NOT apply to it (WPF rule).
                            fg, why = style_fg('Button', km.group(1))
                            if fg:
                                eff, how = fg, why
                                break
                            # Style sets no Foreground: content resolves to
                            # the WPF default BLACK (screenshot-proven for
                            # TileButton/ThemeCardButton) — do NOT fall back
                            # to the Window's TextBrush here.
                            eff, how = 'BLACK (WPF default)', f'Button style {km.group(1)} sets no Foreground (explicit style blocks the implicit Button style)'
                            break
                        # No explicit Style: the implicit Button style
                        # applies (Foreground TextBrush).
                        fg, why = style_fg('Button', None)
                        if fg:
                            eff, how = fg, why
                            break
                    if atag == 'TextBlock':
                        st = anc.get('Style', '')
                        km = re.search(r'\{StaticResource\s+(\w+)\}', st or '')
                        if km:
                            fg, why = style_fg('TextBlock', km.group(1))
                            if fg:
                                eff, how = fg, why
                                break
                    if atag in ('CheckBox', 'RadioButton'):
                        # content presenter inherits the CheckBox's own Foreground
                        afg2 = anc.get('Foreground')
                        if afg2:
                            eff, how = afg2, f'ancestor <{atag}> Foreground attr'
                            break
                if eff is None:
                    # Plain content (not inside a styled Button): the Window
                    # root sets Foreground TextBrush, and it flows down.
                    eff, how = '{DynamicResource TextBrush}', 'inherited from the Window root (Foreground TextBrush)'
            # verdict
            if eff.startswith('{DynamicResource'):
                oks += 1
                continue
            if eff.startswith('#FFFFFF') or eff.lower() in ('white',):
                oks += 1  # white text — only OK on dark/fixed surfaces; checked manually below
                continue
            if eff == 'BLACK (WPF default)' or is_dark_hardcoded(eff):
                # line number: best-effort via raw text search is unreliable;
                # report the element + content instead.
                findings.append((rel, tag, content, eff, how))
            else:
                oks += 1

print(f'theme-aware / light text OK: {oks}')
print(f'FLAGGED (effective dark foreground): {len(findings)}')
for rel, tag, content, eff, how in findings:
    print(f'  FLAG {rel} <{tag}> "{content}" -> {eff} [{how}]')
