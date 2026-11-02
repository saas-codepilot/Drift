"""Draws the AeroScape icon (a glass tile with a sunrise over layered ridges) and writes a multi-size .ico.
Run: python3 make_icon.py <output folder>. Needs Pillow."""
import sys, math
from PIL import Image, ImageDraw, ImageFilter, ImageChops

S = 1024  # supersampled canvas

def lerp(a, b, t): return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))

def vgrad(size, stops):
    w, h = size
    img = Image.new("RGBA", size)
    px = img.load()
    for y in range(h):
        t = y / (h - 1)
        for i in range(len(stops) - 1):
            if stops[i][0] <= t <= stops[i + 1][0]:
                u = (t - stops[i][0]) / (stops[i + 1][0] - stops[i][0])
                c = lerp(stops[i][1], stops[i + 1][1], u)
                break
        for x in range(w):
            px[x, y] = c
    return img

def rounded_mask(size, r):
    m = Image.new("L", size, 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, size[0] - 1, size[1] - 1], r, fill=255)
    return m

def ridge(size, base, amp, freq, phase, color):
    w, h = size
    layer = Image.new("RGBA", size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    pts = [(0, h)]
    for x in range(0, w + 8, 8):
        y = base + amp * math.sin(x / w * freq * math.pi + phase) + amp * 0.45 * math.sin(x / w * freq * 2.3 * math.pi + phase * 1.7)
        pts.append((x, y))
    pts.append((w, h))
    d.polygon(pts, fill=color)
    return layer

def build():
    sky = vgrad((S, S), [(0.0, (18, 28, 74, 255)), (0.45, (60, 82, 168, 255)), (0.72, (255, 150, 112, 255)), (1.0, (255, 205, 140, 255))])
    # sun glow
    glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    cx, cy = int(S * 0.62), int(S * 0.60)
    for r, a in ((380, 40), (290, 70), (210, 120), (140, 200)):
        gd.ellipse([cx - r, cy - r, cx + r, cy + r], fill=(255, 224, 170, a))
    glow = glow.filter(ImageFilter.GaussianBlur(40))
    sky = Image.alpha_composite(sky, glow)
    d = ImageDraw.Draw(sky)
    d.ellipse([cx - 92, cy - 92, cx + 92, cy + 92], fill=(255, 244, 214, 255))
    for base, amp, fr, ph, col in ((690, 70, 3.0, 0.4, (86, 82, 150, 255)), (770, 78, 2.4, 1.9, (52, 56, 124, 255)), (865, 70, 2.0, 3.1, (26, 32, 84, 255))):
        sky = Image.alpha_composite(sky, ridge((S, S), base, amp, fr, ph, col))
    tile = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    mask = rounded_mask((S, S), 230)
    tile.paste(sky, (0, 0), mask)
    # glass: top gloss lens + rim light
    gloss = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    gd = ImageDraw.Draw(gloss)
    gd.ellipse([-260, -760, S + 260, 430], fill=(255, 255, 255, 62))
    gloss = ImageChops.multiply(gloss, Image.merge("RGBA", (Image.new("L", (S, S), 255),) * 3 + (mask,)))
    tile = Image.alpha_composite(tile, gloss)
    rim = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    rd = ImageDraw.Draw(rim)
    rd.rounded_rectangle([5, 5, S - 6, S - 6], 226, outline=(255, 255, 255, 120), width=10)
    tile = Image.alpha_composite(tile, rim)
    # soft drop shadow under the tile
    out = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    sh = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    sh.paste((0, 0, 0, 120), (0, 0), mask)
    sh = sh.filter(ImageFilter.GaussianBlur(26))
    inner = tile.resize((int(S * 0.9), int(S * 0.9)), Image.LANCZOS)
    shadow_inner = sh.resize(inner.size, Image.LANCZOS)
    off = ((S - inner.width) // 2, (S - inner.height) // 2)
    out.alpha_composite(shadow_inner, (off[0], off[1] + 18))
    out.alpha_composite(inner, off)
    return out

if __name__ == "__main__":
    folder = sys.argv[1]
    img = build()
    img.resize((512, 512), Image.LANCZOS).save(f"{folder}/AeroScape.png")
    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    imgs = [img.resize((s, s), Image.LANCZOS) for s in sizes]
    imgs[-1].save(f"{folder}/AeroScape.ico", format="ICO", sizes=[(s, s) for s in sizes], append_images=imgs[:-1])
    print("ok")
