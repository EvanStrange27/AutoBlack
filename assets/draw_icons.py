"""Draw AutoBlack's tray icons and optionally export the pair to Bark's icons directory."""

import argparse
from math import cos, pi, sin
from pathlib import Path

from PIL import Image, ImageDraw


def draw_monitor(lit):
    if lit:
        edge, tile, bezel, screen, glyph = "#BC8338", "#FFF1CC", "#54351C", "#FFD168", "#833C10"
    else:
        edge, tile, bezel, screen, glyph = "#426575", "#12283B", "#62E3D3", "#091622", "#C0FFF0"

    icon = Image.new("RGBA", (512, 512))
    pen = ImageDraw.Draw(icon)
    pen.rounded_rectangle((6, 6, 505, 505), 112, fill=edge)
    pen.rounded_rectangle((14, 14, 497, 497), 104, fill=tile)
    pen.rectangle((241, 358, 270, 418), fill=bezel)
    pen.rounded_rectangle((165, 410, 346, 437), 13, fill=bezel)
    pen.rounded_rectangle((49, 82, 462, 374), 48, fill=bezel)
    pen.rounded_rectangle((75, 108, 436, 348), 25, fill=screen)

    if lit:
        pen.ellipse((210, 182, 302, 274), fill=glyph)
        for ray in range(8):
            angle = ray * pi / 4
            start = (round(256 + 63 * cos(angle)), round(228 + 63 * sin(angle)))
            end = (round(256 + 88 * cos(angle)), round(228 + 88 * sin(angle)))
            pen.line((start, end), fill=glyph, width=17)
            for x, y in (start, end):
                pen.ellipse((x - 8, y - 8, x + 8, y + 8), fill=glyph)
    else:
        pen.ellipse((170, 142, 341, 313), fill=glyph)
        pen.ellipse((222, 119, 366, 264), fill=screen)
    return icon


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bark-icons", type=Path, help="Path to the bark-icon checkout's icons directory")
    args = parser.parse_args()
    assets = Path(__file__).resolve().parent
    sizes = [(n, n) for n in (16, 20, 24, 32, 40, 48, 64, 128, 256)]
    for lit in (False, True):
        icon = draw_monitor(lit)
        icon.save(assets / "display-on.ico" if lit else assets.parent / "AutoBlack.ico", sizes=sizes)
        png = icon.resize((256, 256), Image.Resampling.LANCZOS)
        if not lit:
            png.save(assets / "autoblack.png")
        if args.bark_icons:
            png.save(args.bark_icons / ("autoblack-on.png" if lit else "autoblack.png"))


if __name__ == "__main__":
    main()
