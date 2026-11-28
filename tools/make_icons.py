"""Draws the CouchPad icon at 4096 px and downsamples to every size needed (sharp, never upscaled).

Run from the repo root:  python tools/make_icons.py
Outputs: wwwroot/icons/*.png, wwwroot/favicon.png, CouchPad.ico
"""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
S = 4096  # master size


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def master(rounded: bool) -> Image.Image:
    top, bottom = (64, 110, 245), (24, 36, 110)
    grad = Image.new("RGB", (1, S))
    for y in range(S):
        grad.putpixel((0, y), lerp(top, bottom, y / (S - 1)))
    bg = grad.resize((S, S))

    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    mask = Image.new("L", (S, S), 0)
    md = ImageDraw.Draw(mask)
    if rounded:
        md.rounded_rectangle([0, 0, S - 1, S - 1], radius=int(S * 0.22), fill=255)
    else:
        md.rectangle([0, 0, S - 1, S - 1], fill=255)
    img.paste(bg, (0, 0), mask)

    d = ImageDraw.Draw(img)
    white = (255, 255, 255, 255)
    soft = (255, 255, 255, 70)

    # Touchpad body
    m = int(S * 0.19)
    pad = [m, int(S * 0.2), S - m, S - int(S * 0.2)]
    stroke = int(S * 0.045)
    d.rounded_rectangle(pad, radius=int(S * 0.09), outline=white, width=stroke)

    # Button row: divider line across, and one down the middle
    split_y = pad[1] + int((pad[3] - pad[1]) * 0.70)
    d.line([pad[0] + stroke // 2, split_y, pad[2] - stroke // 2, split_y], fill=white, width=stroke)
    cx = S // 2
    d.line([cx, split_y, cx, pad[3] - stroke // 2], fill=white, width=stroke)

    # Fingertip touch with a ripple ring
    fx, fy = int(S * 0.60), pad[1] + int((split_y - pad[1]) * 0.50)
    r_ring = int(S * 0.125)
    ring = Image.new("RGBA", (S, S), (0, 0, 0, 0))   # blended, so it doesn't cut a see-through hole
    ImageDraw.Draw(ring).ellipse([fx - r_ring, fy - r_ring, fx + r_ring, fy + r_ring], outline=soft, width=int(S * 0.016))
    img.alpha_composite(ring)
    d = ImageDraw.Draw(img)
    r = int(S * 0.062)
    d.ellipse([fx - r, fy - r, fx + r, fy + r], fill=white)
    return img


def save(img: Image.Image, size: int, path: Path):
    path.parent.mkdir(parents=True, exist_ok=True)
    img.resize((size, size), Image.LANCZOS).save(path, optimize=True)
    print("wrote", path.relative_to(ROOT), size)


def main():
    square = master(rounded=False)   # iOS/Android round the corners themselves
    rounded = master(rounded=True)
    icons = ROOT / "wwwroot" / "icons"
    save(square, 1024, icons / "icon-1024.png")
    save(square, 512, icons / "icon-512.png")
    save(square, 192, icons / "icon-192.png")
    save(square, 180, icons / "apple-touch-icon.png")
    save(rounded, 64, ROOT / "wwwroot" / "favicon.png")

    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    frames = [rounded.resize((s, s), Image.LANCZOS) for s in sizes]
    frames[-1].save(ROOT / "CouchPad.ico", format="ICO", sizes=[(s, s) for s in sizes], append_images=frames[:-1])
    print("wrote CouchPad.ico", sizes)


if __name__ == "__main__":
    main()
