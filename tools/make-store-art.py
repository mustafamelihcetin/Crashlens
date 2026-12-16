"""Draws the Crashlens icon as vector art at any size, and the Microsoft Store images from it.

The family icon (crimson squircle, ivory lens, coral pulse) exists only as a 256 px .ico, too small for 2160 px
box art, so it is redrawn here from the same proportions. Output folder is the first argument.
    python tools/make-store-art.py "<folder>"
"""
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

IVORY = (245, 238, 230)
CORAL = (242, 119, 108)
TOP = (196, 70, 62)      # crimson, lit from the top left
BOTTOM = (98, 24, 24)    # oxblood
LENS = (78, 16, 16)


def squircle_mask(n: int, inset: float = 0.045, exp: float = 3.4) -> Image.Image:
    """A superellipse |x|^p + |y|^p <= 1, the Windows 11 app-icon shape."""
    big = n * 4
    m = Image.new("L", (big, big), 0)
    px = m.load()
    r = big * (0.5 - inset)
    c = big / 2
    for y in range(big):
        dy = abs((y + 0.5 - c) / r)
        if dy > 1:
            continue
        # x extent for this row
        xe = (1 - dy ** exp) ** (1 / exp) * r
        x0, x1 = int(c - xe), int(c + xe)
        for x in range(max(0, x0), min(big, x1 + 1)):
            px[x, y] = 255
    return m.resize((n, n), Image.LANCZOS)


def icon(n: int) -> Image.Image:
    s = n * 4
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    # Background: vertical crimson to oxblood, with a soft light in the top-left.
    bg = Image.new("RGB", (s, s))
    d = ImageDraw.Draw(bg)
    for y in range(s):
        t = y / s
        d.line([(0, y), (s, y)], fill=tuple(int(TOP[i] + (BOTTOM[i] - TOP[i]) * t) for i in range(3)))
    glow = Image.new("L", (s, s), 0)
    ImageDraw.Draw(glow).ellipse([-s * 0.30, -s * 0.35, s * 0.60, s * 0.50], fill=95)
    glow = glow.filter(ImageFilter.GaussianBlur(s * 0.08))
    bg = Image.composite(Image.new("RGB", (s, s), (226, 120, 110)), bg, glow)
    mask = squircle_mask(s)
    img.paste(bg, (0, 0), mask)

    d = ImageDraw.Draw(img)
    cx, cy, r = s * 0.40, s * 0.40, s * 0.222
    ring = s * 0.068
    # Handle first, so the ring sits on top of its end.
    hw = s * 0.095
    x0, y0, x1, y1 = cx + r * 0.72, cy + r * 0.72, s * 0.765, s * 0.765
    d.line([(x0, y0), (x1, y1)], fill=IVORY, width=int(hw))
    for (x, y) in ((x0, y0), (x1, y1)):
        d.ellipse([x - hw / 2, y - hw / 2, x + hw / 2, y + hw / 2], fill=IVORY)
    # Lens: dark glass inside an ivory ring.
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=IVORY)
    ri = r - ring
    d.ellipse([cx - ri, cy - ri, cx + ri, cy + ri], fill=LENS)
    # Pulse line inside the lens.
    pts = [(-0.62, 0.02), (-0.28, 0.02), (-0.10, -0.40), (0.12, 0.42), (0.30, 0.02), (0.62, 0.02)]
    pw = s * 0.045
    path = [(cx + x * ri, cy + y * ri) for x, y in pts]
    d.line(path, fill=CORAL, width=int(pw), joint="curve")
    for x, y in (path[0], path[-1]):
        d.ellipse([x - pw / 2, y - pw / 2, x + pw / 2, y + pw / 2], fill=CORAL)
    return img.resize((n, n), Image.LANCZOS)


def backdrop(w: int, h: int) -> Image.Image:
    """Near-black with a crimson glow behind the icon, like the Kestrel and Dusk store art."""
    base = Image.new("RGB", (w, h), (22, 17, 18))
    glow = Image.new("L", (w, h), 0)
    r = max(w, h) * 0.42
    ImageDraw.Draw(glow).ellipse([w / 2 - r, h / 2 - r, w / 2 + r, h / 2 + r], fill=150)
    glow = glow.filter(ImageFilter.GaussianBlur(max(w, h) * 0.12))
    return Image.composite(Image.new("RGB", (w, h), (92, 30, 28)), base, glow)


def art(w: int, h: int, icon_size: int) -> Image.Image:
    bg = backdrop(w, h).convert("RGBA")
    ic = icon(icon_size)
    shadow = Image.new("RGBA", bg.size, (0, 0, 0, 0))
    sh = Image.new("L", (icon_size, icon_size), 0)
    sh.paste(ic.split()[3])
    shadow.paste((0, 0, 0, 150), ((w - icon_size) // 2, (h - icon_size) // 2 + icon_size // 30), sh)
    shadow = shadow.filter(ImageFilter.GaussianBlur(icon_size * 0.04))
    bg = Image.alpha_composite(bg, shadow)
    bg.alpha_composite(ic, ((w - icon_size) // 2, (h - icon_size) // 2))
    return bg.convert("RGB")


if __name__ == "__main__":
    out = Path(sys.argv[1])
    out.mkdir(parents=True, exist_ok=True)
    if len(sys.argv) > 2:  # in-app PNG: sharp at every size WPF draws it (the .ico's small frames get stretched)
        icon(256).save(sys.argv[2])
    icon(300).save(out / "App tile icon (300x300).png")
    icon(150).save(out / "Logo 150x150.png")
    icon(71).save(out / "Logo 71x71.png")
    art(2160, 2160, 1080).save(out / "Box art 1x1 (2160x2160).png")
    art(1920, 1080, 440).save(out / "Hero 16x9 (1920x1080).png")
    art(1440, 2160, 780).save(out / "Poster 9x16 (1440x2160).png")
    print("ok")
