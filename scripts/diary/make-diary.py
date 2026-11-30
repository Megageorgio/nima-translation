"""Renders the translated diary spread for every pack that has languages/<code>/images/diary.json.

Usage: python -X utf8 scripts/diary/make-diary.py --assets <dir> [codes...]

<dir> must contain three textures exported from the game (not stored in this repository):
  DiaryPages.png        day diary spread, 2048x1152 (English)
  DiaryPages_Night.png  night diary spread, 2048x1152 (English)
  BlankDiary.png        empty diary page texture (Japanese release), 2048x1152
The English writing is removed, the paper is restored from the blank page, then the
translated text, captions and the scribbled warning are drawn with the pack's fonts.
Writes languages/<code>/images/DiaryPages.png and DiaryPages_Night.png.
"""
import argparse
import json
from pathlib import Path
from random import Random

import numpy as np
from fontTools.ttLib import TTFont
from PIL import Image, ImageDraw, ImageFont
from scipy import ndimage as ndi

ROOT = Path(__file__).resolve().parents[2]
FONTS = ROOT / "fonts"
CROP = (457, 155, 1496, 902)  # sprite textureRect in top-down PNG pixels
W, H = 1039, 747
DUMP = None  # set from --assets

# per script: body/caption font, warning font
STYLE = {
    "latin": ("Neucha/Neucha.ttf", "Montserrat/Montserrat-Medium.ttf"),
    "cyrillic": ("Neucha/Neucha.ttf", "Montserrat/Montserrat-Medium.ttf"),
    "ja": ("Yomogi/Yomogi-Regular.ttf", "Yomogi/Yomogi-Regular.ttf"),
    "zh": ("LongCang/LongCang-Regular.ttf", "LongCang/LongCang-Regular.ttf"),
    "ko": ("Gaegu/Gaegu-Regular.ttf", "Gaegu/Gaegu-Bold.ttf"),
}
CJK = {"ja", "zh", "ko"}
# warning strokes per script: (length, spread); dense characters need shorter strokes
STROKE = {"ja": (0.8, 1.0), "zh": (0.5, 0.6), "ko": (0.7, 0.8)}
CYRILLIC = {"ru", "uk", "be", "bg", "sr", "mk"}
# body text blocks: x, max width, max lines; baseline of line n = 65 + n * 26.05
BODY = [("left", 38, 444, 11), ("right", 530, 444, 18)]
# captions: key, x, baseline y, preferred size, max width
CAPTIONS = [("brocs", 172, 392, 15, 108), ("thx", 356, 394, 17, 34),
            ("sorry", 31, 660, 20, 258), ("teardrop", 818, 535, 17, 118)]
# warning: six boxes in reading order (left/right page, three rows)
WARN_BOXES = [(48, 44, 493, 192), (495, 57, 995, 192), (56, 242, 495, 365),
              (505, 241, 974, 365), (95, 437, 506, 659), (549, 413, 913, 634)]
NO_LINE_START = set("、。，．・：；？！）」』】〉》”’…ー々ぁぃぅぇぉっゃゅょァィゥェォッャュョ,.!?)")


def read(path):
    with Image.open(path) as image:
        return image.convert("RGBA")


def regions(rectangles):
    result = np.zeros((H, W), dtype=bool)
    for x0, y0, x1, y1 in rectangles:
        result[y0:y1, x0:x1] = True
    return result


