# /// script
# requires-python = ">=3.11"
# dependencies = ["pillow"]
# ///
"""Cut takes from tools/video/capture.py into one 60 fps 1920×1080 video: uv run tools/video/assemble.py OUT.mp4 SEGMENT...

A segment is TAKE:FIRST:LAST, the frames FIRST to LAST of a take, both included, TAKE+TAKE:FIRST:LAST, the same frames
of two takes side by side, each under its player's name, or title:FRAMES, the game's title card for that many frames.
A ~ in front crossfades it from the segment before. @X,Y,ZOOM after it frames the part of the screen centered at X,Y
(shares of its width and height) at ZOOM times, and @X,Y,ZOOM>X,Y,ZOOM eases from one framing to the other over the
segment. #TEXT at the end puts TEXT over the segment as a caption, which fades in and out. tools/video/README.md has the
workflow and a cut list."""
import argparse
import json
import shutil
import subprocess
from concurrent.futures import ProcessPoolExecutor
from functools import cache
from pathlib import Path

from PIL import Image, ImageDraw, ImageEnhance, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parent.parent.parent
OUT_W, OUT_H = 1920, 1080
ART = ROOT / 'WebClient' / 'wwwroot' / 'art'
FONTS = ROOT / 'WebClient' / 'wwwroot' / 'fonts'
WHOLE = (0.5, 0.5, 1.0)

# The comic print's tokens (WebClient/wwwroot/app.css, docs/design/ui-style-guide.md).
INK = (0x17, 0x16, 0x2f)
MARBLE = (0xff, 0xf0, 0xc9)
HERO = {'thessa': (0x31, 0x56, 0xc8), 'evadne': (0xc4, 0x3b, 0xc4)}

# Side by side: two 16:9 panels with an ink divider between them, centered on the screen.
DIVIDER = 16
PANEL_W = (OUT_W - DIVIDER) // 2
PANEL_H = round(PANEL_W * 9 / 16)
PANEL_TOP = (OUT_H - PANEL_H) // 2

# A printed box's ink outline and the offset of its hard shadow, in pixels of the video.
OUTLINE = 4
SHADOW = 6

# Where a caption's middle stands, as a share of the height: above the battle's hand, which fills the bottom tenth.
CAPTION_Y = 0.78

# Frames a caption takes to fade in, and to fade out.
CAPTION_FADE = 15


