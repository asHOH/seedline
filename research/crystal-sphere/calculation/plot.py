import itertools
import sys
from functools import lru_cache

from PIL import Image, ImageDraw, ImageFont

from values import anchor, conditional, coverage, dest, slot

S = 2
W, H = 3200, 1400
BG = "#101929"
ink = "#f9f3e4"
text = "#d7e1e9"
mute = "#adc0d0"
rule = "#354459"
gold = "#ffda91"
mono = "calibrib.ttf"
semibold = "seguisb.ttf"
serif = "georgiab.ttf"
chb = "msyhbd.ttc"


def pixel(x):
    return round(x * S)


def point(pt):
    return tuple(map(pixel, pt))


def rgb(s):
    return tuple(bytes.fromhex(s[1:])) if isinstance(s, str) else s


def mix(a, b, t):
    return tuple(round(x + (y - x) * t) for x, y in zip(rgb(a), rgb(b)))


def color(stops, v):
    for (lo, a), (hi, b) in itertools.pairwise(stops):
        if v <= hi:
            return mix(a, b, max(0, (v - lo) / (hi - lo)))
    return rgb(stops[-1][1])


def lum(c):
    return sum(
        ((v / 255 + 0.055) / 1.055) ** 2.4 * w
        for v, w in zip(rgb(c), (0.2126, 0.7152, 0.0722))
    )


def label_color(bg):
    white = (lum("#ffffff") + 0.05) / (lum(bg) + 0.05)
    black = (lum(bg) + 0.05) / (lum("#020814") + 0.05)
    return "#ffffff" if white > black else "#020814"


@lru_cache(None)
def font(name, size):
    return ImageFont.truetype(name, pixel(size))


def line(ps, fill, width=2):
    draw.line([point(p) for p in ps], fill=fill, width=pixel(width), joint="curve")


def rect(box, fill, r=0, edge=None, lw=1):
    draw.rounded_rectangle(point(box), pixel(r), fill, outline=edge, width=pixel(lw))


def circ(x, y, r, fill, edge=None, lw=1):
    draw.ellipse(point((x - r, y - r, x + r, y + r)), fill, edge, pixel(lw))


def polygon(ps, fill):
    draw.polygon([point(p) for p in ps], fill)


def tw(t, f, size):
    return font(f, size).getlength(t) / S


def put(x, y, t, f, size, col=ink, align="l", maxw=None):
    if maxw:
        while tw(t, f, size) > maxw:
            size -= 1
    ft = font(f, size)
    bb = ft.getbbox(t, anchor=align + "s")
    dy = (bb[1] + bb[3]) / 2
    draw.text(
        (pixel(x), round(pixel(y) - dy)), t, font=ft, fill=col, anchor=align + "s"
    )
    return tw(t, f, size)


def star(x, y, s, col):
    polygon(
        [
            (x, y - s),
            (x + 0.24 * s, y - 0.25 * s),
            (x + 0.79 * s, y),
            (x + 0.24 * s, y + 0.25 * s),
            (x, y + s),
            (x - 0.24 * s, y + 0.25 * s),
            (x - 0.79 * s, y),
            (x - 0.24 * s, y - 0.25 * s),
        ],
        col,
    )


def orb(x, y):
    circ(x, y - 4, 23, None, gold, 3)
    star(x + 3, y - 7, 13, gold)
    star(x - 10, y + 1, 5, gold)
    line(
        [(x - 15, y + 14), (x - 21, y + 23), (x + 21, y + 23), (x + 15, y + 14)],
        gold,
        3,
    )


def card_icon(x, y, k):
    c = ["#c4cddb", "#73c7ff", "#ffce75"][k]
    rect((x - 20, y - 26, x + 20, y + 26), None, 5, c, 3.5)
    rect((x - 25, y - 18, x + 25, y - 7), c, 1.7)
    star(x, y + 8, 10, c)


def legend(stops, ticks, title, zh):
    left, right = 2220, 3100
    put(left, 73, title, chb if zh else semibold, 37, text, maxw=right - left)
    low, high = ticks[0][0], ticks[-1][0]
    for x in range(left * S, right * S):
        v = low + (x / S - left) * (high - low) / (right - left)
        draw.line([(x, 119 * S), (x, 147 * S)], fill=color(stops, v))
    for val, label in ticks:
        x = left + (val - low) * (right - left) / (high - low)
        line([(x, 149), (x, 160)], mute, 2)
        put(
            x,
            187,
            label,
            semibold,
            33,
            text,
            "l" if val == low else "r" if val == high else "m",
        )