def masks(day, nighttime):
    r, g, b, a = day.transpose(2, 0, 1)
    # The broad upper blocks contain just writing. The lower bounds exclude the
    # drawings, stickers, book binding and undrawn page margins as far as possible.
    body = regions([(31, 42, 500, 329), (521, 42, 1009, 506)])
    notes = regions([(171, 378, 293, 404), (362, 382, 408, 398),
                     (28, 641, 293, 666), (815, 517, 978, 541)])
    text = ndi.binary_dilation(body & (g < 123), iterations=2, mask=body & (g < 220))
    # captions sit on speech bubbles: take the whole faint pen fringe off, not just the core
    text |= ndi.binary_dilation(notes & (g < 150), iterations=4, mask=notes & (g < 238))
    text |= regions([(897, 517, 982, 541)])  # leftover tail of the English caption, no drawings here
    scratch_area = regions([(42, 30, 980, 221), (40, 210, 986, 391),
                            (100, 400, 515, 672), (526, 405, 907, 699)])
    scratch_area &= ~regions([(18, 666, 111, 729), (111, 672, 155, 729),
                              (870, 682, 995, 733)])
    # Heavy warning is warmer than the green printed ink and doodles. Use a
    # hysteresis mask so that thin fringes and antialiasing come off too.
    nr, ng = nighttime[:, :, 0], nighttime[:, :, 1]
    warm_stroke = (g < 78) & (g < r + 3) & (r < 115) & (ng < 46)
    scratch = ndi.binary_dilation(warm_stroke & scratch_area, iterations=3,
                                  mask=scratch_area & ((g < r + 35) | (ng < 72)))
    return (text | scratch) & (a == 255)


def registered_blank():
    raw = np.asarray(read(DUMP / "BlankDiary.png").crop(CROP), dtype=float)
    # The scanned page art in the two releases lines up within a few pixels;
    # opposite corrections on the left/right keep the dotted rules registered.
    xy = np.indices((H, W), dtype=float)
    xy[0] -= 1
    xy[1] -= np.interp(xy[1], [0, 350, 680, 1038], [-2, -1, 1, 2])
    return np.stack([ndi.map_coordinates(raw[:, :, c], xy, order=1) for c in range(4)], -1)


def make_donor(blank, original, erase):
    r, g, b, a = original.transpose(2, 0, 1)
    br, bg, bb, ba = blank.transpose(2, 0, 1)
    bright = (br + bg + bb) / 3
    blue = np.clip((bb - br - 12) / 82, 0, 1)
    # Learn the original texture's paper color separately for day and night;
    # pull the cyan from intact printed dots in that same texture.
    on_paper = (blue < .09) & (bright > 158) & (ba == 255) & (a == 255) & ~erase
    floor = np.quantile(g[on_paper], .25)
    on_paper &= g > max(floor - 3, 1)
    coords = np.clip(bright, 145, 230)
    terms = np.stack([np.ones_like(coords), (coords - 193) / 36], -1)
    coeff = np.linalg.lstsq(terms[on_paper][::13], original[on_paper, :3][::13], rcond=None)[0]
    paper = terms @ coeff
    # Locally match the paper's residual shading to the nearest intact paper,
    # without copying compression blocks/noise across the page.
    weight = ndi.gaussian_filter(on_paper.astype(float), 17)
    for c in range(3):
        residual = np.where(on_paper, original[:, :, c] - paper[:, :, c], 0)
        correction = ndi.gaussian_filter(residual, 17) / np.maximum(weight, .05)
        paper[:, :, c] += np.clip(correction, -13, 13)
    ref_dots = (blue > .48) & (a == 255) & ~erase & (g > r + 22) & (r < np.median(r[on_paper]) * .72)
    dot_rgb = np.median(original[ref_dots, :3], axis=0)
    mix = np.clip((blue - .12) * 1.38, 0, .97)[:, :, None]
    paper = paper * (1 - mix) + dot_rgb * mix

    # Carry through the original blank art only where the English spread also
    # has a drawing, and there are matching intact strokes near the overlap.
    figures = regions([(96, 405, 437, 585), (307, 606, 473, 659), (863, 544, 944, 615)])
    has_ink = (g > r + 3) & (g < np.median(g[on_paper]) * .58) & ~erase
    original_drawings = ndi.binary_dilation(has_ink, iterations=7)
    strength = np.clip((153 - bright) / 100, 0, .85) * figures * original_drawings * (blue < .30)
    ink = np.median(original[figures & has_ink, :3], axis=0)
    return np.clip(paper * (1 - strength[:, :, None]) + ink * strength[:, :, None], 0, 255)




