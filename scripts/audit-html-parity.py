#!/usr/bin/env python3
"""v0.42 — HTML -> LIVE 100% parity audit.

Compares every tab of the approved clean-design mockup
(dashboard-clean-redesign.html) against the live tool (MainWindow.xaml
+ Views/BrowserWindow.xaml) and prints, per tab, what the HTML has
that live is MISSING and what live has that the HTML does NOT have
(EXTRA). Text is compared after resolving the live i18n keys through
Strings.en.xaml, so "Open Selected Account" matches
Dash_BtnOpenSelected in any language.

Usage: python3 scripts/audit-html-parity.py [--tab <name>]
Exit 1 if any tab has a MISSING or EXTRA item.
"""
import re
import sys
import xml.etree.ElementTree as ET

ROOT = "/home/hatch/workspace/outlook-account-manager"
MOCKUP = "/home/hatch/workspace/your_files/dashboard-clean-redesign/dashboard-clean-redesign.html"
XAML_NS = "{http://schemas.microsoft.com/winfx/2006/xaml/presentation}"
X_NS = "{http://schemas.microsoft.com/winfx/2006/xaml}"

TABMAP = {"dashboard": "PageDashboard", "accounts": "PageAccountManager",
          "add": "PageAddAccount", "create": "PageCreateAccount",
          "multi": "PageMultiWindow", "browsers": "PageBrowserOptions",
          "mobile": "PageMobileTab", "export": "PageExport",
          "logs": "PageLogs", "settings": "PageSettings"}


def norm(t):
    t = re.sub(r"\s+", " ", (t or "").strip().lower())
    # v0.42: dashes normalize — HTML uses en/em dashes (1–24, Outlook —
    # use your Microsoft account.) where live uses hyphens (1-24).
    # Without this every such label reads as a false MISSING/EXTRA.
    t = t.replace("—", "-").replace("–", "-")
    return t.strip(" .:—-*").replace("*", "").strip()


def load_strings():
    tree = ET.parse(ROOT + "/src/OutlookAccountManager/Strings/Strings.en.xaml")
    out = {}
    for el in tree.getroot().iter():
        key = el.attrib.get(X_NS + "Key")
        if key and el.text:
            out[key] = el.text.strip()
    return out


STR = load_strings()


def resolve(v):
    if not v:
        return ""
    m = re.match(r"\{(?:Dynamic|Static)Resource\s+([^}]+)\}", v)
    if m:
        return STR.get(m.group(1).strip(), "[?" + m.group(1).strip() + "]")
    return v


def local(tag):
    return tag.split("}")[-1]


def xaml_items(path, page_name):
    tree = ET.parse(path)
    root = tree.getroot()
    # v0.42: page_name None means "the Window root itself" — the
    # Built-in Browser is a separate Window with no named root Grid
    # (the old "BuiltinRoot" name never existed and the assert crashed).
    if page_name is None:
        page = root
    else:
        page = None
        for el in root.iter():
            if el.attrib.get(X_NS + "Name") == page_name:
                page = el
                break
        assert page is not None, page_name + " not found in " + path
    items = []
    cards = 0
    for el in page.iter():
        ln = local(el.tag)
        if ln == "Border" and "CardBorderStyle" in el.attrib.get("Style", ""):
            cards += 1
        if ln == "TextBlock":
            t = resolve(el.attrib.get("Text", ""))
            if t:
                items.append(("text", norm(t)))
            # <TextBlock><Run Text=".."/>... — collect Run texts too.
            for run in el:
                if local(run.tag) == "Run" and run.attrib.get("Text"):
                    items.append(("text", norm(resolve(run.attrib["Text"]))))
        elif ln == "Button":
            content = el.attrib.get("Content", "")
            style = el.attrib.get("Style", "")
            sm = re.search(r"StaticResource\s+(\w+)", style)
            sty = sm.group(1) if sm else ""
            texts = []
            if content:
                texts.append(resolve(content))
            for tb in el.iter():
                if local(tb.tag) == "TextBlock" and tb.attrib.get("Text"):
                    texts.append(resolve(tb.attrib["Text"]))
            label = " / ".join(x for x in texts if x)
            if label:
                items.append(("button:" + sty, norm(label)))
            elif el.attrib.get("ToolTip"):
                items.append(("button:" + sty, "tip:" + norm(resolve(el.attrib["ToolTip"]))))
        elif ln == "TextBox":
            tag = resolve(el.attrib.get("Tag", ""))
            items.append(("input", norm(tag) if tag else "(textbox)"))
        elif ln == "PasswordBox":
            items.append(("input", "(password)"))
        elif ln == "ComboBox":
            items.append(("combo", el.attrib.get(X_NS + "Name", "?")))
        elif ln == "DatePicker":
            items.append(("date", ""))
        elif ln in ("CheckBox", "RadioButton"):
            c = resolve(el.attrib.get("Content", ""))
            items.append((ln.lower(), norm(c)))
        elif ln in ("DataGridTextColumn", "DataGridTemplateColumn"):
            items.append(("col", norm(resolve(el.attrib.get("Header", "")))))
    return items, cards


def strip_tags(s):
    s = re.sub(r"<[^>]+>", " ", s)
    s = s.replace("&amp;", "&").replace("&rsquo;", "'").replace("&ldquo;", '"')
    s = s.replace("&rdquo;", '"').replace("&mdash;", "—").replace("&nbsp;", " ")
    return s