def chart(data, k, stops, digits, zh, is_anchor):
    n = 10 if is_anchor else 11
    tile = 92.4 if is_anchor else 84
    cx = (564, 1600, 2636)[k]
    top = 419
    label = (("普通", "罕见", "稀有") if zh else ("Common", "Uncommon", "Rare"))[k]
    f = chb if zh else serif
    size = 58 if zh else 59
    length = tw(label, f, size)
    card_icon(cx - length / 2 - 24, 292, k)
    put(cx - length / 2 + 23, 292, label, f, size, ink)
    left = cx - tile * n / 2
    for u in range(n):
        put(left + tile * (u + 0.5), 374, chr(65 + u), semibold, 32, mute, "m")
        put(left - 41, top + tile * (u + 0.5), str(u + 1), semibold, 32, mute, "m")
    for (x, y), v in data.items():
        a = left + x * tile
        b = top + y * tile
        num = 100 * v[k]
        c = color(stops, num)
        rect((a + 1.9, b + 1.9, a + tile - 1.9, b + tile - 1.9), c, 6)
        put(
            a + tile * 0.5,
            b + tile * 0.5,
            f"{num:.{digits}f}",
            mono,
            39 if is_anchor else 37,
            label_color(c),
            "m",
        )


def make(mode, zh):
    global im, draw
    im = Image.new("RGB", (W * S, H * S), BG)
    draw = ImageDraw.Draw(im)
    bf = chb if zh else semibold
    headline = chb if zh else serif
    orb(121, 68)
    kicker = (
        "杀戮尖塔 2     /     水晶球     /     原版 v0.115.0"
        if zh
        else "SLAY THE SPIRE 2      /      CRYSTAL SPHERE      /      VANILLA v0.115.0"
    )
    put(172, 68, kicker, bf, 34, gold)
    if mode == 0:
        name = "cells"
        title = "每格的卡牌奖励概率" if zh else "Card reward chance by cell"
        scale = "开局大占卜，以该格为中心" if zh else "Opening 3×3 centered on the cell"
        stops = [
            (1, "#242752"),
            (2.6, "#385184"),
            (3.6, "#326f94"),
            (4.65, "#36b4b0"),
            (5.65, "#95e0b6"),
            (6.65, "#ffe18a"),
            (7, "#ffce78"),
        ]
        ticks = [(v, f"{v}%") for v in range(1, 8)]
        data, digits = coverage, 2
    elif mode == 2:
        name = "positions"
        title = "卡牌奖励的 2×2 位置概率" if zh else "Card reward chance by 2×2 block"
        scale = "坐标取左上角" if zh else "Coordinates mark the top-left cell"
        stops = [
            (0.7, "#2b315b"),
            (1.0, "#385184"),
            (1.3, "#326f94"),
            (1.6, "#36b4b0"),
            (1.9, "#95e0b6"),
            (2.2, "#ffe18a"),
        ]
        ticks = [(v, f"{v:.1f}%") for v, c in stops]
        data, digits = anchor, 2
    else:
        if mode == 1:
            name = "rarity"
            title = "各格的卡牌稀有度" if zh else "Card rarity by cell"
            scale = (
                "已知该格有卡牌奖励" if zh else "Given a card reward covers the cell"
            )
            data = conditional
        else:
            name = "rarity-by-position"
            title = "各 2×2 位置的卡牌稀有度" if zh else "Card rarity by 2×2 block"
            scale = (
                "已知卡牌奖励的左上角坐标" if zh else "Given the reward’s top-left cell"
            )
            data = slot
        digits = 1
        stops = [
            (31, "#8ad8ff"),
            (32.30, "#4576a6"),
            (100 / 3, "#303e55"),
            (34.35, "#ae704e"),
            (35.5, "#ffdd85"),
        ]
        ticks = [
            (31, "31%"),
            (32, "32%"),
            (100 / 3, "33⅓%"),
            (34.5, "34.5%"),
            (35.5, "35.5%"),
        ]
    put(94, 165, title, headline, 91 if zh else 94, ink, maxw=2010)
    legend(stops, ticks, scale, zh)
    line([(99, 235), (3101, 235)], rule, 2)
    for k in range(3):
        chart(data, k, stops, digits, zh, mode >= 2)
    path = "crystal-sphere-" + name + ("-zh" if zh else "-en") + ".png"
    im = im.resize((W, H), Image.Resampling.LANCZOS)
    im.save(dest / path)
    print(path)


if __name__ == "__main__":
    for lang in ("en", "zh"):
        for mode in range(4):
            if not sys.argv[1:] or (lang + str(mode)) in sys.argv[1:]:
                make(mode, lang == "zh")