FALLBACK = FONTS / "Pangolin" / "Pangolin-Regular.ttf"  # for glyphs missing in the body font (e.g. ã in Neucha)
_cmaps = {}


def cmap_of(path):
    key = str(path)
    if key not in _cmaps:
        _cmaps[key] = set(TTFont(key, fontNumber=0).getBestCmap())
    return _cmaps[key]


class Glyphs:
    """Body font that borrows missing glyphs from FALLBACK."""

    def __init__(self, path, size):
        self.main = ImageFont.truetype(str(path), size)
        self.has = cmap_of(path)
        self.alt = ImageFont.truetype(str(FALLBACK), size)
        self.alt_has = cmap_of(FALLBACK)

    def runs(self, text):
        out = []
        for c in text:
            f = self.alt if (ord(c) not in self.has and ord(c) in self.alt_has) else self.main
            if out and out[-1][0] is f:
                out[-1][1] += c
            else:
                out.append([f, c])
        return out

    def getlength(self, text):
        return sum(f.getlength(t) for f, t in self.runs(text))

    def draw(self, draw, xy, text, **kw):
        x, y = xy
        for f, t in self.runs(text):
            draw.text((x, y), t, font=f, **kw)
            x += f.getlength(t)


def script_of(code):
    p = code.split("-")[0]
    if p in CJK:
        return p
    return "cyrillic" if p in CYRILLIC else "latin"


def tokens(text, cjk):
    """(token, start, end, space_before) with offsets into text."""
    out = []
    if cjk:
        i = 0
        while i < len(text):
            c = text[i]
            if c == " ":
                i += 1
                continue
            j = i + 1
            # Korean wraps between words; Latin runs inside CJK text stay together
            if c.isascii() and c.isalnum() or "\uac00" <= c <= "\ud7a3":
                while j < len(text) and text[j] != " " and (text[j].isascii() and text[j].isalnum() or "\uac00" <= text[j] <= "\ud7a3"):
                    j += 1
            while j < len(text) and text[j] in NO_LINE_START:
                j += 1
            out.append((text[i:j], i, j, i > 0 and text[i - 1] == " "))
            i = j
    else:
        i = 0
        for word in text.split(" "):
            if word:
                out.append((word, i, i + len(word), bool(out)))
            i += len(word) + 1
    return out


def layout(text, font, max_width, cjk):
    lines = [[]]  # list of (token, start, end, x)
    x = 0.0
    space = font.getlength(" ")
    for tok, s, e, sp in tokens(text, cjk):
        gap = space if (sp and lines[-1]) else 0.0
        w = font.getlength(tok)
        if lines[-1] and x + gap + w > max_width:
            lines.append([])
            x, gap = 0.0, 0.0
        lines[-1].append((tok, s, e, x + gap))
        x += gap + w
    return lines