def html_items(html, view):
    # Sections nest inner <section> tags — slice by line ranges instead.
    lines = html.splitlines()
    starts = [(i, re.search(r'data-view="([^"]+)"', lines[i]).group(1))
              for i, l in enumerate(lines) if 'class="page-view' in l]
    sec = None
    for idx, (ln, v) in enumerate(starts):
        if v == view:
            end = starts[idx + 1][0] if idx + 1 < len(starts) else len(lines)
            sec = "\n".join(lines[ln:end])
            break
    assert sec is not None, "no mockup section " + view
    items = []
    cards = len(re.findall(r'<(?:section|div) class="card[ "]', sec))
    # Sample table rows are demo data, not structure: compare tables
    # separately (columns + pill + open button) and skip row contents.
    sec_nt = re.sub(r"<tbody>.*?</tbody>", "", sec, flags=re.S)
    # Walk the section in order: headings, buttons, labels, inputs, th, options, pills.
    pos = 0
    pat = re.compile(
        r'<h[23][^>]*>(.*?)</h[23]>'
        r'|<button[^>]*class="([^"]*)"[^>]*>(.*?)</button>'
        r'|<label[^>]*>(.*?)</label>'
        r'|<input[^>]*placeholder="([^"]*)"[^>]*>'
        r'|<th[^>]*>(.*?)</th>'
        r'|<option[^>]*>(.*?)</option>'
        r'|<span class="pill[^"]*">(.*?)</span>',
        re.S)
    for mm in pat.finditer(sec_nt):
        if mm.group(1) is not None:
            items.append(("text", norm(strip_tags(mm.group(1)))))
        elif mm.group(2) is not None:
            cls = mm.group(2)
            kind = "btn"
            for k in ("btn-orange", "btn-green", "btn-purple", "btn-light",
                      "mini-btn", "tile", "theme-card", "subtab", "open-btn"):
                if k in cls:
                    kind = k
                    break
            items.append(("button:" + kind, norm(strip_tags(mm.group(3)))))
        elif mm.group(4) is not None:
            items.append(("text", norm(strip_tags(mm.group(4)))))
        elif mm.group(5) is not None:
            items.append(("input", norm(mm.group(5))))
        elif mm.group(6) is not None:
            items.append(("col", norm(strip_tags(mm.group(6)))))
        elif mm.group(7) is not None:
            items.append(("option", norm(strip_tags(mm.group(7)))))
        elif mm.group(8) is not None:
            items.append(("pill", norm(strip_tags(mm.group(8)))))
    return items, cards


def compare(view, h_items, h_cards, l_items, l_cards):
    # Kind-agnostic text match: a button labelled X in HTML matches a
    # button/text X in live. ComboBox <option>s are code-bound in live
    # (ItemsSource) so they are not comparable — skip them.
    h_texts = [t for (k, t) in h_items if k != "option" and t]
    l_texts = [t for (k, t) in l_items if k != "option" and t]
    missing, extra = [], []
    l_pool = list(l_texts)
    for t in h_texts:
        if t in l_pool:
            l_pool.remove(t)
        else:
            missing.append(t)
    h_pool = list(h_texts)
    for t in l_texts:
        if t in h_pool:
            h_pool.remove(t)
        else:
            extra.append(t)
    # Buttons must exist as BUTTONS (not just as text) in live.
    h_btns = sorted({t for (k, t) in h_items if k.startswith("button") and t})
    l_btns = sorted({t for (k, t) in l_items if k.startswith("button") and t})
    missing_btns = [b for b in h_btns if b not in l_btns]
    bad = 0
    print("== %-10s HTML %d items/%d cards | LIVE %d items/%d cards | MISSING %d EXTRA %d | missing-buttons %d"
          % (view, len(h_texts), h_cards, len(l_texts), l_cards, len(missing), len(extra), len(missing_btns)))
    for t in missing:
        print("   MISSING  text         %s" % t)
        bad += 1
    for t in missing_btns:
        print("   MISSING-BTN            %s" % t)
        bad += 1
    for t in extra:
        print("   EXTRA    text         %s" % t)
        bad += 1
    return bad


def main():
    only = None
    if "--tab" in sys.argv:
        only = sys.argv[sys.argv.index("--tab") + 1]
    html = open(MOCKUP, encoding="utf-8").read()
    bad = 0
    for view, page in TABMAP.items():
        if only and view != only:
            continue
        h_items, h_cards = html_items(html, view)
        l_items, l_cards = xaml_items(ROOT + "/src/OutlookAccountManager/MainWindow.xaml", page)
        bad += compare(view, h_items, h_cards, l_items, l_cards)
    # Built-in Browser window vs the mockup builtin view (Window root,
    # v0.42 fix — the old "BuiltinRoot" name never existed).
    if not only or only == "builtin":
        h_items, h_cards = html_items(html, "builtin")
        l_items, l_cards = xaml_items(
            ROOT + "/src/OutlookAccountManager/Views/BrowserWindow.xaml", None)
        bad += compare("builtin", h_items, h_cards, l_items, l_cards)
    if bad:
        print("PARITY FAIL: %d differing items" % bad)
        sys.exit(1)
    print("PARITY PASS: every tab matches the mockup (text/structure).")


if __name__ == "__main__":
    main()
