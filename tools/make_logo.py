"""Draws the app's logo: a "C" whose gap is filled by the missing word. Needs Pillow.

Run from the repository root: python tools/make_logo.py
Writes logo.svg, logo.png and app.ico to src/ClozeFlashcards.App/Assets.
"""
import math
from pathlib import Path

from PIL import Image, ImageDraw

OUT = Path("src/ClozeFlashcards.App/Assets")
TOP, BOTTOM = (124, 77, 255), (67, 38, 176)  # Background gradient
WHITE, ORANGE = (255, 255, 255), (255, 138, 51)
# Everything below is in units of a 256 px square.
CORNER, CENTRE, RADIUS, GAP = 56, (122, 128), 66, 42  # GAP: half the opening of the C, in degrees
PIECE = (164, 111, 226, 145)  # The missing word


def draw(size: int, stroke: float) -> Image.Image:
    scale = 8 if size <= 64 else 4
    n = size * scale
    u = n / 256
    gradient = Image.new("RGB", (1, n))
    for y in range(n):
        t = y / (n - 1)
        gradient.putpixel((0, y), tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM)))
    mask = Image.new("L", (n, n))
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, n - 1, n - 1), CORNER * u, fill=255)
    image = Image.new("RGBA", (n, n))
    image.paste(gradient.resize((n, n)), mask=mask)

    d = ImageDraw.Draw(image)
    (cx, cy), outer = CENTRE, RADIUS + stroke / 2
    d.arc([(cx - outer) * u, (cy - outer) * u, (cx + outer) * u, (cy + outer) * u], GAP, 360 - GAP, WHITE, round(stroke * u))
    for angle in (-GAP, GAP):  # Round ends
        x, y = cx + RADIUS * math.cos(math.radians(angle)), cy + RADIUS * math.sin(math.radians(angle))
        d.ellipse([(x - stroke / 2) * u, (y - stroke / 2) * u, (x + stroke / 2) * u, (y + stroke / 2) * u], WHITE)
    d.rounded_rectangle([v * u for v in PIECE], 17 * u, ORANGE)
    return image.resize((size, size), Image.Resampling.LANCZOS)


def svg(stroke: float) -> str:
    (cx, cy), r, a = CENTRE, RADIUS, math.radians(GAP)
    x, dy = cx + r * math.cos(a), r * math.sin(a)
    left, top, right, bottom = PIECE
    return f"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" role="img" aria-label="Cloze Flashcards">
  <defs><linearGradient id="g" x1="0" y1="0" x2="0" y2="1"><stop stop-color="rgb{TOP}"/><stop offset="1" stop-color="rgb{BOTTOM}"/></linearGradient></defs>
  <rect width="256" height="256" rx="{CORNER}" fill="url(#g)"/>
  <path d="M{x:.1f} {cy - dy:.1f}A{r} {r} 0 1 0 {x:.1f} {cy + dy:.1f}" fill="none" stroke="#fff" stroke-width="{stroke}" stroke-linecap="round"/>
  <rect x="{left}" y="{top}" width="{right - left}" height="{bottom - top}" rx="17" fill="rgb{ORANGE}"/>
</svg>
"""


OUT.mkdir(parents=True, exist_ok=True)
(OUT / "logo.svg").write_text(svg(36), encoding="utf-8", newline="\n")
draw(256, 36).save(OUT / "logo.png", optimize=True)
sizes = [256, 64, 48, 40, 32, 24, 20, 16]
icons = [draw(s, 36 if s > 32 else 40) for s in sizes]
icons[0].save(OUT / "app.ico", sizes=[(s, s) for s in sizes], append_images=icons[1:])