def draw_body(draw, text, x0, max_width, max_lines, font_path, cjk, strike):
    for size in range(23, 13, -1):
        f = Glyphs(font_path, size)
        lines = layout(text, f, max_width, cjk)
        if len(lines) <= max_lines:
            break
    assert len(lines) <= max_lines, f"text does not fit: {text[:40]}"
    ranges = [(text.index(s), text.index(s) + len(s)) for s in strike if s in text]
    for n, line in enumerate(lines):
        y = 65 + round(n * 26.05)
        for tok, s, e, x in line:
            f.draw(draw, (x0 + x, y), tok, fill=230, anchor="ls")
        for a, b in ranges:
            parts = [(x0 + x + f.getlength(tok[:max(a - s, 0)]), x0 + x + f.getlength(tok[:min(b, e) - s]))
                     for tok, s, e, x in line if s < b and e > a]
            if parts:
                draw.line((parts[0][0], y - 7, parts[-1][1], y - 9), fill=220, width=max(1, size // 14))


def draw_caption(draw, text, x, y, size, max_width, font_path):
    for s in range(size, 8, -1):
        f = Glyphs(font_path, s)
        if f.getlength(text) <= max_width:
            break
    f.draw(draw, (x, y), text, fill=230, anchor="ls")


def heavy_font(path, size):
    """Warning font at its boldest weight (variable fonts are set to their max wght)."""
    f = ImageFont.truetype(str(path), size)
    try:
        axes = f.get_variation_axes()
        f.set_variation_by_axes([a["maximum"] for a in axes])
    except Exception:
        pass
    return f


def warning_layer(segments, font_path, seed):
    """Big frantic marker letters: a font silhouette hatched with jittery pen strokes."""
    S = 2
    rnd = Random(seed)
    layer = Image.new("L", (W * S, H * S))
    for text, (l, t, r, b) in zip(segments, WARN_BOXES):
        bw, bh = (r - l) * S, (b - t) * S
        # largest size that fits the box (height first, width must not overflow)
        size, stroke = 10, 2
        for try_size in range(20, 600, 4):
            f = heavy_font(font_path, try_size)
            x0, y0, x1, y1 = f.getbbox(text, stroke_width=max(2, try_size // 45))
            if y1 - y0 > bh or x1 - x0 > bw:
                break
            size, stroke = try_size, max(2, try_size // 45)
        font = heavy_font(font_path, size)
        box = font.getbbox(text, stroke_width=stroke)
        gw, gh = box[2] - box[0] + 4, box[3] - box[1] + 4
        glyph = Image.new("L", (gw, gh))
        ImageDraw.Draw(glyph).text((2 - box[0], 2 - box[1]), text, font=font, fill=255,
                                   stroke_width=stroke, stroke_fill=255)
        mask = np.asarray(glyph) > 110
        if not mask.any():
            continue
        tmp = Image.new("L", (gw, gh))
        td = ImageDraw.Draw(tmp)
        # hatching: dense parallel wavy strokes in two directions, clipped by the silhouette
        diag = gw + gh
        for pas in range(2):
            ang = rnd.uniform(1.0, 1.3) if pas == 0 else rnd.uniform(1.0, 1.3) - rnd.uniform(0.35, 0.6)
            dx, dy = np.cos(ang), np.sin(ang)
            step = max(3, round(size / (40 if pas == 0 else 26)))
            jitter = rnd.uniform(0.55, 1.5)
            i = -diag
            while i < diag:
                i += max(2, round(step * rnd.uniform(0.5, 1.7)))
                a2 = ang + rnd.uniform(-0.1, 0.1)
                dxl, dyl = np.cos(a2), np.sin(a2)
                px, py = -dy * i + gw / 2, dx * i + gh / 2
                pts = []
                phase, freq, amp = rnd.uniform(0, 6), rnd.uniform(0.01, 0.045), rnd.uniform(2.0, 7.0)
                for j in range(-diag // 2, diag // 2, 9):
                    n = np.sin(j * freq + phase) * amp
                    pts.append((px + dxl * j - dyl * n + rnd.uniform(-1.6, 1.6),
                                py + dyl * j + dxl * n + rnd.uniform(-1.6, 1.6)))
                td.line(pts, fill=rnd.randrange(200, 256), width=rnd.choice((2, 3, 3, 4)), joint="curve")
        # a few passes along the outline so the edges look traced, not cut out
        edge = ndi.binary_dilation(mask, iterations=2) & ~ndi.binary_erosion(mask, iterations=2)
        hatch = np.asarray(tmp, dtype=float)
        hatch = np.where(edge, np.maximum(hatch, rnd.randrange(200, 250)), hatch)
        scribble = np.where(mask | edge, hatch, 0)
        # uneven ink: slow random field, so the marker skips here and there
        cell = max(4, size // 14)
        field = ndi.gaussian_filter(np.array([[rnd.random() for _ in range(gw // cell + 2)]
                                              for _ in range(gh // cell + 2)]), 1.1)
        field = np.kron(field, np.ones((cell, cell)))[:gh, :gw]
        scribble *= np.clip((field - 0.12) * 2.9, 0.62, 1.0)
        scribble = np.minimum(scribble * 1.35, 255)
        ox = l * S + max(0, (bw - gw) // 2)
        oy = t * S + max(0, (bh - gh) // 2) + rnd.randint(-6, 6)
        patch = np.maximum(np.asarray(layer.crop((ox, oy, ox + gw, oy + gh))),
                           np.clip(scribble, 0, 255).astype(np.uint8))
        layer.paste(Image.fromarray(patch), (ox, oy))
    layer = layer.resize((W, H), Image.Resampling.LANCZOS)
    return np.asarray(layer, dtype=float)[:, :, None] / 255


DENSITY = 24      # pen passes per unit of letter line
THICKNESS = 0.14  # half-width of a scrawled line, in letter units


def scribble_layer(segments, font_path, seed, stroke=(1.0, 1.0)):
    """Warning words as in the original: thin pen strokes laid along each letter's centre line,
    many passes, overshooting the ends."""
    from skimage.morphology import skeletonize
    long, wide = stroke  # stroke length and spread, relative to Latin capitals
    S = 2
    rnd = Random(seed)
    nrnd = np.random.default_rng(seed)
    layer = Image.new('L', (W * S, H * S))
    for text, (l, t, r, b) in zip(segments, WARN_BOXES):
        bw, bh = (r - l) * S, (b - t) * S
        font = ImageFont.truetype(str(font_path), 200)
        box = font.getbbox(text)
        tw, th = box[2] - box[0] + 8, box[3] - box[1] + 8
        glyph = Image.new('L', (tw, th))
        ImageDraw.Draw(glyph).text((4 - box[0], 4 - box[1]), text, font=font, fill=255)
        k = min(bw / tw, bh / th)
        sx, sy = min(bw / tw, k * 1.4), min(bh / th, k * 1.6)
        gw, gh = max(8, int(tw * sx)), max(8, int(th * sy))
        mask = np.asarray(glyph.resize((gw, gh), Image.Resampling.BILINEAR)) > 110
        if not mask.any():
            continue
        sk = skeletonize(mask)
        ys, xs = np.nonzero(sk)
        if len(ys) < 5:
            continue
        unit = gh / 4.0
        pad = int(unit * 0.5)
        tmp = Image.new('L', (gw + 2 * pad, gh + 2 * pad))
        td = ImageDraw.Draw(tmp)
        dt = ndi.distance_transform_edt(mask)
        rad = max(5, int(unit * 0.18))
        n = int(DENSITY * len(ys) / (unit * 0.7))
        for _ in range(n):
            i = nrnd.integers(len(ys))
            cy, cx = ys[i], xs[i]
            near = (abs(ys - cy) <= rad) & (abs(xs - cx) <= rad)
            yy, xx = ys[near], xs[near]
            if len(yy) < 4:
                continue
            w, v = np.linalg.eigh(np.cov(np.vstack([xx, yy])))
            ang = np.arctan2(v[1, 1], v[0, 1]) + rnd.gauss(0, 0.06)
            length = unit * rnd.uniform(0.6, 1.9) * long
            dx, dy = np.cos(ang), np.sin(ang)
            off = rnd.gauss(0, 0.5) * max(dt[cy, cx], unit * THICKNESS * wide)
            ox, oy = -dy * off, dx * off
            bend = rnd.gauss(0, 0.025)
            pts = []
            for u in np.linspace(-0.5, 0.5, 7):
                k = bend * length * (1 - 4 * u * u)
                pts.append((cx + pad + ox + dx * length * u - dy * k + rnd.uniform(-1.0, 1.0),
                            cy + pad + oy + dy * length * u + dx * k + rnd.uniform(-1.0, 1.0)))
            td.line(pts, fill=rnd.randrange(190, 256), width=rnd.choice((3, 3, 4, 5)), joint='curve')
        ink = np.asarray(tmp, dtype=np.uint8)
        ox = l * S + (bw - gw) // 2 - pad
        oy = t * S + (bh - gh) // 2 - pad + rnd.randint(-6, 6)
        ph, pw = ink.shape
        x0, y0 = max(0, ox), max(0, oy)
        x1, y1 = min(W * S, ox + pw), min(H * S, oy + ph)
        cur = np.asarray(layer.crop((x0, y0, x1, y1)))
        layer.paste(Image.fromarray(np.maximum(cur, ink[y0 - oy:y1 - oy, x0 - ox:x1 - ox])), (x0, y0))
    layer = layer.resize((W, H), Image.Resampling.LANCZOS)
    return np.asarray(layer, dtype=float)[:, :, None] / 255


def lettering(code, d):
    sc = script_of(code)
    body_font, warn_font = (FONTS / p for p in STYLE[sc])
    cjk = sc in CJK
    marks = Image.new("L", (W, H))
    draw = ImageDraw.Draw(marks)
    strike = d.get("strikethrough", [])
    for key, x, width, max_lines in BODY:
        draw_body(draw, d[key], x, width, max_lines, body_font, cjk, strike)
    for key, x, y, size, width in CAPTIONS:
        draw_caption(draw, d["captions"][key], x, y, size, width, body_font)
    writing = np.asarray(marks, dtype=float)[:, :, None] / 255
    return writing, scribble_layer(d["warning"], warn_font, seed=sum(map(ord, code)), stroke=STROKE.get(sc, (1.0, 1.0)))


def render(code, d, out_dir):
    variants = [("DiaryPages", "DiaryPages.png", (30, 62, 36), (14, 24, 15)),
                ("DiaryPages_Night", "DiaryPages_Night.png", (16, 32, 38), (12, 20, 25))]
    sources = [read(DUMP / src) for _, src, _, _ in variants]
    day, night = [np.asarray(image.crop(CROP), dtype=float) for image in sources]
    erase = masks(day, night)
    blank = registered_blank()
    writing, warning = lettering(code, d)
    out_dir.mkdir(parents=True, exist_ok=True)
    for (name, _, ink, heavy), source, original in zip(variants, sources, (day, night)):
        assert source.size == (2048, 1152)
        result = original.copy()
        result[erase, :3] = make_donor(blank, original, erase)[erase]
        for alpha, pigment in [(writing, ink), (warning, heavy)]:
            blend = alpha * (original[:, :, 3:] == 255)
            result[:, :, :3] = result[:, :, :3] * (1 - blend) + np.asarray(pigment) * blend
        source.paste(Image.fromarray(np.rint(result).astype(np.uint8)), CROP[:2])
        source.save(out_dir / f"{name}.png", optimize=True)
        print(f"  {code}: {out_dir / (name + '.png')}")


def main():
    global DUMP
    ap = argparse.ArgumentParser()
    ap.add_argument("--assets", required=True, type=Path)
    ap.add_argument("codes", nargs="*")
    a = ap.parse_args()
    DUMP = a.assets
    for n in ("DiaryPages.png", "DiaryPages_Night.png", "BlankDiary.png"):
        if not (DUMP / n).exists():
            raise SystemExit(f"missing {DUMP / n}")
    packs = sorted(p.parent.parent for p in (ROOT / "languages").glob("*/images/diary.json"))
    for pack in packs:
        if a.codes and pack.name not in a.codes:
            continue
        d = json.loads((pack / "images" / "diary.json").read_text(encoding="utf-8"))
        render(pack.name, d, pack / "images")


if __name__ == "__main__":
    main()
