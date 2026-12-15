"""Made the first example floor plans, which the app no longer uses. The originals stay untouched.

    python Tools/FloorPlans/prepare_floorplans.py      (needs Pillow and numpy)

Every coordinate is a pixel of the original image, measured on it. The scale comes from the printed dimensions.
"""
import math
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Tools/FloorPlans/old-placeholders"
BLACK, WHITE = 0, 255

PLANS = {
    "카페": dict(
        source="Assets/2026_07_16, 카페 도면-모형.png", crop=(940, 1090, 2800, 4080), zoom=1, scale=0.0043678,
        # Everything outside these boxes is dimension lines and the sheet frame.
        keep=[(1040, 1197, 1904, 1522), (1040, 1499, 2693, 3769), (1150, 3769, 1420, 3990)],
        walls=[(1040, 1197, 1904, 1219), (1288, 1499, 2693, 1522), (1040, 1197, 1063, 3769), (1882, 1197, 1904, 1522),
               (2670, 1499, 2693, 3769), (1040, 3746, 1177, 3769), (1380, 3746, 1809, 3769), (2013, 3746, 2693, 3769),
               (1288, 1197, 1311, 1234), (1288, 1436, 1311, 1522)],
        erase=[(1064, 1420, 1287, 1522)],                          # a dimension line that looks like an outlined wall
        columns=[(1809, 3565, 2013, 3769)]),
    "미용실": dict(
        source="Assets/2026_07_29, 미용실 도면-모형.jpg", crop=(470, 350, 3030, 2180), zoom=1, scale=0.0051335,
        keep=[(726, 436, 2940, 2088), (535, 1070, 726, 1460)],
        walls=[(726, 436, 2940, 456), (726, 2068, 2940, 2088), (2920, 436, 2940, 2088), (726, 436, 746, 1080),
               (726, 1449, 746, 2088), (1211, 1581, 1766, 1602), (1211, 1581, 1234, 2088), (1923, 1659, 1945, 2088),
               (2099, 1659, 2940, 1680),
               (2760, 436, 2940, 515), (2760, 2010, 2940, 2088)],  # the two corner columns, drawn as crossed boxes
        erase=[(1946, 1640, 2098, 1702)],                          # folding door of the staff room
        doors=[((2099, 1680), (1945, 1680), (0, 1))]),
    "두피 관리실": dict(
        source="Tools/FloorPlans/originals/2025-11-08-모형, 두피 관리실.png", crop=(1780, 800, 3170, 2720), zoom=2, scale=0.0072135,
        keep=[(1923, 867, 3104, 2652), (1815, 2440, 1923, 2600)],
        outside=[[(1900, 840), (2106, 840), (2106, 867), (1923, 1051), (1900, 1051)]],
        walls=[(2110, 867, 3104, 889), (3082, 867, 3104, 2652), (1923, 2631, 3104, 2652),
               (1923, 1055, 1945, 2455), (1923, 2570, 1945, 2652),
               (1923, 1468, 2221, 1482), (1923, 1716, 2221, 1730), (1923, 1964, 2221, 1978),         # treatment spaces
               (2206, 1468, 2221, 1532), (2206, 1653, 2221, 1785), (2206, 1906, 2221, 2033), (2206, 2154, 2221, 2224),
               (1923, 2211, 2439, 2224), (2543, 2211, 2924, 2224),
               (2343, 2211, 2358, 2508), (2343, 2494, 2565, 2508), (2551, 2211, 2565, 2508),         # powder room
               (2895, 2211, 2910, 2652),
               (2779, 867, 2793, 1193), (2920, 1179, 3104, 1193), (2920, 1179, 2934, 1260),          # pantry, supply room
               (2572, 1371, 3104, 1385), (2572, 1371, 2587, 1498), (2572, 1660, 2587, 1785),         # shampoo zone
               (2379, 1771, 3104, 1785), (2379, 1771, 2393, 2060), (2379, 2046, 2566, 2060), (2691, 2046, 2888, 2060), (2861, 1771, 2875, 2060),
               (2991, 2046, 3104, 2060)],
        slanted=[((1934, 1054), (2099, 890), 11)],                 # the slanted shop window was only a thin line
        erase=[(2794, 1160, 2919, 1194), (2921, 1261, 2950, 1370), (2560, 1372, 2625, 1420), (2560, 1720, 2625, 1770),
               (2394, 1786, 2430, 1830), (2394, 2010, 2430, 2045), (2420, 2200, 2545, 2245), (2876, 2030, 2995, 2062),
               (2566, 2040, 2691, 2066)],
        doors=[((2920, 1193), (2793, 1193), (0, 1)), ((2920, 1371), (2920, 1260), (-1, 0))],
        gates=[((2439, 2211), (2543, 2224)), ((2888, 2046), (2991, 2060)),
               ((2566, 2046), (2691, 2060))]),                     # the treatment room had no door at all in the drawing
}


