# /// script
# requires-python = "==3.12.*"
# dependencies = ["rembg[cpu]", "pillow", "numpy", "scipy"]
# ///
"""Cut the board standees out of their source art: uv run tools/standees.py

Writes board/standees/<name>.webp. Each standee is a die-cut figure: the illustration, a cream cardboard border and an ink line are baked
into the color. Outside them the board prints a band in the owner's color and an outer ink line, so alpha has
three levels: 255 is the printed art, BAND_ALPHA the color band, LINE_ALPHA the outer ink line, 0 outside.
The bottom edge of the picture is the card's foot: a cardboard tab under the figure that the base's clip holds. The heroes come from the key art in tools/standee-art/. The bandits are
dedicated full-body illustrations in tools/standee-art/, generated in the key-art style."""
from pathlib import Path
import numpy as np
from PIL import Image
from rembg import new_session, remove
from scipy import ndimage as ndi

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / 'board/standees'
# name: (source image, crop box or None for the whole image, background-removal model)
KEY_ART = ROOT / 'tools/standee-art/key-art.png'
SOURCES = {
    'thessa': (KEY_ART, (330, 90, 1080, 929), 'isnet-general-use'),
    'evadne': (KEY_ART, (40, 40, 640, 740), 'isnet-general-use'),
    'guard': (ROOT / 'tools/standee-art/guard.png', None, 'birefnet-general-lite'),
    'slinger': (ROOT / 'tools/standee-art/slinger.png', None, 'birefnet-general-lite'),
}
HEIGHT, BORDER, INK, BAND, LINE, PAD, TAB = 640, 11, 9, 22, 10, 1, 6
BAND_ALPHA, LINE_ALPHA = 160, 80
CARD = np.array([201, 181, 148], np.uint8)

def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for name, (path, box, model) in SOURCES.items():
        im = Image.open(path).convert('RGB')
        if box: im = im.crop(box)
        mask = np.asarray(remove(im, session=new_session(model)))[..., 3] > 128
        labels, n = ndi.label(mask)
        if n > 1: mask = labels == 1 + np.argmax(ndi.sum(mask, labels, range(1, n + 1)))      # keep the figure, drop stray bits
        mask = ndi.binary_closing(mask, iterations=2) | mask
        ys, xs = np.where(mask); y0, y1, x0, x1 = ys.min(), ys.max() + 1, xs.min(), xs.max() + 1
        rgb = Image.fromarray(np.asarray(im)[y0:y1, x0:x1]); m = Image.fromarray((mask[y0:y1, x0:x1] * 255).astype(np.uint8))
        w = round(rgb.width * HEIGHT / rgb.height)
        rgb = np.asarray(rgb.resize((w, HEIGHT), Image.LANCZOS)); m = np.asarray(m.resize((w, HEIGHT), Image.LANCZOS)) > 127
        edge = PAD + BORDER + INK + BAND + LINE
        # The card stands on whatever touches the ground: put that at the horizontal center and add a
        # cardboard tab below it that goes into the base's clip.
        ground = int(np.where(m[-HEIGHT // 10:].any(0))[0].mean()); foot = round(ground + .4 * (np.where(m.any(0))[0].mean() - ground))   # part of the way to the middle, so leaping poses do not hang far over the next hex
        half = max(foot, w - foot)
        left, right = edge + half - foot, edge + half - (w - foot)
        art = np.pad(m, ((edge, edge + TAB), (left, right))); rgb = np.pad(rgb, ((edge, edge + TAB), (left, right), (0, 0)))
        cx = art.shape[1] // 2; tab = np.zeros_like(art); lo, hi = sorted((cx, cx + ground - foot)); tab[HEIGHT + edge - 24:HEIGHT + edge + TAB, lo - 70:hi + 70] = True
        dist = ndi.distance_transform_edt(~(art | tab))
        step = lambda r: np.clip(dist - r, 0, 1)                                                     # one-pixel ramp past radius r
        r1 = BORDER + INK; r2 = r1 + BAND; r3 = r2 + LINE
        alpha = (255 - (255 - BAND_ALPHA) * step(r1) - (BAND_ALPHA - LINE_ALPHA) * step(r2) - LINE_ALPHA * step(r3)).astype(np.uint8)
        edge_rgb = np.where((dist <= BORDER)[..., None], np.array([255, 244, 210], np.uint8), np.array([23, 22, 47], np.uint8))
        rgb = np.where(art[..., None], rgb, edge_rgb)
        rgb = np.where((tab & ~art)[..., None], CARD, rgb)
        out = Image.fromarray(np.dstack([rgb, alpha]))
        # Lossy colour and lossless alpha: the alpha's levels are what the board's shaders cut the card by.
        out.save(OUT / f'{name}.webp', quality=90, alpha_quality=100, method=6)
        print(name, out.size, f'{(OUT / f"{name}.webp").stat().st_size // 1024} kB')

main()
