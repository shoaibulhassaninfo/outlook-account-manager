#!/usr/bin/env python3
"""v0.42 — render the app's own Orbit O logo in 3D (depth / gloss / shadow)
and normalise the real official browser logos.

Why this script exists (Shoaib, 2026-12-01 12:43 EST, LOGOS RULE):
every logo the app shows must be colourful and look 3D — flat hand-drawn
marks are out. Real official brand logos only; nothing is invented here.

  * Browser logos: the REAL official artwork, downloaded from Wikimedia
    Commons / en.wikipedia (official logo files, rendered to PNG by
    Wikimedia's thumbnail service) — Chrome, Firefox, Edge, Opera, Brave,
    Vivaldi, DuckDuckGo. This script only normalises them (square 128px
    canvas, aspect kept, transparent padding); it never redraws them.
    DuckDuckGo's post-2023 file is the duck roundel + wordmark, so the
    roundel (rows 0..191, the gap at 192..218) is cropped first.
  * App logo (Orbit O, Logo 3 — Shoaib's pick, identity UNCHANGED):
    the same charcoal tile + amber ring + 3 dots, re-rendered with depth:
    vertical tile gradient, top gloss, soft drop shadow, radial-gradient
    ring with a top-left light and bottom shade, glossy sphere dots.
    Written to Assets/app.ico (16/24/32/48/64/128/256) + app.ico.b64
    (single-line base64, the form CI decodes) and a 128px PNG for the
    About page / mockup reference.
  * Extension icons: the SAME Orbit O in its amber-tile variant
    (amber tile + white ring, no dots — the identity extension/icons
    already had), re-rendered with the same depth treatment.

Usage: python3 scripts/render-app-logo.py [download-dir]
  download-dir defaults to /tmp/v042-logos (the verified downloads).
Outputs are written into the repo (Assets/ + extension/icons/).
Exit 1 if any browser logo is missing or not a real PNG.
"""
import base64
import math
import os
import sys

from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "src", "OutlookAccountManager", "Assets")
LOGOS = os.path.join(SRC, "BrowserLogos")
EXT_ICONS = os.path.join(ROOT, "extension", "icons")

BROWSERS = ["chrome", "firefox", "edge", "opera", "brave", "vivaldi", "duckduckgo"]
SIZE = 128


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def rounded_rect_mask(size, radius):
    m = Image.new("L", (size, size), 0)
    d = ImageDraw.Draw(m)
    d.rounded_rectangle([0, 0, size - 1, size - 1], radius=radius, fill=255)
    return m