def prepare(name, plan):
    image = Image.open(ROOT / plan["source"]).convert("RGBA")
    paper = Image.new("RGBA", image.size, "white")
    paper.alpha_composite(image)
    gray = paper.convert("L")

    # Clean paper and clear ink: JPEG noise goes to white, faint lines get darker.
    pixels = np.asarray(gray).astype(np.float32)
    pixels = np.clip((pixels - 70) / (225 - 70), 0, 1) * 255
    ink = Image.fromarray((pixels < 128).astype(np.uint8) * 255)
    # Old wall ink is everything that survives a 9 pixel opening. It is replaced by exact rectangles below.
    solid = ink.filter(ImageFilter.MinFilter(9)).filter(ImageFilter.MaxFilter(13))
    pixels[np.asarray(solid) > 0] = WHITE

    inside = Image.new("1", gray.size, 0)
    mask = ImageDraw.Draw(inside)
    for box in plan["keep"]:
        mask.rectangle(box, fill=1)
    for polygon in plan.get("outside", []):
        mask.polygon(polygon, fill=0)
    pixels[~np.asarray(inside)] = WHITE

    zoom, (left, top, right, bottom) = plan["zoom"], plan["crop"]
    result = Image.fromarray(pixels.astype(np.uint8)).crop(plan["crop"])
    result = result.resize(((right - left) * zoom, (bottom - top) * zoom), Image.LANCZOS)
    draw = ImageDraw.Draw(result)

    def at(point):
        return (point[0] - left) * zoom, (point[1] - top) * zoom

    def box(rect, color):
        (x0, y0), (x1, y1) = at(rect[:2]), at((rect[2] + 1, rect[3] + 1))
        draw.rectangle((x0, y0, x1 - 1, y1 - 1), fill=color)

    thin = 2 * zoom
    for rect in plan.get("erase", []):
        box(rect, WHITE)
    for rect in plan["walls"]:
        box(rect, BLACK)
    for start, end, half in plan.get("slanted", []):
        # Cut level at both ends, so it rests against the straight walls without changing their shape.
        draw.polygon([at((start[0] - half, start[1] + 1)), at((start[0] + half, start[1] + 1)), at((end[0] + half, end[1])), at((end[0] - half, end[1]))], fill=BLACK)
    for rect in plan.get("columns", []):
        # The crossed box that marks a column.
        (x0, y0), (x1, y1) = at(rect[:2]), at(rect[2:])
        draw.rectangle((x0, y0, x1, y1), outline=BLACK, fill=WHITE, width=thin)
        draw.line((x0, y1, x1, y0), fill=BLACK, width=thin)
    for hinge, jamb, side in plan.get("doors", []):
        # A leaf that stands open at a right angle and the quarter circle it swings through.
        (hx, hy), (jx, jy) = at(hinge), at(jamb)
        radius = math.hypot(jx - hx, jy - hy)
        draw.line((hx, hy, hx + side[0] * radius, hy + side[1] * radius), fill=BLACK, width=thin)
        arc = [(hx + (jx - hx) * math.cos(a) + side[0] * radius * math.sin(a), hy + (jy - hy) * math.cos(a) + side[1] * radius * math.sin(a))
               for a in np.linspace(0, math.pi / 2, 60)]
        draw.line(arc, fill=BLACK, width=thin)
    for start, end in plan.get("gates", []):
        # A sliding or folding door: two thin lines across the gap.
        (x0, y0), (x1, y1) = at(start), at(end)
        third = (y1 - y0) / 3
        for y in (y0 + third * 0.5, y0 + third * 2.5):
            draw.line((x0, y, x1, y), fill=BLACK, width=zoom)

    OUT.mkdir(parents=True, exist_ok=True)
    path = OUT / f"{name}.png"
    result.save(path, format="PNG", optimize=True)
    print(f"{path.name}: {result.width} x {result.height}, {plan['scale'] / zoom:.7f} m per pixel, {path.stat().st_size // 1024} KB")


if __name__ == "__main__":
    for plan_name, settings in PLANS.items():
        prepare(plan_name, settings)
