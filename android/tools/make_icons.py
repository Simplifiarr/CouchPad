"""App icon and TV banner from CouchPad's 1024 px icon (downsampled only, never upscaled)."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT.parent / "wwwroot" / "icons" / "icon-1024.png"
OUT = ROOT / "app" / "res" / "drawable-xhdpi"

icon = Image.open(SRC).convert("RGBA")
icon.resize((192, 192), Image.LANCZOS).save(OUT / "icon.png")

# Banner: 320x180 is xhdpi; draw at 4x and downsample so the text is crisp.
k = 4
W, H = 320 * k, 180 * k
b = Image.new("RGBA", (W, H))
top, bottom = (64, 110, 245), (24, 36, 110)
d = ImageDraw.Draw(b)
for y in range(H):
    t = y / (H - 1)
    d.line([0, y, W, y], fill=tuple(round(top[i] + (bottom[i] - top[i]) * t) for i in range(3)))
s = int(H * 0.62)
b.alpha_composite(icon.resize((s, s), Image.LANCZOS), (int(W * 0.06), (H - s) // 2))
font = ImageFont.truetype("C:/Windows/Fonts/segoeuib.ttf", int(H * 0.2))
d.text((int(W * 0.06) + s + int(W * 0.03), H // 2), "CouchPad", font=font, fill="white", anchor="lm")
b.resize((320, 180), Image.LANCZOS).save(OUT / "banner.png")
print("icons written")