def _smooth(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def vertical_gradient(size, top, mid, bottom):
    """3-stop vertical gradient, smoothstep-blended — no visible band
    where the stops meet (the v0.42 first render had a hard horizon
    line at the mid stop)."""
    g = Image.new("RGB", (1, size))
    px = g.load()
    for y in range(size):
        t = y / max(1, size - 1)
        px[0, y] = lerp(top, mid, _smooth(t / 0.5)) if t < 0.5 else lerp(mid, bottom, _smooth((t - 0.5) / 0.5))
    return g.resize((size, size))


def top_gloss(size, strength=70):
    """White light falling from the top, fading out by ~65% height.
    The fade MUST be long and gentle: a short fade leaves a visible
    horizon line where the lightening stops (first v0.42 render)."""
    g = Image.new("L", (1, size))
    px = g.load()
    for y in range(size):
        t = y / max(1, size - 1)
        px[0, y] = round(strength * max(0.0, 1.0 - t / 0.65) ** 1.2)
    gloss = Image.merge("RGBA", (Image.new("L", (size, size), 255),
                                 Image.new("L", (size, size), 255),
                                 Image.new("L", (size, size), 255),
                                 g.resize((size, size))))
    return gloss


def ring_mask(size, cx, cy, r_out, thick):
    m = Image.new("L", (size, size), 0)
    d = ImageDraw.Draw(m)
    d.ellipse([cx - r_out, cy - r_out, cx + r_out, cy + r_out], fill=255)
    d.ellipse([cx - r_out + thick, cy - r_out + thick,
               cx + r_out - thick, cy + r_out - thick], fill=0)
    return m


def radial_light(size, cx, cy, r, peak=200):
    """White radial light centred on (cx, cy), fading to 0 at radius r."""
    g = Image.new("L", (size, size), 0)
    px = g.load()
    for y in range(size):
        for x in range(size):
            dist = math.hypot(x - cx, y - cy) / r
            if dist < 1.0:
                px[x, y] = round(peak * (1.0 - dist) ** 1.8)
    return g


def sphere_dot(base, cx, cy, r, colour):
    """A glossy sphere: base colour + top-left light + specular spot."""
    layer = Image.new("RGBA", base.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=colour + (255,))
    light = Image.new("RGBA", base.size, (0, 0, 0, 0))
    la = radial_light(base.size[0], cx - r // 3, cy - r // 3, r)
    white = Image.new("RGBA", base.size, (255, 255, 255, 255))
    light.paste(white, (0, 0), la)
    layer = Image.alpha_composite(layer, light)
    d = ImageDraw.Draw(layer)
    sr = max(2, r // 4)
    d.ellipse([cx - r // 2 - sr, cy - r // 2 - sr, cx - r // 2 + sr, cy - r // 2 + sr],
              fill=(255, 255, 255, 170))
    base.alpha_composite(layer)


def render_orbit_o(size=512, charcoal=True):
    """Orbit O, Logo 3 identity, rendered with depth. Returns RGBA image."""
    s = size
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    # Soft drop shadow under the tile.
    shadow = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    ds = ImageDraw.Draw(shadow)
    ds.rounded_rectangle([s * 0.03, s * 0.05, s * 0.97, s * 0.99],
                         radius=int(s * 0.22), fill=(0, 0, 0, 110))
    shadow = shadow.filter(ImageFilter.GaussianBlur(s * 0.02))
    img.alpha_composite(shadow)
    # Tile.
    tile_mask = rounded_rect_mask(s, int(s * 0.22))
    if charcoal:
        tile = vertical_gradient(s, (58, 58, 63), (35, 35, 38), (19, 19, 22)).convert("RGBA")
    else:
        tile = vertical_gradient(s, (255, 194, 75), (245, 158, 11), (217, 119, 6)).convert("RGBA")
    tile.putalpha(tile_mask)
    img.alpha_composite(tile)
    # Top gloss on the tile + bottom inner shade, both clipped to the tile.
    gloss = top_gloss(s, 48 if charcoal else 70)
    gloss.putalpha(Image.composite(gloss.split()[3], Image.new("L", (s, s), 0), tile_mask))
    img.alpha_composite(gloss)
    shade = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    sh = ImageDraw.Draw(shade)
    for y in range(s):
        t = y / max(1, s - 1)
        if t > 0.82:
            sh.line([(0, y), (s, y)], fill=(0, 0, 0, round(70 * (t - 0.82) / 0.18)))
    shade.putalpha(Image.composite(shade.split()[3], Image.new("L", (s, s), 0), tile_mask))
    img.alpha_composite(shade)
    # Ring (angular light: bright top-left, deep amber bottom-right).
    cx, cy, r_out, thick = s // 2, int(s * 0.535), int(s * 0.242), int(s * 0.062)
    rmask = ring_mask(s, cx, cy, r_out, thick)
    if charcoal:
        ring = vertical_gradient(s, (255, 210, 122), (245, 166, 35), (200, 90, 16)).convert("RGBA")
    else:
        ring = vertical_gradient(s, (255, 255, 255), (255, 244, 214), (255, 227, 179)).convert("RGBA")
    ring.putalpha(rmask)
    img.alpha_composite(ring)
    # Light on the ring (top-left) + shade at the bottom, clipped to ring.
    light = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    la = radial_light(s, cx - r_out // 2, cy - r_out // 2, r_out)
    light.paste(Image.new("RGBA", (s, s), (255, 255, 255, 255)), (0, 0), la)
    light.putalpha(Image.composite(light.split()[3], Image.new("L", (s, s), 0), rmask))
    img.alpha_composite(light)
    # 3 dots (charcoal variant only — the amber extension variant has none).
    if charcoal:
        dot_r = int(s * 0.031)
        for dx, dy in ((0.5, 0.129), (0.188, 0.781), (0.812, 0.781)):
            sphere_dot(img, int(s * dx), int(s * dy), dot_r, (245, 166, 35))
    return img


def normalise_logos(download_dir):
    os.makedirs(LOGOS, exist_ok=True)
    for name in BROWSERS:
        src = os.path.join(download_dir, name + ".png")
        if not os.path.isfile(src):
            print("MISSING browser logo download: %s" % src)
            return False
        im = Image.open(src)
        if im.format != "PNG":
            print("NOT a PNG: %s (%s)" % (src, im.format))
            return False
        im = im.convert("RGBA")
        if name == "duckduckgo":
            # Post-2023 file = roundel + wordmark; keep the roundel only.
            im = im.crop((0, 0, im.width, 192))
            bbox = im.getbbox()
            if bbox:
                im = im.crop(bbox)
        w, h = im.size
        scale = SIZE / max(w, h)
        im = im.resize((max(1, round(w * scale)), max(1, round(h * scale))), Image.LANCZOS)
        canvas = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
        canvas.alpha_composite(im, ((SIZE - im.width) // 2, (SIZE - im.height) // 2))
        out = os.path.join(LOGOS, name + ".png")
        canvas.save(out, "PNG")
        print("logo %-11s %s (%d bytes)" % (name, out, os.path.getsize(out)))
    return True


def main():
    download_dir = sys.argv[1] if len(sys.argv) > 1 else "/tmp/v042-logos"
    ok = normalise_logos(download_dir)
    if not ok:
        sys.exit(1)
    # App icon (charcoal Orbit O, 3D).
    big = render_orbit_o(512, charcoal=True)
    ico_path = os.path.join(SRC, "app.ico")
    big.save(ico_path, format="ICO", sizes=[(16, 16), (24, 24), (32, 32), (48, 48),
                                            (64, 64), (128, 128), (256, 256)])
    with open(ico_path, "rb") as f:
        b64 = base64.b64encode(f.read()).decode("ascii")
    with open(os.path.join(SRC, "app.ico.b64"), "w", encoding="ascii") as f:
        f.write(b64 + "\n")
    print("app.ico %d bytes -> app.ico.b64 %d chars" % (os.path.getsize(ico_path), len(b64)))
    big.resize((128, 128), Image.LANCZOS).save("/tmp/v042-logos/orbit-o-3d-128.png", "PNG")
    print("orbit-o-3d-128.png saved for the About page / mockup reference")
    # Extension icons (amber Orbit O variant, 3D, no dots).
    os.makedirs(EXT_ICONS, exist_ok=True)
    amber = render_orbit_o(512, charcoal=False)
    for px in (128, 48, 32, 16):
        out = os.path.join(EXT_ICONS, "icon%d.png" % px)
        amber.resize((px, px), Image.LANCZOS).save(out, "PNG")
        print("extension %-12s %d bytes" % (out, os.path.getsize(out)))
    print("RENDER OK")


if __name__ == "__main__":
    main()