def title_card(path):
    """The splash art with the wordmark over its starburst, at the video's size."""
    card = Image.open(ART / 'splash.webp').convert('RGB').resize((OUT_W, OUT_H), Image.LANCZOS).convert('RGBA')
    mark = Image.open(ART / 'wordmark.webp').convert('RGBA')
    width = round(OUT_W * 0.46)
    mark = mark.resize((width, round(mark.height * width / mark.width)), Image.LANCZOS)
    card.alpha_composite(mark, ((OUT_W - mark.width) // 2, round(OUT_H * 0.42 - mark.height / 2)))
    card.convert('RGB').save(path)


def parse_view(text):
    x, y, zoom = (float(v) for v in text.split(','))
    if zoom < 1 or not (0 <= x <= 1 and 0 <= y <= 1):
        raise ValueError(text)
    return x, y, zoom


def framed(path, view, size=(OUT_W, OUT_H)):
    """A picture at the given size, framed on the part of it a view names."""
    im = Image.open(path)
    x, y, zoom = view
    w, h = im.width / zoom, im.height / zoom
    left = min(max(x * im.width - w / 2, 0), im.width - w)
    top = min(max(y * im.height - h / 2, 0), im.height - h)
    return im.convert('RGB').resize(size, Image.LANCZOS, box=(left, top, left + w, top + h))


def slab(text, font, fill, back, tilt, pad, stroke=0):
    """A printed box with text in it: an ink outline, a hard see-through ink shadow down and to the right, tilted by
    tilt degrees. RGBA, with room around it for the shadow and the tilt."""
    box = ImageDraw.Draw(Image.new('L', (1, 1))).textbbox((0, 0), text, font=font, stroke_width=stroke)
    w, h = box[2] - box[0] + 2 * pad[0], box[3] - box[1] + 2 * pad[1]
    m = SHADOW + OUTLINE + 4
    im = Image.new('RGBA', (w + 2 * m, h + 2 * m), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle((m + SHADOW, m + SHADOW, m + w + SHADOW, m + h + SHADOW), 5, fill=(*INK, 140))
    d.rounded_rectangle((m, m, m + w, m + h), 5, fill=back, outline=INK, width=OUTLINE)
    d.text((m + pad[0] - box[0], m + pad[1] - box[1]), text, font=font, fill=fill, stroke_width=stroke, stroke_fill=INK)
    return im.rotate(tilt, Image.BICUBIC, expand=True)


@cache
def caption_art(text):
    """A caption in the comic print, as the Sea Chart's flare: ink sentence lettering in a marble caption box."""
    font = ImageFont.truetype(str(FONTS / 'barlow-semi-condensed-700.woff2'), 50)
    return slab(text, font, INK, MARBLE, 1.0, pad=(32, 16))


@cache
def label_art(name, hero):
    """A player's name over their panel: the display lettering, marble with an ink outline, on their hero's color."""
    font = ImageFont.truetype(str(FONTS / 'barlow-condensed-900-italic.woff2'), 60)
    return slab(name.upper(), font, MARBLE, HERO.get(hero, INK), 2.0, pad=(24, 8), stroke=5)


def side_by_side(paths, view, labels):
    """Two takes' frames in two panels, with the first one's frame blurred and darkened behind them."""
    panels = [framed(path, view, (PANEL_W, PANEL_H)) for path in paths]
    back = ImageEnhance.Brightness(panels[0].resize((OUT_W // 10, OUT_H // 10), Image.BILINEAR)).enhance(0.4)
    picture = back.filter(ImageFilter.GaussianBlur(3)).resize((OUT_W, OUT_H), Image.BILINEAR)
    d = ImageDraw.Draw(picture)
    d.rectangle((PANEL_W, PANEL_TOP - 6, PANEL_W + DIVIDER - 1, PANEL_TOP + PANEL_H + 5), fill=INK)
    for i, panel in enumerate(panels):
        left = i * (PANEL_W + DIVIDER)
        d.rectangle((left - 6, PANEL_TOP - 6, left + PANEL_W + 5, PANEL_TOP + PANEL_H + 5), fill=INK)
        picture.paste(panel, (left, PANEL_TOP))
    for i, (name, hero) in enumerate(labels):
        art = label_art(name, hero)
        picture.paste(art, (i * (PANEL_W + DIVIDER) + 20, PANEL_TOP - art.height + 22), art)
    return picture


def render(job):
    dst, shot, other, alpha, caption = job
    picture = shoot(*shot)
    if other:
        picture = Image.blend(picture, shoot(*other), alpha)
    if caption:
        text, shown = caption
        art = caption_art(text)
        if shown < 1:
            art = art.copy()
            art.putalpha(art.getchannel('A').point(lambda a: round(a * shown)))
        # It rises a little as it fades in, as the flare does.
        lift = round((1 - shown) * 14)
        picture.paste(art, ((OUT_W - art.width) // 2, round(OUT_H * CAPTION_Y) - art.height // 2 + lift), art)
    # The frames come downscaled from the takes' 2880x1620, so they are encoded again in any case: near-lossless JPEG.
    picture.save(dst, quality=97)


def shoot(paths, view, labels):
    return side_by_side(paths, view, labels) if len(paths) == 2 else framed(paths[0], view)


def label_of(take):
    """The name and hero a take's player has (take.json, written by capture.py), or the take's own name."""
    try:
        info = json.loads((take / 'take.json').read_text())
        return info['player'], info.get('hero')
    except (OSError, ValueError, KeyError):
        return take.name.capitalize(), None


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('out', type=Path)
    parser.add_argument('segments', nargs='+')
    parser.add_argument('--takes', type=Path, default=ROOT / 'video-frames', help='where the takes are (default video-frames/)')
    parser.add_argument('--crf', type=int, default=21, help='quality, lower is better (default 21)')
    parser.add_argument('--fade', type=int, default=8, help='frames a ~ crossfade takes (default 8)')
    parser.add_argument('--codec', choices=['hevc', 'h264'], default='hevc')
    args = parser.parse_args()
    if args.fade < 1:
        parser.error('--fade must be at least 1')

    work = args.takes / 'assembled'
    shutil.rmtree(work, ignore_errors=True)
    work.mkdir(parents=True)

    # Each frame of the video: a shot (its pictures, its view and its panels' labels), or a blend of two shots, and the
    # caption over it with how far it has faded in.
    frames = []
    for spec in args.segments:
        fade = spec.startswith('~')
        rest, _, text = spec.lstrip('~').partition('#')
        body, _, framing = rest.partition('@')
        try:
            start, _, end = framing.partition('>')
            views = (parse_view(start), parse_view(end or start)) if framing else (WHOLE, WHOLE)
            parts = body.split(':')
            labels = ()
            if parts[0] == 'title' and len(parts) == 2:
                card = work / 'title.png'
                if not card.exists():
                    title_card(card)
                pictures = [(card,)] * int(parts[1])
            else:
                take, first, last = parts
                first, last = int(first), int(last)
                takes = take.split('+')
                if last < first or len(takes) > 2:
                    raise ValueError(spec)
                pictures = [tuple(args.takes / t / f'f{i:05d}.jpg' for t in takes) for i in range(first, last + 1)]
                if len(takes) == 2:
                    labels = tuple(label_of(args.takes / t) for t in takes)
        except ValueError:
            parser.error(f'{spec}: a segment is TAKE:FIRST:LAST, TAKE+TAKE:FIRST:LAST or title:FRAMES, with @X,Y,ZOOM[>X,Y,ZOOM] '
                         'after it to frame it and #TEXT after that for a caption')
        if not pictures:
            parser.error(f'{spec}: no frames')
        missing = [f for shot in pictures for f in shot if not f.exists()]
        if missing:
            parser.error(f'{spec}: no {missing[0]}')
        # A take's frames carry more pixels than the video, to frame part of them. The title card does not need them.
        width = Image.open(pictures[0][0]).width
        zoom = max(views[0][2], views[1][2])
        across = OUT_W if len(pictures[0]) == 1 else PANEL_W
        if parts[0] != 'title' and width / zoom < across - 1:
            print(f'warning: {spec} at {zoom}x has {width / zoom:.0f} pixels across for the video\'s {across}: it is upscaled', flush=True)
        # The view eases from the first framing to the second over the segment.
        shots = []
        for i, picture in enumerate(pictures):
            t = i / max(1, len(pictures) - 1)
            e = t * t * (3 - 2 * t)
            shots.append((picture, tuple(a + (b - a) * e for a, b in zip(*views)), labels))
        if fade and frames:
            # A fade blends plain shots: the segment before must leave at least --fade of its own after its own fade.
            if len(shots) <= args.fade or len(frames) < args.fade or any(f[1] is not None for f in frames[-args.fade:]):
                parser.error(f'{spec}: it, or the segment before it, is too short to crossfade over {args.fade} frames')
            frames[-args.fade:] = [(a[0], b, (i + 1) / (args.fade + 1), a[3]) for i, (a, b) in enumerate(zip(frames[-args.fade:], shots))]
            shots = shots[args.fade:]
        # The caption fades in after the crossfade, and out at the segment's end.
        n = len(shots)
        frames += [(shot, None, 0.0, (text, min(1.0, (i + 1) / CAPTION_FADE, (n - i) / CAPTION_FADE)) if text else None)
                   for i, shot in enumerate(shots)]

    with ProcessPoolExecutor() as pool:
        list(pool.map(render, [(work / f'e{n:05d}.jpg', *frame) for n, frame in enumerate(frames)], chunksize=16))

    # HEVC is tagged hvc1, which Safari and QuickTime need to play it.
    codec = (['-c:v', 'libx265', '-tag:v', 'hvc1', '-x265-params', 'log-level=error'] if args.codec == 'hevc'
             else ['-c:v', 'libx264'])
    subprocess.run(['ffmpeg', '-loglevel', 'error', '-y', '-framerate', '60', '-i', str(work / 'e%05d.jpg'), *codec,
                    '-preset', 'slow', '-crf', str(args.crf), '-pix_fmt', 'yuv420p', '-movflags', '+faststart', str(args.out)], check=True)
    print(f'{args.out}: {len(frames)} frames, {len(frames) / 60:.2f} s, {args.out.stat().st_size / 1e6:.1f} MB')


if __name__ == '__main__':
    main()
